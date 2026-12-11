# Changelog

## [0.1.0] - Unreleased
### Added (v2 roads, step 5: curves)
- Roads are cubic Bézier curves through their points (`RoadCurve`). Each point is a Corner (straight segments meet), Auto (smooth, handles worked out from its neighbours) or Bezier (smooth, with handles you drag). Curves are flattened with a fixed number of pieces per segment (Wang's bound, 2 cm chord error, `RoadTolerance`) and every point is rounded to 1 mm, so generation is identical on every machine.
- Scene tool: **Draw Smooth** (new roads are Auto), **Smooth All Points** / **Straighten All Points**, click a point to set its shape, tangent handles on Bezier points, square handles for corners. Roads are drawn as their curves.
- Bends tighter than half the road plus its pavement are drawn red in the Scene view, warned about in the inspector, and logged when the roads generate.
- Lots on curves: a picked width is the lot's usable width (the narrower of its front and its width a building's depth in), so buildings fit on both sides of a bend; rows on the inside of a bend are at most half the bend's radius deep.
- Terraced lots: **Max Wedge Gap** (default 0.5 m). On the inside of a bend, where a lot would be wider at the front than at the back by more than this, the row breaks for an alley's width after it.

### Added (v2 roads, junction limit)
- Road settings: **Max Junction Arms** (default 4). Where a hand-drawn road passes through or near a grid junction, junctions closer together than the widest road plus twice the corner radius merge into one, at the junction on the hand-drawn road; a junction still over the limit drops grid roads (never hand-drawn ones), sharpest angle first, each back to its next junction.
- Grid roads that give way to a hand-drawn road are cut back to their last junction instead of ending in a dead-end stub beside it.

### Changed
- Merging very close junctions keeps the one on a hand-drawn road where it is (it used to average them, nudging the hand-drawn road).

### Added (v2 roads, exits)
- Road settings: **Limit Exits** and **Max Exits**. With the limit on, only that many generated roads run out of town, spread round the edge (picked with the roads seed); the others stop at their last junction inside, so edge blocks reach the town boundary. Hand-drawn roads always leave town where they are drawn. Off by default.

### Fixed (v2 roads, junctions)
- Crossings stand where the arm's kerbs have left the junction, worked out from the angle and width of the neighbouring arms and the corner radius, so they no longer sit inside acute or clustered junctions. Arms too short between two junctions get none; an arm running out of town gets one even when short.
- A road end that stops less than twice the corner radius short of another road now joins it, instead of rounding into a thin neck of block.
- Parts of a block narrower than a metre behind the pavement are paved over (`BlockGeometry.MinBuildableWidth`), so no slivers of ground show where a block pinches.

### Added (v2 roads, step 4: dressing and road furniture on any road)
- Fences tile along polylines (`LotDressingStage.TilePolyline`): each piece sits at the middle of its span facing along its chord, so runs carry on round bends and rounded corners; vertices sharper than about 20 degrees start a new run.
- Street fences run along each lot's street sides, and lot fences use the lot's edge kinds (side or back) instead of guessing from directions. Lots from before v2 step 3 fall back to the old tests.
- Street lamps are spaced along each block frontage by arc length, so a bent road gets one evenly spaced row, and each road's own pavement width is used (no lamps where a road has no pavement).
- Corner props stand where two frontages meet at a junction: on the bisector of a square corner, or at the middle of a rounded one.
- Crossings sit along each junction arm's centreline, facing along the road there, so they line up with angled and bent roads.

### Fixed
- A frontage now finds the junction it turns round when a third road crosses one of its roads on the far side of the street.

### Added (v2 roads, step 3: lots along any road)
- Lots are cut along block frontages (`FrontageLotSplitter`): any run of a block's outline along one road, straight or bent, with side lines along the local normal and the back of the row a constant depth from the kerb. On straight roads it cuts exactly what the v1 splitter cut (checked lot by lot on the golden grid towns). Corner lots are where two frontages meet, round a rounded corner too.
- Road settings: **Corner Radius** rounds the kerb at every junction (0 keeps square corners). Roads closer together than twice the radius are joined into one road surface, with a warning.
- Each road's pavement width is its own (`RoadPath.pavementOverride`): blocks store a pavement width and street edge per outline edge (`Block.edgePavements`, `Block.edgeStreetIds`), and rounded corners take the wider pavement of the roads either side.
- Lots know their streets (`LotClassifier`): `Lot.edgeKinds` (Street, Side, Back, Boundary per outline edge), `Lot.streetSides` (the runs facing each street, the one it faces first), `Lot.chordWidth`, and `frontageEdgeId` is filled in. A lot is tagged corner when it faces two different roads.
- `LotFrame` measures the front within each building's own width and centres it in the lot's width at its depth, so buildings fit slanted and wedge-shaped lots. Rectangular lots place exactly as before.

