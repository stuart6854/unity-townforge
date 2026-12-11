# Changelog

## [0.1.0] - Unreleased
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
