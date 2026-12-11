# TownForge v2: curved roads

Status: design proposal, nothing implemented. Paths are relative to `com.stumillman.townforge/`.

## Summary

The central idea: **curves exist only in the road input. Everything after the road resolver works on polylines measured by arc length.**

- Roads are authored (or generated) as *road paths*: cubic Bézier knot lists in a new `RoadLayout` on the state.
- A resolver flattens them, finds crossings, and writes the `StreetGraph` (now with a flattened centreline per edge).
- Road surface, pavements and blocks come from Clipper offsets of those centrelines. Each block records *frontages*: runs of its outline that face a given street edge.
- Lots are cut at arc-length stations along a frontage, with side lines along local normals.
- Buildings, fences, lamps and crossings read polylines and per-lot street sides instead of testing for straight, parallel edges.

Because downstream code only sees polylines, most of v2 can ship and be tested on straight and kinked roads before any Bézier maths exists (see section 6).

## 1. Road network data model

### Input: `RoadLayout` (new, `Runtime/Roads/RoadLayout.cs`)

```csharp
[Serializable] public struct RoadKnot {
    public float3 position;      // builder local space, y = 0 in v2
    public float3 tangentIn, tangentOut;
    public KnotMode mode;        // Auto (smooth through the point), Bezier, Corner
}

[Serializable] public class RoadPath {
    public int id;               // stable, see "Stable ids"
    public RoadClass roadClass;
    public float widthOverride;      // <= 0: use the class width
    public float pavementOverride;   // < 0: use the class pavement
    public List<RoadKnot> knots = new();
}

[Serializable] public class RoadLayout {
    public List<RoadPath> handDrawn = new();
    public int nextHandDrawnId = 1;
}
```

`TownGenerationState` gains `public RoadLayout roadLayout`. It is an input, like `bounds` and `districts`, so editing it marks Roads stale through `Editor/StaleMarker.cs`.

Paths may cross freely. Designers do not author junction nodes; the resolver finds them. This is the same shape as today's `GridRoadStage.GraphBuilder.AddLine` (one long line, nodes at crossings), which is why the grid ports over cleanly.

**Curve representation.** Cubic Bézier per knot pair. `Auto` knots get Catmull-Rom tangents, so the usual workflow is dragging points on the road; tangent handles appear only for `Bezier` knots. `Corner` knots give straight segments, so a v1 grid line is a two-knot path.

**Widths.** `GridRoadSettings` becomes `RoadSettings` (keep the field name `roadSettings`; use `[MovedFrom]`), with a `RoadClassProfile { width, pavementWidth }` for each of Main, Secondary and Alley, read through a `switch` method (no static table, for UAL0010). The current `roadWidth` and `pavementWidth` migrate into the Main profile.

### Sources: generated and hand-drawn roads together

```csharp
public interface IRoadSource {
    int IdBase { get; }   // each source owns a block of 256 path ids
    void Collect(GenerationContext context, RoadLayout layout, List<RoadPath> output);
}
```

`NetworkRoadStage` (replaces `GridRoadStage`) runs its sources in a fixed order:

1. `HandDrawnRoadSource` copies `roadLayout.handDrawn`.
2. `GridRoadSource` is today's `BuildLines` plus `TownArea.ClipLine`, emitting one two-knot path per clipped interval.
3. Later: `WarpedGridSource` and others.

Coexistence rule for v2: hand-drawn roads win. A generated path is trimmed where it runs within one road width of a hand-drawn road at under 30 degrees, which avoids sliver blocks. Otherwise it simply crosses and forms a junction. `RoadSettings.generator` (None, Grid, WarpedGrid) lets a town be fully hand-drawn.

### Output: `StreetGraph` (`Runtime/Roads/StreetGraph.cs`)

```csharp
public class StreetEdge {
    public int id, fromNode, toNode;
    public int pathId;               // source RoadPath
    public RoadClass roadClass;
    public float width, pavementWidth;
    public List<float3> points;      // flattened centreline including both ends
    public float trimStart, trimEnd; // arc length where each junction's area ends
}
```

