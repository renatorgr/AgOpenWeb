# AgOpenWeb (fork): ISOBUS test build 2

This is a **test build**, made for one ISOBUS tractor and sprayer (fork issues #830 and #832). It is not a release and not
the beta. Use it only for that test, then go back to the app you have installed.

It is the fork's code of 30 December 2026 (it has the fix for a field's lines lost as the field opens, fork #842) with
**two changes** to the virtual terminal's native library (`isoshim.dll`, from SharpIsoTerm, the library the VT card uses):

1. **The VT answers an implement that asks its language and units (PGN 65039)** (`language-65039.patch`, as in test
   build 1). Without it every such request is refused (NACK), and the sprayer never went past its first screens, which
   it keeps hidden. With it (test build 1, 30 December) the sprayer went on to send its full screens.
2. **The VT takes an object that a later transfer replaces with an object of another type**
   (`agisostack-replace-object-type.patch`). The library refused that (it cites ISO 11783-6:2018 4.6.10.3) and threw the
   implement's screens away. The sprayer's full screens do it once (object 39200 is a soft key in one part and an object
   pointer in a later one), and so does the tractor ECU's AUX part (objects 32006, 32011 and 32012, object pointers
   replaced by auxiliary inputs). Their own terminals take both. Only the Working Set and Working Set Special Controls
   objects must keep their type.

The cause and the fix belong to SharpIsoTerm (https://github.com/chriskinal/SharpIsoTerm/issues/12). When its own fix is
in a release and in the fork's beta, this build is no longer needed.

The window's title says **AgOpenWeb (fork, ISOBUS test 2)** and *About* shows the version **26.8.1-isobus-test2**, so
you can always tell it from the installed app.

## How to try it

1. Tractor parked, the sprayer **not spraying**.
2. Close the AgOpenWeb you have installed (two copies can't run at once). This build uses the same settings and fields.
3. Unzip this folder to a short path such as `C:\AOW` (a long one gives Windows' "Path too long") and run
   `AgOpenWeb.Desktop.exe` from it. The installed app is not changed.
4. Open **one** VT card only, and keep the tractor's own terminal on another terminal number than ours (or off).
5. What should happen: the sprayer's screens load (to 100 %), then **show on the card**. The tractor's own pages may be
   there too: the arrow beside "Implement" in the card's header switches between them.
6. Whatever happens, make a bug report (File menu › *Bug Report*), and press **Save the Report** (*Send Report* does not
   take a test build). Send the zip it saves to the person who gave you this build.
7. Close this build and start your installed AgOpenWeb again.

## What is in it

| File | What it is |
|------|------------|
| `isoshim.dll` | SharpIsoTerm 0.1.5's native library, built again with the two patches |
| `language-65039.patch` | The change to SharpIsoTerm's `native/isoshim.cpp` |
| `agisostack-replace-object-type.patch` | The change to AgIsoStack++, the ISOBUS library inside it |
| `SharpIsoTerm-LICENSE.txt`, `SharpIsoTerm-THIRD-PARTY-NOTICES.txt` | SharpIsoTerm's MIT licence, and AgIsoStack++'s, built into the library |

`isoshim.dll` SHA-256: `732ba3089e678bb120f08f158b73600d2e8f977b238d6bc842a0842beaeea4c6`

### How the library was built

- SharpIsoTerm 0.1.5 (the release the app pins) with `language-65039.patch`: after each terminal's `initialize()`, its
  language command interface is given English, a point for decimals, 24 h time, dd/mm/yyyy dates and metric units, set
  to send them at its address claim, and initialised, so a Request for PGN 65039 is answered.
- AgIsoStack++ at the commit SharpIsoTerm 0.1.5 pins, 700d009f5c6d0e8ad584d65fc7327edc73b5eb2f, with
  `agisostack-replace-object-type.patch`.
- Cross-compiled on Linux with llvm-mingw 20261006 (UCRT, x86_64), `cmake -G Ninja -DCMAKE_BUILD_TYPE=Release
  -DCMAKE_SYSTEM_NAME=Windows -DCMAKE_C_COMPILER=x86_64-w64-mingw32-clang -DCMAKE_CXX_COMPILER=x86_64-w64-mingw32-clang++
  -DISOSHIM_STACK_DIR=<AgIsoStack++ checkout with the patch>`, target `isoshim`, then `x86_64-w64-mingw32-strip
  --strip-unneeded`. Its functions and the Windows libraries it uses are those of the library in SharpIsoTerm's release.

### How it was checked

On a pretend bus, with the object pool transfers recorded in the bug reports of 30 December replayed byte for byte (the
Linux build of the same sources):

| Replayed | SharpIsoTerm 0.1.5 + patch 1 | + patch 2 |
|----------|------------------------------|-----------|
| The sprayer's full screens on a new terminal | refused at object 39200 | taken, 10534 objects, selectable, shown |
| The sprayer's hidden screens, then its full ones | hidden ones taken, full ones refused at 39200 | both taken, selectable, shown |
| The tractor ECU's screens, then its AUX part | screens taken, AUX part refused at 32006, screens thrown away | both taken |

Only the tractor shows whether the screens then work as they should.

`deploy/windows/package.sh` puts this library in place of the one the package brings, checks its SHA-256, and adds these
files to the zip. This branch (`test/isobus-language-65039`) is not for merging.
