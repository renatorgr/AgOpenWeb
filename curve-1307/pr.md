## What changed

The passes beside a curve go on past a bend near A or B, to the end of the 200 m extension, as the curve itself does.

A pass is the curve offset, then extended 200 m at each end that the offset kept. On the inside of a bend near an end, the offset takes away the end of the curve and the first metres of the straight past it. The end then counted as lost, and the pass stopped there, inside the field. When only a few points were left past the bend, the direction of the extension was made from points on both sides of it, and it was wrong.

`CurveProcessing.CurvePass` now makes such a pass from the curve with its extensions on, as AgOpenGPS does (`CABCurve.cs:83`, `GetExtendedReferenceCurve`, used by `BuildNewOffsetList` at line 344). It keeps the first 10 points past the curve at both ends, and `ExtendPass` goes on from there. Both the line steered and the planner's passes come from it, so both change. The U-turn method before the planner asks its questions of the same pass too (is there room to land on it, is it worked).

Two things are ours, not AgOpenGPS's:

- Only a pass with a lost end, or with a bend within 15 m of A or B, is made this way. Every other pass is made as before.
- The first metres past an end are refused when the way to them comes nearer the curve than the pass does. So a pass that does not fit between the arms of a U still has no tail (#694).

The field of the issue, with passes of 2 m, in metres of each pass inside the field:

| Pass | From the curve | develop | this PR |
|---|---|---|---|
| 27L | 54 m | runs out over the boundary at B | 303 m, parallel to the curve's extensions |
| 28L | 56 m | 180 m | 294 m |
| 33L | 66 m | 148 m | 247 m |
| 50L | 100 m | 61 m | 74 m |

Not changed:

- A line moved sideways to be saved (a driven curve, a reference line nudged): `CreateOffsetCurve` is as before.
- Where the two extensions of a pass cross, they go on past each other (AgOpenGPS stops them there). A pass further in than the middle of the field (from 54L on here) has only one of them.

**Tests**

- `CurvePassPastBendTests`, 21 tests: bends of several angles at A, at B and at both, a sharp corner near one end, the arms of a U, a curve whose ends face each other, a line moved to be saved. 16 of them fail on develop.
- `PassMeasuredPastBendTests`, 3 tests: a pass that is steered is in the field, has room to land and counts as worked once it is painted, and its cover is looked for on the line that is steered.
- Four planner and U-turn tests are adjusted, because the passes they use are longer now. In two, the place on a pass is told from the start of its stretch (the same ground as before). One case of field G25 uses pass -27 in place of -29, which now runs past the tip of the field. `CurveTurnAlignmentTests` draws the next pass as the app does.
- Tried besides, not in the PR: 6,000 random curves with bends of up to 60°, each pass compared with the offset of the curve lengthened by 200 m at both ends. None differs.

## Related issue

Closes #1307

## Pre-submit checklist

- [x] An issue the maintainers accepted, and this PR delivers all of it
- [x] `dotnet build` succeeds with no errors
- [x] `dotnet test` passes
- [x] A fix: a unit test that fails on `develop` and passes with the fix. A feature: unit tests and a harness scenario that drives it
- [x] No budget in `TestData/ArchitectureBudgets.txt` or the hot-path tests raised to pass
- [ ] After Release 1: the signed report of a clean harness round is the last commit ([how](https://github.com/AgOpenGPS-Official/AgOpenWeb/blob/develop/Docs/HARNESS_ROUND.md))
- [x] Tested on: Linux (headless), the page in Chromium at 1280 x 800, in the simulator

## Screenshots

The passes beside the curve of the issue, before and after.