`controlPoints` is removed; v1 never filled it. The graph holds resolved polylines only, so no later stage evaluates a curve.

`RoadResolver` (new) does the work:

1. Flatten each path.
2. Clip to the town area as open paths (`ClipperD.AddOpenSubject`), which replaces `ClipLine`.
3. Find polyline crossings with a uniform grid.
4. Snap path ends that lie within half a road width of another road onto it (T-junctions).
5. Merge nodes closer than a road width.
6. Drop pieces shorter than a road width (today's `minRoadLength` rule).
7. Assign `NodeKind` as now.

### Stable ids

Ids must be a pure function of the inputs, with no history, so that "same seeds, same town" holds for a fresh state too. Lot ids are `block.id * 1024 + n` in an `int`, which fixes the bit budget:

| Id | Formula | Limit |
|---|---|---|
| Path | hand-drawn: `nextHandDrawnId` counter, never reused (1..255). Generated: `source.IdBase + index`, where the index comes from the source's own structure (grid: line index and interval ordinal) | 1023 paths |
| Edge | `pathId * 128 + pieceIndex` (piece = stretch between consecutive nodes along the path) | 127 pieces per path |
| Node | derived from the lowest edge id at the node and which end | |
| Block | `(lowestHalfEdge * 8) + piece`, where half-edge = `edgeId * 2 + side` over the block's frontages, and piece orders the fragments the town boundary cuts (as `MaxPiecesPerCell` does today) | fits 21 bits |
| Lot | unchanged | |

The resolver warns when a limit is exceeded. A new crossing road renumbers only the later pieces of the roads it crosses. Blocks prefer their lowest (oldest) path, so hand-drawn roads anchor ids. The centroid check in `BlockOverride` and `LotOverride` stays as the guard against an id landing on a different shape.

## 2. Geometry pipeline

### Flattening

`RoadCurve.Flatten` uses a fixed subdivision count per Bézier segment from Wang's bound, not adaptive recursion. The count then depends only on the control points.

Constants live in one `RoadTolerance` class (consts only):

- Chord error 0.02 m, minimum segment 0.25 m.
- Every flattened point is rounded to 1 mm, the same grid as `ClipperUtil.Precision = 3`, before anything else uses it. Clipper input is then already on its integer grid and rounding cannot differ between machines.
- Clipper `ArcTolerance` for round joins is also 0.02 m.
- Matching tolerances (which road does this outline segment face) are 0.05 m, comfortably above flatten error plus snap error.

A curve of radius 30 m gives segments of about 2 m, so vertex counts stay modest. Arc length is cumulative **plan (XZ)** length along the flattened polyline, kept in a small `PolylineMeasure` helper (point, tangent and normal at a station; the station of a point). The whole pipeline uses that one definition.

### Carriageway, fillets, pavements

A new `RoadGeometry` class (built once per Roads generate, not serialised) does this:

1. Per edge: `ribbon = InflatePaths(centreline, width / 2, JoinType.Round, EndType.Butt)`. Boundary exits are extended past the boundary first. Dead ends use `EndType.Round`.
2. `carriageway = Union(ribbons)`.
3. Corner radii: `carriageway = Deflate(Inflate(carriageway, r), r)` with round joins. This morphological closing fills every concave corner of the road area, which is exactly the block corners at junctions. It works for any junction valence and angle with no per-junction code. With `r = 0` and straight roads the result equals v1 to the millimetre.
4. `pavementZone = Union(Inflate(ribbon_e, pavementWidth_e))`, closed with the same radius.

`trimStart` and `trimEnd` on each edge are measured where the closed carriageway leaves the plain ribbon.

### Blocks: graph faces or Clipper subtraction

| | Face tracing | Clipper subtraction |
|---|---|---|
| Topology (which road bounds which block) | free | none |
| Geometry (per-edge widths, dead ends inside a block, town boundary, ignore-area holes) | needs custom offsetting and clipping per face; many special cases | free and robust; already how `RoadMeshBuilder` and `GridBlockBuilder` work |
| Determinism | float predicates on angles | integer grid |

**Recommendation: a hybrid.** Geometry from subtraction, topology recovered by attribution.

- `blocks = AreaPaths(state) - carriageway`. The block outline is still the kerb line, as today.
- `NetworkBlockBuilder : IBlockBuilder` then walks each outline. A segment whose midpoint lies half a width (within tolerance) from edge *e*'s centreline is a frontage of *e*. Segments on a fillet arc belong to the junction node. Segments on the town boundary belong to nothing.
- Consecutive segments on the same path merge into one run, so a T-junction on the far side of a road does not split the near-side frontage.

```csharp
[Serializable] public class BlockFrontage {
    public int pathId, firstEdgeId;
    public int side;               // +1: block is left of the path direction
    public int startIndex, count;  // run in Block.outline
    public int cornerNodeBefore, cornerNodeAfter;   // -1 if none
}
```

`Block` gains `List<BlockFrontage> frontages`. `roadEdges` stays as a derived per-segment flag until the last legacy reader is gone. `pavementWidth` becomes per frontage.

`BlockGeometry.PavementStrips` becomes `Area(block) ∩ pavementZone`, and `Buildable` is the area minus that. Both keep their signatures; `RoadGeometry` is passed in or cached on the context.

**Not blocking v3.** All of this is plan geometry and heights are sampled afterwards, as now. The thing v3 will need is road meshes swept along the centreline, because a flat Clipper triangulation cannot carry gradients well. The stored centreline, width and trims per edge, plus `RoadGeometry.JunctionPolygon(nodeId)`, are enough to build those later. v2 keeps the current flat triangulation.

## 3. Lots along curved frontages

`EdgeLotSplitter` becomes `FrontageLotSplitter`, with the same shape: optional corners first, then frontages longest first, each lot clipped to what is left of the region. The `LotWidthPicker` delegate is unchanged, so `LotStrategies.cs` barely changes.

**Front line.** For each `BlockFrontage`, the front line is the matching run of the *buildable* region boundary (the kerb run moved in by the pavement), found by the same attribution. Free intervals (`FreeInterval` today) become arc-length intervals of that line still on the region boundary.

**Row depth.** `RowDepth` generalises to casting rays along the inward normal at a few fixed stations (`RayExit` in `LotDressingStage` already does this; move it to `Polygon2D`), taking the median reach, then applying today's rule: half the reach if two rows fit, capped at `maxDepth`.

**Row band.** `band = region - Inflate(region, -depth)`. Using Clipper's inset as the back line means the back of a row never self-intersects, however tight the bend.

**Stations and side lines.** The picker's width is turned into the next station `s1`. The cell is the front line from `s0` to `s1`, plus side segments from each station along the smoothed local normal (tangent averaged over about half a minimum frontage, so flattening facets do not make side lines jitter), closed behind the band. `lot = LargestPiece(cell ∩ band ∩ region)`. Neighbouring lots share a side line, so there are no gaps.

**Bends.**

- Block on the outside of a bend: normals diverge, lots fan out, backs are wider than fronts. Nothing to do.
- Block on the inside: normals converge, and width at depth *t* is about `w * (1 - t / R)`. Two guards:
  1. Curvature compensation: the splitter advances `s1` until the chord at a reference depth (front set-back plus a typical building depth, from the profile) reaches the picked width. `minFrontage` and `maxFrontage` then mean usable width, measured along the curve at that depth.
  2. If two side rays meet before the row depth, both are cut at the meeting point and the lot must still pass `minArea` and a new minimum back width, otherwise that stretch is left open, as slivers are today.

**Corner lots.** A corner is where two frontages of different paths meet at a junction node (`cornerNodeAfter` of one equals `cornerNodeBefore` of the next), with or without a fillet between them. The lot takes an arc-length span along each front line from the corner, as `CutCorners` does with `spanOut` and `spanIn`; its cell is the two spans plus the fillet, closed through the two inward points. It faces the longer frontage. The `corner` tag now comes from topology ("has street sides on two different paths"), replacing `TouchesCrossingRoad` and its `ParallelDot` test, which means nothing on curves. A sharp bend in one road is correctly not a corner.

**What `Lot` stores.** One front vector is still what a rectangular building needs, but it is no longer enough for dressing. Add:

```csharp
[Serializable] public class LotStreetSide {
    public int edgeId;
    public List<float3> line;   // the lot's edge on this street, in outline order
}
public List<LotStreetSide> streetSides;   // [0] is the primary front
public List<LotEdgeKind> edgeKinds;       // per outline edge: Street, Side, Back, Boundary
public float chordWidth;                  // straight width between the front corners
```

`frontDirection` becomes the outward normal of the primary front's chord. `frontageWidth` is arc length. `frontageEdgeId` is finally filled in. `LotSplitContext.AddLot` classifies `edgeKinds` after clipping, by distance to the block's front lines. `ReplaceOutline` overrides are reclassified the same way.

## 4. Buildings on curved lots

`Runtime/Buildings/LotFrame.cs` assumes the front is the outline's furthest extent along `Front`, and centres on the bounding extent along `Right`. Both are wrong for bowed fronts and wedge lots. Changes:

- `FrontLineFor(sideMin, sideMax)`: the nearest point of the primary street side within the footprint's own lateral span. Set-back is then measured from the closest point of the curve, and it grows towards the facade's ends by the sagitta `w² / 8R` (0.25 m for a 10 m facade on a 50 m radius).
- `WidthAt(depthFrom, depthTo)`: the lot's cross-section along `Right`, intersected over the footprint's depth range. `Width` becomes that at the profile's set-back. `TryPlace` centres within that interval instead of the bounding box, and keeps the step-back loop as a fallback.
- Providers (`PremadeCatalog`, `StackedBuildingProvider`) keep calling `Frame.Width` and `TryPlace`. No interface change.

**Terraces on curves.** Rectangles on a curve leave wedges of about `depth * width / R` at one end. Lots are still cut on normals, and the building is anchored where it shows:

- Outside of a bend: fronts touch corner to corner, the gap opens at the back, hidden from the street.
- Inside of a bend: backs touch and the wedge faces the street. `TerracedLotStrategy` gains `maxWedgeGap` (default 0.5 m). Where the wedge would be larger, the row gets a break (an alley-width lot) and starts again, which is how real terraces step round a bend. `DressingKit` gains an optional `terraceFiller` piece (wall or gate) for the wedges that remain.

Bending prefab meshes is out of scope.

## 5. Dressing and road furniture on curves

- **Tiling.** `LotDressingStage.Tile(a, b, ...)` becomes `TilePolyline(piece, line, blockedIntervals, ...)`. It walks arc length; each piece sits at the midpoint of its span and faces along the span's chord, so ends meet on the curve. Runs break at vertices sharper than about 20 degrees. The existing fence tests carry over with a two-point line.
- **Street edges.** `IsStreetEdge` and the "back if `dot(outward, front) < -0.7`" test are deleted in favour of `Lot.edgeKinds`. The street fence runs along each `streetSides[i].line`, inset as now.
- **Shared fences.** Side lines are still straight segments shared by both lots, so the collinear cover test still works. Back lines are inset curves, so the test becomes "midpoint within tolerance of an already fenced polyline".
- **Paths and driveways.** Still straight strips along `Front` from the door (`RayExit` works on any polygon). The street end is extended by the local sagitta and the strip mesh is clipped to the lot outline, so it meets a curved front cleanly.
- **Lamps** (`Runtime/Roads/RoadFurniture.cs`). Per `BlockFrontage`: evenly spaced by arc length, centred on the run, `lampKerbOffset` in from the kerb, facing against the local normal, clear of fillets.
- **Corner props.** At the midpoint of each fillet run (or the corner vertex), inset along the bisector.
- **Crossings.** On each arm of a junction with three or more arms, at station `trim + crossingGap + half a tile`, facing along the tangent there, tiled across along the normal. Skipped, as now, when both ends would meet. Slid further along if the arm is too curved for a straight tile at that station.

All of this stays free of RNG.

## 6. Migration and staging

### Saved states (data version 5 to 6)

`TownGenerationState.Migrate` converts data and regenerates nothing:

- `roadSettings`: width and pavement move into the Main class profile; `generator = Grid`.
- `streets`: each edge gets `points` (its two node positions) and width; `pathId = -1`.
- `blocks`: `frontages` are built from `roadEdges`, one per flagged edge, with the block's pavement width.
- `lots`: `streetSides` and `edgeKinds` are computed geometrically with the old `IsStreetEdge` logic, which moves into a `LegacyV5` helper and is called only here.
- `roadGrid` stays as a hidden serialised field for one version.

A v5 town therefore opens, draws and rebuilds scene objects unchanged, and stage statuses are kept. When the designer next regenerates Roads, the same seed gives the same grid geometry (tested, see step 1) but new block ids. So the first regeneration after migration matches `blockOverrides` by centroid alone and rewrites their ids (a one-shot `legacyBlockIds` flag). Lot, building and dressing edits are already dropped by any road regeneration today (`OnUpstreamRegenerated`), so nothing else is lost.

### Steps

Each step ships and keeps the whole test suite green.

**Step 0: golden files.** Before touching anything, record block outlines and lot counts (rounded to 1 mm) of `TestTown` for a few seeds and bounds shapes.

**Step 1: network model, straight roads, grid parity.**
`RoadLayout`, `IRoadSource`, `GridRoadSource`, `RoadResolver`, `RoadGeometry` (radius 0), `NetworkBlockBuilder`, `Block.frontages`, data version 6. Lots still use `EdgeLotSplitter` through the derived `roadEdges`.
Tests:
- Block geometry equals the step 0 golden files.
- Graph is planar (edges meet only at nodes).
- Blocks do not overlap the carriageway or each other, and lie inside the area.
- Blocks plus roads cover the area.
- Ids are unique and identical across runs.
- A v5 fixture asset migrates and replays.

**Step 2: hand-drawn roads (Corner knots only).**
`HandDrawnRoadSource`, scene handles in `Editor/TownForgeBuilderEditor.cs` (add, insert, move, delete knot; pick road class), stale marking, the trim rule against generated roads. Skewed junctions now exist.
Tests:
- `TestTown` variants with a diagonal road and a T-junction pass every invariant.
- Editing a road marks Roads stale.
- Adding a road leaves ids of untouched paths' edges unchanged.

**Step 3: frontage splitter and corner radii.**
`PolylineMeasure`, `FrontageLotSplitter`, `Lot.streetSides` and `edgeKinds`, topological corner tag, `LotFrame` changes, the closing step. A kinked hand-drawn road is already a "curve" here.
Tests:
- The existing four (no lot overlap, lots inside buildable, buildings inside lots, frontage range, now on usable width) over grid, diagonal and kinked towns.
- Every lot's `streetSides[0]` lies on its block's front line.
- Corner lots touch two paths.
- Grid towns with radius 0 still match the golden lot counts.

**Step 4: dressing and furniture on polylines.**
`TilePolyline`, `edgeKinds` fences, lamps, corner props and crossings from frontages and trims.
Tests:
- Fence coverage tests on polylines.
- No fence piece on a street edge except the street fence.
- Lamps lie inside the pavement.
- Crossings lie inside the carriageway and outside junction areas.
- `PathsRunFromTheDoorToTheLotFront` on kinked towns.

**Step 5: Bézier curves.**
`RoadCurve` (evaluate, flatten), Auto and Bezier knots with tangent handles, minimum-radius validation drawn in the scene view, terrace wedge policy.
Tests:
- Flatten error stays within tolerance.
- Flattening is identical across runs and every point is on the 1 mm grid.
- All invariants on an S-bend town, a ring road and a cul-de-sac.
- Terraced wedge gaps stay within `maxWedgeGap`.

**Step 6: generated curves and edit survival.**
`WarpedGridSource` (grid knots displaced by a seeded smooth field, giving curved towns with no drawing). Per-block change tracking: `Block.shapeHash`, and `OnUpstreamRegenerated(state, UpstreamChange change)` so lot, building and dressing edits survive in blocks whose id and shape did not change.
Tests:
- Moving one road keeps overrides and locks in a far block.
- Determinism over all sources.

Then delete `GridRoadStage`, `GridBlockBuilder`, `RoadGrid`, `EdgeLotSplitter` and `roadEdges`.

## 7. Risks and decisions

1. **Depend on `com.unity.splines`?** (Needs your approval either way.)
   Recommendation: no hard dependency. Keep an in-package `RoadCurve`, about 150 lines.
   - The state asset must hold plain data in builder space, and a `SplineContainer` is a scene component it cannot reference.
   - Generation must not change when a Unity package updates its evaluation code.
   - `TestTown` builds towns in memory.
   - We only need evaluate, flatten and length.
   - Cost: writing our own knot handles.
   - Optional extra: a separate editor assembly enabled by `versionDefines` when Splines is installed, with a one-shot "Import from Spline Container" button. `RoadKnot` mirrors `BezierKnot`, so the copy is lossless. That adds no entry to `package.json`.

2. **Blocks by subtraction plus attribution, not face tracing.** Recommended above. The risk is attribution near very acute junctions; the tolerance tests in step 1 cover it.

3. **Id scheme.** Recommended: the pure bit-packed scheme (1023 paths, 127 pieces each, 8 fragments). The alternative is a persisted key-to-id table in the state, which has no limits, but ids then depend on edit history, so a fresh state with the same seeds could differ. Are those limits acceptable?

4. **Corner radius: one town-wide value in v2** (falls out of the closing step). Per-junction or per-class radii need explicit fillet construction; defer until there is a need.

5. **Terraces on tight inside bends.** Recommended: breaks plus an optional filler piece, default `maxWedgeGap` 0.5 m. The alternative is to forbid terraced districts below a radius.

6. **Where hand-drawn roads live.** Recommended: in the state asset, edited with scene handles on the builder, consistent with bounds and districts. Not as scene objects.

7. **First generated curved layout.** Recommended: warped grid in step 6. It is cheap and shows off the feature. A true organic growth generator is left for later, as another `IRoadSource`.

8. **Edit survival when a road moves** (step 6). Recommended: yes, in v2. With hand-drawn roads, designers will nudge roads constantly, and losing every lot edit each time would hurt. It changes the `IGenerationStage` interface (a default method, so existing custom stages still compile).

9. **Tight bends.** Radius below half the width plus pavement makes offsets fold. Clipper's union keeps the geometry valid but frontages degenerate. Recommended: warn and highlight in the editor; do not auto-fix.

10. **Out of scope for v2, confirm:** roundabouts, medians, one-way or lane data, kerb drops at driveways, bent prefabs, elevation.

## Decisions (approved 2026-12-11)

All ten recommendations in section 7 are approved as written: no `com.unity.splines` dependency (optional import adapter only), blocks by subtraction plus attribution, the pure bit-packed id scheme, one town-wide corner radius, terrace breaks with `maxWedgeGap` 0.5 m and an optional filler, hand-drawn roads in the state asset, a warped grid as the first generated curved layout, edit survival in step 6, warn-only for tight bends, and the out-of-scope list.

Review notes to carry into implementation:

- The id budget is tight: the largest block id (about 2.1 million) times `MaxLotsPerBlock` (1024) is about 2.145 billion, just under `int.MaxValue`. Add a test that the worst case still fits, and a resolver warning before it can overflow.
- The morphological closing that rounds corners also fills the gap between two roads closer than twice the corner radius. Warn about it (like tight bends) once corner radii exist (step 3).
