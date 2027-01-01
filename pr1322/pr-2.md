## What changed

The passes beside a curve go on past a bend near A or B, to the end of the 200 m extension, as the curve itself does, and as AgOpenGPS's passes do.

A pass is the curve offset, then extended 200 m at each end. On the inside of a bend the offset takes points away. That went wrong in three ways:

- **Near A or B it took away the end of the curve** and the first metres of the straight past it. The end counted as lost, and the pass stopped there, inside the field (#1307).
- **When it took away only some points near the end**, the extension was laid along the last points that were left, which still pointed into the bend. The 200 m then ran the wrong way: pass -36 of `I03 slant|Curve wave|3m-r6` ended 11 m beside AgOpenGPS's pass.
- **Inside the tightest bends it left short pieces** that lie across the passes going round the corners, and each of them was a pass.

`CurveProcessing.CurvePass` now makes every pass that a bend takes a point from out of the curve with its extensions on. AgOpenGPS does it for every pass (`CABCurve.cs:83`, `GetExtendedReferenceCurve`, used by `BuildNewOffsetList` at line 344). Where nothing of the curve is left, there is no pass. Both the line steered and the planner's passes come from it, so both change. The U-turn method before the planner asks its questions of the same pass too (is there room to land on it, is it worked).

So a pass can get longer or shorter. Each pass that is a metre or more shorter had a stretch that does not lie on AgOpenGPS's pass, and the list is in the walk report below.

`#1307 rounded|Curve rounded corners|6m-r6|hard`, metres of each pass inside the field:

| Pass | develop | this PR |
|---|---:|---:|
| -8 and further out | 333 and more | the same |
| -9 | 286 | 310 |
| -10 | 175 | 285 |
| -12 | 136 | 228 |
| -14 | 102 | 167 |
| -16 | 71 | 103 |
| -17 | 61 | 72 |
| -18 | 49 | 44 |
| -19 to -23 | 41, 36, 28, 18 and 5 | no pass |

Three things are ours, not AgOpenGPS's:

- A pass that no bend takes a point from is made as before: the curve offset, then extended.
- We keep the first 10 points past the curve, and `ExtendPass` goes straight on from there for 200 m. Where the extensions of two sides of a bend cross, AgOpenGPS's pass stops and ours goes on, as on develop. It shows only on the innermost passes: with passes of 2 m on the field of the issue, on three of them.
- The points past an end are refused when the way to them comes nearer the curve than the pass does. So a pass that does not fit between the arms of a U still has no tail (#694).

Not changed: a line moved sideways to be saved (a driven curve, a reference line nudged). `CreateOffsetCurve` is as before.

**Walk report:** in the comment below, develop against this PR, with every difference explained.

**Tests**

- `CurvePassPastBendTests`, 27 tests: bends of several angles at A, at B and at both, a sharp corner near one end, every pass of five curves against AgOpenGPS's way (within half a metre, both ways), the arms of a U, a curve whose ends face each other, a line moved to be saved. 21 of them fail on develop.
- `PassMeasuredPastBendTests`, 3 tests: a pass that is steered is in the field, has room to land and counts as worked once it is painted, and its cover is looked for on the line that is steered.
- Four planner and U-turn tests are adjusted, because the passes they use are longer now. In two, the place on a pass is told from the start of its stretch (the same ground as before). One case of field G25 uses pass -27 in place of -29, which now runs past the tip of the field. `CurveTurnAlignmentTests` draws the next pass as the app does.
- Tried besides, not in the PR: every open curve of the corpus with every rig, 24,455 passes, each compared point by point with the offset of the curve lengthened by 200 m at both ends. They lie 0.32 m apart at most, at the far end of the 200 m.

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