### Added (v2 roads, step 2: hand-drawn roads)
- Hand-drawn roads: on the builder, turn on **Edit Roads In Scene**, then **Draw Road** and click points on the ground (Enter or right-click finishes, Esc cancels). Click a road to select it and drag its points; Shift+click extends it, Ctrl+click adds or deletes a point, Delete removes it. Each road has a class (Main, Secondary, Alley) and an optional width. Edits mark Roads stale (`RoadEditing`, `RoadSceneTool`, `HandDrawnRoadSource`).
- Road settings: **Generator** (Grid, or None for a town of hand-drawn roads only) and widths for Secondary roads and Alleys.
- The road resolver joins drawn roads up: an end just short of a road runs on to meet it, an end that overshoots a road is trimmed back, ends drawn on top of each other meet, and junctions closer than half a road width merge. Generated roads give way to a hand-drawn road they run alongside (under 30 degrees, closer than a road width between kerbs), so no sliver blocks are left between them.

### Changed (v2 roads, step 1: road network)
- Roads come from a road network (`NetworkRoadStage`, now the default) instead of the grid stage: road sources (`IRoadSource`; the grid is `GridRoadSource`) give road paths (`RoadPath`, `RoadLayout` on the state for hand-drawn roads later), `RoadResolver` clips them to the town and finds the junctions, and `NetworkBlockBuilder` cuts the blocks out of the carriageway (`RoadGeometry`). Grid towns come out the same (checked against golden files recorded from the v1 stage, `Tests/Editor/Golden`). See `docs/design/v2-curved-roads.md`.
- Street edges store their centreline (`points`), road path and pavement width; blocks store frontages (`BlockFrontage`: runs of the outline along one road, with the junctions at each end). `StreetEdge.controlPoints` (never used) is gone.
- Road, junction and block ids come from the roads (`RoadIds`), not from the order they were made. **Block ids change**, so lots, buildings and dressing differ from before when the Roads stage is next generated, even with the same seeds.
- Data version 6: saved towns are converted when opened and look the same. The first Roads generation afterwards matches block kind edits to blocks by position.

### Added (find usages)
- Find Usages window (`UsagesWindow`, `UsageFinder`): lists every catalog, dressing kit, road kit and district profile slot that uses a prefab, material or other asset; click one to select it. Open it from Assets > TownForge > Find Usages, GameObject > TownForge > Find Usages (a generated object in the scene looks up its prefab) or Tools > TownForge > Find Usages. Its eyedropper picks an object in the Scene view, outlining the one under the mouse.

### Changed (loose ends)
- `StackedBuildingProvider.topPlacement`: Above Last Floor (the top is one more storey, as before) or On Last Floor (a roof modelled on a floor's pivot, such as Synty's high-rise roofs, which floated a storey up before).
- Yard props have a Ground Radius (`DressingProp.groundRadius`): the ground they keep clear of fences, paths and other props. Give trees their trunk's spread so big canopies fit and overhang fences; canopies are still kept mostly off the building, and props stay apart by part of their reach.
- Driveways keep clear of the side fence (moving in towards the building when a lot is tight), so parked cars no longer clip it.

