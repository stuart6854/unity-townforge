# Changelog

## [0.1.0] - Unreleased
### Added
- Core data model: `TownGenerationState`, street graph, lots, lot overrides, building records, piece definitions and piece sets.
- Deterministic seeding helpers (`SeedUtil`).
- `IHeightProvider` with a flat implementation (elevation hook for v3).
- Stage framework: `IGenerationStage`, `GenerationContext` and `TownGenerator` (generate, re-roll, accept, unaccept, clear, replay; later stages go stale when an earlier stage regenerates).
