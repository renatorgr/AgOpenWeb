# AgOpenWeb (fork): ISOBUS test build

This is a **test build**, made for one ISOBUS tractor and sprayer (fork issues #830 and #832). It is not a release and not
the beta. Use it only for that test, then go back to the app you have installed.

It is the fork's beta of 29 December 2026 (commit 57dd5bd9) with **one change**: the virtual terminal's native library
(`isoshim.dll`) answers an implement that asks the terminal's language and units (PGN 65039). Without it, every such
request is refused (NACK), and an implement that waits for the answer loads its screens and never lets them be shown:
the card says the screens are loaded but the implement does not let them be shown yet. The cause and the fix belong to
SharpIsoTerm, the library the VT card uses (https://github.com/chriskinal/SharpIsoTerm/issues/12). When its own fix is
in a release and in the fork's beta, this build is no longer needed.

The window's title says **AgOpenWeb (fork, ISOBUS test)** and *About* shows the version **26.8.1-isobus-test**, so you
can always tell it from the installed app.

## How to try it

1. Tractor parked, the sprayer **not spraying**.
2. Close the AgOpenWeb you have installed (two copies can't run at once). This build uses the same settings and fields.
3. Unzip this folder anywhere (the Desktop is fine) and run `AgOpenWeb.Desktop.exe` from it. The installed app is not
   changed.
4. Connect the CAN adapter as before and open the VT card.
5. What should happen: the implement's screens load as before, then **show on the card**. If they don't, note what the
   card says.
6. Whatever happens, make a bug report (File menu › *Bug Report*), and press **Save the Report** (*Send Report* does not
   take a test build). Send the zip it saves to the person who gave you this build.
7. Close this build and start your installed AgOpenWeb again.

## What is in it

| File | What it is |
|------|------------|
| `isoshim.dll` | SharpIsoTerm 0.1.5's native library, built again with `language-65039.patch` |
| `language-65039.patch` | The only change to SharpIsoTerm's source |
| `SharpIsoTerm-LICENSE.txt`, `SharpIsoTerm-THIRD-PARTY-NOTICES.txt` | SharpIsoTerm's MIT licence, and AgIsoStack++'s, built into the library |

`isoshim.dll` SHA-256: `0e4390bc21673103c66b11b132ff79c3cba335325ed5c63ac5fa3818bec5305d`

### How the library was built

- SharpIsoTerm 0.1.5 (the release the app pins), `native/isoshim.cpp` changed by `language-65039.patch`: after each
  terminal's `initialize()`, its language command interface is given English, a point for decimals, 24 h time,
  dd/mm/yyyy dates and metric units, set to send them at its address claim, and initialised, so a Request for PGN 65039
  is answered.
- AgIsoStack++ at the commit SharpIsoTerm 0.1.5 pins, 700d009f5c6d0e8ad584d65fc7327edc73b5eb2f.
- Cross-compiled on Linux with llvm-mingw 20261006 (UCRT, x86_64), `cmake -G Ninja -DCMAKE_BUILD_TYPE=Release
  -DCMAKE_SYSTEM_NAME=Windows -DCMAKE_C_COMPILER=x86_64-w64-mingw32-clang -DCMAKE_CXX_COMPILER=x86_64-w64-mingw32-clang++
  -DISOSHIM_STACK_DIR=<AgIsoStack++ checkout>`, target `isoshim`, then `x86_64-w64-mingw32-strip --strip-unneeded`. The
  same build of the unchanged source gives a library within 6 bytes of the one in SharpIsoTerm's release.
- Checked against a pretend implement on a virtual bus: unchanged, a Request for PGN 65039 is NACKed; with the patch the
  terminal sends PGN 65039 (`18FE0F26 656E40000000FFFF`) at its address claim and in answer to a direct and a global
  request, and NACKs nothing. Only the tractor can show that the implement then lets its screens be shown.

`deploy/windows/package.sh` puts this library in place of the one the package brings, checks its SHA-256, and adds these
files to the zip. This branch (`test/isobus-language-65039`) is not for merging.