### Added (catalog helper)
- Click the door in a Front Yaw preview to set Door Offset from the mesh under the click (`DoorFinder` ray-casts the prefab's meshes). A click on a closed door slides down to its bottom. When the way out from the door has a drop bigger than a step, it offers a Height Offset that brings the door to the ground (Set Height or Keep).
- Prefabs with a child named like a door ("Door", "Entrance") are set up automatically when added to a catalog (Front Yaw from the side the door is on, Door Offset, Height Offset); **Find Doors** on the catalog and **Find Door From Child** on each preview redo it.
- The Front Yaw preview is larger (128 px).

### Added (polish)
- EditMode tests (`Tests/Editor`): determinism (regenerate, replay, re-roll), lot, building, path and fence geometry, and stale marking. They build their own greybox town in memory.
- Editing a district profile, premade catalog or dressing kit marks the affected stages stale in every state that uses it (`StaleMarker`); the builder's "changes don't mark stages stale" note is gone.
- `TownForgeBuilder` Mark Static option (on by default): generated objects are batching- and reflection-probe-static in the editor.

### Changed (polish)
- Terraced corner lots are cut to a building's width (`EdgeLotSplitter.Split` takes an optional corner width picker) instead of the full depth of the crossing row, so corner buildings join the terrace. Terraced layouts change for the same seeds.

### Added (dressing)
- Dressing stage (`LotDressingStage`), in the default pipeline. Per lot, from the district profile's `DressingKit`: a path from the front door to the pavement, an optional driveway with a parked prop, a street fence with gaps for them, and yard props by zone (front, back, any). Fences between lots are placed once per shared edge. Lots can be locked or re-rolled one at a time.
- Scene builder adds lot surfaces (each block behind its pavement, at kerb height) and path and driveway meshes.
- `BuildingRequest.SetFootprint`; building records keep the footprint so dressing can find the front door.
- Greybox sample adds suburb and downtown dressing kits (grass, paths, driveways, fences, trees, bins, sheds, a car).

### Changed (dressing)
- Buildings stand at kerb height (level with the pavement and dressed lots). `PremadeEntry` and `StackedBuildingProvider` gain `heightOffset` (sink a plinth, lift a low building) and `doorOffset` (where paths lead); the street preview marks the door.
- Frontage lots: a leftover too short for its own lot is now split with the last lot when absorbing it would exceed the max frontage, instead of making one lot up to max + min wide.
- Fences fill each run end to end (slight overlaps) instead of leaving gaps at the ends.
- Paths run on under the building (`DressingKit.pathUnderBuilding`, default 1 m) so they meet the wall or steps behind a roof overhang.
- State data version 5: dressing is stored per lot (`DressingRecord`). `MeshData` is shared by the road and dressing meshes. `TownGenerationState.KerbHeight` gives the kerb height with or without a road kit.

### Added (front picker)
- Front Yaw fields on premade entries and stacked providers draw door-side buttons (+Z, +X, -Z, -X) and a street-view preview of the prefab (`FrontYawAttribute`, `FrontYawDrawer`).

### Added (road kit)
- Generated road meshes replace the placeholder road cubes: the road surface (town area minus blocks) and raised pavements with kerb faces, triangulated with Clipper2, with world-space UVs and optional mesh colliders.
- `GridRoadSettings.pavementWidth`; blocks record it, and lots are cut from the block minus its pavement (`BlockGeometry`).
- `RoadKit` asset (on the state): surface materials, kerb height, UV scale, and `KitPiece` prefab slots for crossings (tiled across the road at each junction), street lamps (spaced along pavements) and corner props. Placement is deterministic and needs no seed (`RoadFurniture`).
- Greybox sample adds a road kit with pavement and kerb materials, a zebra crossing and a lamp.

### Added (lot strategies)
- `ILotStrategy` on `DistrictProfile` (`[SerializeReference]`, picked from a menu in the profile inspector): `FrontageLotStrategy` (detached plots, the previous behaviour), `TerracedLotStrategy` (building-first: lot widths come from the providers' footprints, so rows are wall to wall) and `WholeBlockLotStrategy` (one lot per block).
- Optional corner reservation: a lot at each convex block corner where two roads cross, spanning both rows' depths and tagged `corner`.
- `IFootprintSource` (implemented by the premade and stacked providers) lists the footprints a provider can build.
- `EdgeLotSplitter` and `LotSplitContext`: shared edge-walking lot cutter for custom strategies.

### Changed (lot strategies)
- Lots along an edge now start and stop where the edge is still free (after corners and earlier rows), instead of being clipped into slivers.
- Greybox Downtown uses terraced lots.

### Added (districts and building providers)
- **Districts**: polygons on the state, each with a `DistrictProfile` (tags, lot settings, building settings, building providers). Blocks use the district under their centre; the rest use `defaultProfile`. Scene handles, gizmo colours and an Add District button in the builder inspector.
- Lots record their district and tags (profile tags, plus `corner` when they touch a crossing road).
- `IBuildingProvider` with `PremadeBuildingProvider` (weighted entries from a `PremadeCatalog`, filtered by tags and fit) and `StackedBuildingProvider` (base + floors + optional top sharing one pivot). Providers are stored with `[SerializeReference]`; the profile inspector has an Add Building Provider menu.
- `PremadeCatalog`: per-prefab front turn, required tags, weight, and a footprint measured from the meshes (`PrefabMeasure`). Catalog inspector: add selected prefabs, re-measure; Assets > Create > TownForge > Premade Catalog From Selected Prefabs.
- `BuildingSettings`: side gap (0 = terraced) and fill-frontage preference. `LotFrame` is public so providers can place footprints.
- Greybox sample now makes a catalog, Suburb and Downtown profiles and a Downtown district.

### Changed
- `SimpleBuildingStage` is now `LotBuildingStage` and builds from the lot's district profile.
- `PiecePlacement` stores the prefab directly.
- State data version 4: lot and building settings moved from the state into profiles. Old buildings are cleared and the Lots and Buildings stages marked stale.

### Removed
- `PieceSet`, `PieceDefinition` and `BuildingSettings.requiredTag` (replaced by profiles, catalogs and tags).

### Added (blocks and polygon lots)
- Clipper2 2.0.1 (Boost licence) copied into `ThirdParty/Clipper2` as its own assembly, with a per-assembly `csc.rsp` (nullable on, Unity static-cleanup analyser off).
- **Blocks** are generated by the Roads stage, through an `IBlockBuilder` so road generators and block builders can be paired freely. (A short-lived separate Blocks stage is migrated away: data version 3.)
- `GridBlockBuilder`: each grid cell clipped to the town area with Clipper2; blocks can be concave and have holes, and record which edges face roads. Block kind (Normal, Park, Empty) can be changed while Roads is generated, and is kept as an override while it still matches the block.
- `BlockLotStage` (replaces `GridLotStage`): cuts lots at right angles along each road edge, longest edge first, clipping each to what is left of the block, so lots are polygons. New `LotSettings.maxDepth`.
- Buildings are fitted to the lot polygon (footprint tested against the outline, stepping back from the street if needed).
- Block gizmos coloured by kind; block selection (circle markers) and a Kind dropdown in the builder inspector.

### Fixed (geometry review)
- Lots touching the town bounds were kept on two sides and dropped on the others; containment now shrinks lots by 1 cm first.
- Lot edits could land on a different lot after a lot re-roll or settings change. Lot IDs now come from grid position, edits store the lot centre and only apply if it still matches (stale edits are removed with a warning), and the editor warns before a re-roll.
- A road line passing exactly through a polygon corner could miss the edge; crossings now classify each vertex once.
- Clipped road pieces shorter than the road width are skipped (no orphan nodes or centimetre roads).
- Lot and road settings are clamped in code, so values set from scripts can't hang generation.

### Removed
- `OrientedBox` (bounds and ignore areas are now polygons).

### Added
- Core data model: `TownGenerationState`, street graph, lots, lot overrides, building records, piece definitions and piece sets.
- Deterministic seeding helpers (`SeedUtil`).
- `IHeightProvider` with a flat implementation (elevation hook for v3).
- Polygon town bounds and ignore areas (convex or concave; ignore areas act as holes): `AreaPolygon`, `TownArea`, `Polygon2D`.
- v1 stages: `GridRoadStage` (jittered, rotatable grid clipped to the area), `GridLotStage` (rectangular lots facing the roads, overrides re-applied), `SimpleBuildingStage` (one weighted piece per lot, per-lot re-roll and lock).
- `TownForgeBuilder` component: builds greybox roads and building instances from the state, draws gizmos.
- Editor: builder inspector (settings, stage buttons, lot selection, delete lot, lock and re-roll building), scene handles for area points, and Tools > TownForge > Create Greybox Sample.
- Stage framework: `IGenerationStage`, `GenerationContext` and `TownGenerator` (generate, re-roll, accept, unaccept, clear, replay; later stages go stale when an earlier stage regenerates).
