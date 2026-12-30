## What changed

The map draws the new width of a tool with one section as soon as it is changed.

The Scene is sent again when a section's span changes, but `SceneProjector.SceneFingerprint` looked only at the sum of its two edges. A section in the middle of the tool keeps that sum at any width. Each edge now counts by itself.

## Related issue

Closes #1295

## Pre-submit checklist

- [x] An issue the maintainers accepted, and this PR delivers all of it
- [x] `dotnet build` succeeds with no errors
- [x] `dotnet test` passes (CI on my fork: https://github.com/renatorgr/AgOpenWeb/actions/runs/52695573544)
- [x] A fix: a unit test that fails on `develop` and passes with the fix: `SectionWidthOnMapTests.The_Scene_is_sent_again_when_the_width_of_a_tool_changes(1)`
- [x] No budget in `TestData/ArchitectureBudgets.txt` or the hot-path tests raised to pass
- [ ] After Release 1: the signed report of a clean harness round is the last commit (not yet required)
- [x] Tested on: Linux (.NET 10), headless, the app's own simulator

## Screenshots

A section set from 1 m to 3 m: before and after.

<img width="800" height="660" alt="before-develop-cb81138" src="https://github.com/user-attachments/assets/2629d82d-5dbc-46a5-969d-bd9d621e36ab" />

<img width="800" height="660" alt="after-with-fix" src="https://github.com/user-attachments/assets/b7558767-26b4-41c6-91a8-057376d8efda" />
