# TownForge

A Unity 6+ package for generating towns and cities from modular pieces.

## Repository layout

| Path | Purpose |
|---|---|
| `com.stumillman.townforge/` | The UPM package |
| `Sandbox/` *(to be created)* | Unity 6 test project that references the package via `file:../../com.stumillman.townforge` |

## Workflow

Generation runs in designer-controlled stages. Each stage has its own seed and is deterministic:

1. **Bounds** – a polygon (convex or concave) plus optional ignore areas (holes).
2. **Roads** – street graph and road pieces, plus the blocks between roads (polygons clipped to the town area, may have holes). Re-rollable. Each block can be set to Normal, Park or Empty before accepting.
3. **Lots** – Normal blocks are split into polygon lots along their roads, using the lot settings of the block's district. Lots can be edited or deleted.
4. **Buildings** – one building per lot from the district's building providers (premade prefabs, stacked high-rises). Re-roll all, or individual lots.
5. **Dressing** – lot surfaces, paths and driveways, fences, and yard props from the district's dressing kit. Re-roll all, or individual lots.

All stage output, seeds and designer overrides are stored in a `TownGenerationState` asset, so a layout can always be regenerated.

## Roads

Road settings (on the state) set the layout: grid spacing, road width (kerb to kerb) and **pavement width**. Blocks keep a pavement strip along their roads, and lots are cut from what is left.

A **Road Kit** asset sets the look, and only needs Rebuild Scene Objects when changed:

- Materials for the generated road surface, pavement top and kerb faces; kerb height; texture scale (world-space UVs, so use tiling materials); colliders.
- Prefabs placed on the roads: a **crossing** tiled across each road just outside every junction, **street lamps** spaced along the pavements, and a **corner prop** (sign, hydrant) at block corners. Each has a turn so its forward faces +Z (crossing: along the road; lamp: towards the road; corner prop: out of the corner). Footprints are measured, so corner pivots (like Synty's road tiles) are handled. Synty PolygonTown road tiles run along their X axis: give the crossing a turn of -90, and use their `Road_01` material (UV scale 0.2 per metre) for the road surface so the tiles blend in.

## Districts and styles

A town mixes styles through **districts**: polygons painted on the state, each pointing to a **District Profile**. Blocks outside every district use the state's default profile. A profile holds:

- **Tags** added to every lot (for example `suburb`, `downtown`). Lots touching two crossing roads also get `corner`.
- **Lot strategy**, how blocks are split:
  - `FrontageLotStrategy` – detached plots of random width along each road (suburbs).
  - `TerracedLotStrategy` – picks a building first and cuts each lot to its width, so buildings stand wall to wall (downtown). Use with Fill Frontage on and a side gap of 0. It reads building widths from the profile's providers, so changing a catalog marks Lots stale. Corner lots are cut to a building's width too.
  - `WholeBlockLotStrategy` – one lot per block (warehouses, landmarks).
  - Frontage and terraced lots can reserve a lot at each block corner first (tagged `corner`).
- **Lot settings**: frontage and depth ranges.
- **Building settings**: front set-back, side gap (0 = terraced), and whether to prefer buildings that fill the frontage.
- **Building providers**, picked per lot by weight:
  - `PremadeBuildingProvider` – whole prefabs from a **Premade Catalog**. Each entry has a front turn (so its door side faces the street), required tags and a weight; the footprint is measured from the prefab's meshes.
  - `StackedBuildingProvider` – a base, a random number of floors and an optional top that share one pivot (for example Synty's high-rise kit). **Top Placement** says whether the top is one more storey (Above Last Floor) or a roof modelled on a floor's pivot (On Last Floor); use two providers if a kit has both kinds.

To make a catalog, select prefabs in the Project window and use Assets > Create > TownForge > Premade Catalog From Selected Prefabs. Check each entry's **Front Yaw**: packs don't agree on which way a building faces. Click the side the door is on (+Z, +X, -Z, -X); the preview below shows the building from the street, so the door should face you. Then **click the door in the preview**: that sets **Door Offset** (metres right of the footprint centre as seen from the street, and how far the door is set back from the front face) from the mesh under the click, and the red marker moves onto the door. Paths lead there. A click anywhere on a closed door slides down to its bottom; for an open doorway, click its bottom edge. Buildings stand at kerb height, level with the pavement. If the door sits higher than a step with no way down, the click offers a **Height Offset** that sinks the building until the door is at ground level (Set Height, or Keep); you can also type one to sink a plinth or lift a building that sits low.

Prefabs with a child named like a door ("Door", "Entrance") need no clicking: adding them to a catalog sets Front Yaw, Door Offset and Height Offset from that child, and **Find Doors** redoes it for every such entry. Stacked providers get the same preview, click and Find Door From Child button.

## Dressing

Each district profile can point to a **Dressing Kit**. Everything it adds sits at the road kit's kerb height, level with the pavement:

- **Lot surface** – one material over each block behind its pavement (grass in a suburb, paving downtown).
- **Paths** from each building's front door straight to the pavement, left out when the building stands at the pavement.
- **Driveways** (by chance) beside the building on the side with more room, with an optional parked prop (forward = towards the street).
- **Boundaries** – a street fence along lot edges that meet the pavement (with gaps for paths and driveways), and a lot fence between lots and at the back (one per shared edge). Pieces are tiled by their measured length (forward = along the edge).
- **Yard props** picked by weight, each limited to the front yard, back yard or anywhere, kept clear of the building, the strips and each other. Set a tree's **Ground Radius** to its trunk's spread so a big canopy can overhang fences.

Paths need to know where a building stands and where its door is: built-in providers report both with `BuildingRequest.SetFootprint`; custom providers should do the same. Fence pieces fill each run end to end, overlapping slightly where a run isn't a whole number of pieces.

## Finding where an asset is used

Right-click a prefab or material in the Project window and choose **TownForge > Find Usages**, or right-click a generated building or prop in the Hierarchy and choose the same (it looks up the object's prefab). The window lists every catalog, dressing kit, road kit and district profile slot that uses it, such as `Downtown › providers[1] › basePrefab`; click one to select that asset. You can also open it from Tools > TownForge > Find Usages and drop an object on it, or press its **eyedropper** and click an object in the Scene view (the object under the mouse is outlined; Esc or right-click cancels).

## Keeping stages up to date

Editing a district profile, premade catalog or dressing kit in its Inspector marks the stages it affects stale in every state that uses it: lot settings and strategy mark Lots, building settings, providers and catalogs mark Buildings (Lots for terraced profiles), and dressing kits mark Dressing. Regenerate the stale stage to see the change.

The builder marks the generated objects Static (batching and reflection probes) so Unity can batch the many fence and prop pieces. Turn **Mark Static** off on the builder if you need to move pieces at runtime.

## Tests

EditMode tests live in `com.stumillman.townforge/Tests/Editor`. They build a small greybox town in memory and check that the same seeds give the same town, replay rebuilds it, lots stay inside their blocks without overlapping, buildings stay inside their lots, paths reach the door, fences leave no gaps, and asset edits mark the right stage stale. To run them in a project, add the package to `testables` in `Packages/manifest.json`:

```json
"testables": [ "com.stumillman.townforge" ]
```

then open Window > General > Test Runner > EditMode.

## Quick start

1. Tools > TownForge > Create Greybox Sample (creates `Assets/TownForge Greybox`: buildings, a catalog, Suburb and Downtown profiles, a road kit, dressing kits, and a state with one Downtown district).
2. Add a **Town Forge Builder** component to a GameObject. Assign `Greybox Town` as its state and `Materials/Road` as its road material.
3. In its Inspector, run each stage in order: Generate (or Re-roll), then Accept.
4. Click a block marker (circle) in the Scene view to change its kind, or a lot marker (square) to see its district and tags, delete it, or lock/re-roll its building or dressing.
5. Turn on **Edit Areas In Scene** to move the points of the bounds, ignore areas and districts. **Add District** adds a new one.

## Third-party

- [Clipper2](https://github.com/AngusJohnson/Clipper2) by Angus Johnson, Boost Software License 1.0. See `com.stumillman.townforge/ThirdParty/Clipper2`.

## Roadmap

- **v1** – grid roads, rectangular lots, modular buildings, editor workflow.
- **v2** – spline meshes (curved roads, fences, walls).
- **v3** – elevation: generation follows terrain, then flattens under roads and lots (non-destructive).
