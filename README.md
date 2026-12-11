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
3. **Lots** – Normal blocks are split into polygon lots along their roads. Lots can be edited or deleted.
4. **Buildings** – modular assembly per lot. Re-roll all, or individual lots.
5. **Dressing** – props and details.

All stage output, seeds and designer overrides are stored in a `TownGenerationState` asset, so a layout can always be regenerated.

## Quick start

1. Tools > TownForge > Create Greybox Sample (creates `Assets/TownForge Greybox`).
2. Add a **Town Forge Builder** component to a GameObject. Assign `Greybox Town` as its state and `Materials/Road` as its road material.
3. In its Inspector, run each stage in order: Generate (or Re-roll), then Accept.
4. Click a block marker (circle) in the Scene view to change its kind, or a lot marker (square) to delete the lot or lock/re-roll its building.

## Third-party

- [Clipper2](https://github.com/AngusJohnson/Clipper2) by Angus Johnson, Boost Software License 1.0. See `com.stumillman.townforge/ThirdParty/Clipper2`.

## Roadmap

- **v1** – grid roads, rectangular lots, modular buildings, editor workflow.
- **v2** – spline meshes (curved roads, fences, walls).
- **v3** – elevation: generation follows terrain, then flattens under roads and lots (non-destructive).
