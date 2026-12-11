# Clipper2 (third-party)

Polygon clipping and offsetting library by Angus Johnson.

- Source: https://github.com/AngusJohnson/Clipper2, tag `Clipper2_2.0.1` (commit `21ebba05db8894f0c7217ad35ea518080f324946`), folder `CSharp/Clipper2Lib`.
- Licence: Boost Software License 1.0, see `LICENSE.txt`. Keep the licence file and source headers.
- Copied unmodified. Compiled as its own assembly (`Clipper2Lib`, not auto-referenced).
- `csc.rsp` (ours) turns nullable annotations on, as in Clipper2's own project, and silences Unity 6.7's static-cleanup analyser (UAL0010, UAL0013) for this assembly only.

To update, replace the `.cs` files with the ones from a newer tag and update this file.
