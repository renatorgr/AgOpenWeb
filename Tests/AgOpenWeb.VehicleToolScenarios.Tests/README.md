# Vehicle & Tool scenarios: the careful and the careless operator

An end-to-end harness for the Vehicle & Tool settings: the tractor's measurements, the GPS
and roll setup, the implement (type, dimensions, sections, offsets), and the profiles that
keep them.

The whole backend runs in the test process, as the Desktop head boots it, on a temporary
`AGOPENWEB_DATA` folder (the same rig as `AgOpenWeb.FieldScenarios.Tests`). Settings go in
exactly as the web client sends them (`config.set|key:value`, `profile.*`).

A simulated **real machine** (`TruthMachine.cs`) drives it:

- a bicycle model at the pivot axle (the rear axle of a tractor, the front axle of a combine),
  steered by a motor with its speed and lag (Keya, Cytron, IBT-2, Danfoss valve);
- the implement on its real linkage: mounted front or rear, trailed (a towed axle following
  its drawbar), or tow-between with its tank;
- the antenna on the cab, which moves sideways when a cross slope tilts the machine;
- the receiver and IMU of the Boards simulator (`SystemSpec`): a UM982 or two F9Ps send
  `$PAOGI` with the dual heading and roll, an X20P or F9P sends `$PANDA` with the IMU's roll
  and heading (TM171, BNO085, BNO085 RVC) or none.

Its sentences go through AgOpenWeb's real parser, heading fusion, roll correction, guidance
and section control, and the steer angle AgOpenWeb computes steers the machine back. Every
field run (`FieldRun.cs`) makes a field with an AB line, starts a job with automatic
sections, types the operator's settings, and drives passes side by side with AutoSteer on,
turning by hand at the headland. Distances are measured on the real implement: how far it
ran from its pass line, the gaps and overlaps between passes, how far AgOpenWeb's implement
is from the real one, the steer angles sent, how long the sections were on.

Two operators:

- **Careful** (`CarefulOperator.cs`): five vehicles (`Machines.cs`: a Case Puma 180 CVX with
  a UM982, a vineyard tractor, a 300 hp tractor, an articulated 4WD, a combine) with the
  implements they pull (8 m mounted sprayer in 8 sections, 10 m trailed sprayer, 3/6/12 m
  front, rear, trailed and TBT, side-shifted mowers, hay rakes, a grain header), on flat
  ground and across a 6° slope, with every GPS, IMU and motor of the Boards simulator. Then
  every machine is saved as a profile, AgOpenWeb restarted, and each one loaded back.
- **Careless** (`CarelessOperator.cs`): about 45 mistakes driven on the real machine
  (measures in cm in a metre box, wrong signs, forgotten values, a dual antenna set up the
  wrong way, a roll sensor never calibrated or zeroed on a slope, section widths in metres,
  an overlap as wide as the boom, a trailed sprayer set as mounted, settings changed with
  AutoSteer on), about 60 impossible values typed into the settings, and profile names and
  picker buttons used the wrong way.

Some careless values cannot be typed in the web client as they are sent here; they are sent
anyway, because the host is the last line: any browser on the LAN can send any command.

## The settings sweep

`SettingsSweep.cs` flips every guidance, AutoSteer, machine, tool and vehicle setting the
operator can change, one at a time, on the careful Puma with its 8 m sprayer, and checks that
something measurable changed: the steer angle AgOpenWeb computes, the bytes of a PGN it sends
to the modules, the sections, or the pass. A setting that changes nothing is a finding
(`SETTING-NO-EFFECT`), whatever the reason, so a setting added tomorrow and never connected is
caught too. Each setting has a probe (`SweepProbes.cs`) that drives what it is about: a weave
across the line (steering; from a single antenna with a drifting IMU, or with none, for the
heading settings), a 6° side slope (roll), a reverse (dual, and single antenna with an IMU),
2 and 20 km/h, an RTK drop, a nudge, a manual U-turn, a free drive across the passes, section
strips worked and driven back over (also 0.2 m to the side), the steer module's switches. Each
probe is driven three times with the setting at its base value (the noise), then with the
setting changed; a change has to stand out of the noise, and a section switch is compared with
the same switch in the base runs (the switch off entering worked ground moves up to 4 m
between identical runs, the switch on leaving it hardly at all). A section that switched a
different number of times between the base runs can't be compared switch by switch: its row
says so ("noisy") and it is not judged. After each change the sweep reads the value back from
the store; one the app refused or clamped (`VehicleToolLimits`, a range) is reported as
`SWEEP-FLIP-REFUSED` with the app's reason, and its probe is not judged (it would read as no
effect). The probes run faster than real time, except the free drive (the pass is picked again
at most every 0.66 s of the wall clock) and either side of each end of a section strip (the
look-ahead and turn-off times are counted on the wall clock): the distance the look-ahead on,
look-ahead off and turn-off delay cover at 8 km/h, plus 5 m for the pose estimator's speed to
settle, and at least 15 m. A trailed implement comes up to each strip over 50 m in real time,
so its hitch has settled. A setting in seconds may still show a larger effect than on the
tractor, and the sweep asks only whether it acts. A strip that paints less than the
implement's width is reported on its own (`SECTIONS-PAINT-SHORT`).

The settings come from the source, not a list: every key the host's config bridge handles
(`ApplyConfigSet`'s case labels, `or` and `when` included) and every key the web client sends
(`data-key`, `data-cfg`, `data-cfgnum`, `data-tgl`, `cfgSend`, and quoted `'prefix.key'`
literals with a prefix the bridge knows, such as the wizards' `wzNum` and `wzTgl` keys; a
literal the host routes as a command is not a setting). A key nobody sweeps is reported
(`SETTING-NOT-SWEPT`), and so is a key the client sends that the host ignores
(`SETTING-IGNORED-BY-HOST`). A scan that finds no `ApplyConfigSet`, or fewer than 100 keys in
it, is a `HARNESS` finding rather than an empty list. Display-only settings are in the table
too, expected to change nothing. `PgnTap.cs` keeps a copy of every datagram the real UDP
service sends and answers as a steer module (PGN 253: the wheel angle, the switches), sent to
port 9999 on the loopback so it takes the whole receive path (the steer module counts as
connected).

The rig reports no network interfaces, so everything AgOpenWeb sends to the modules goes to
127.0.0.1:8888 only, never to the LAN: a module on the bench (an AiO saves steer and machine
settings to its EEPROM) gets nothing. The tap records every datagram before it leaves. UDP
port 9999 must be free (no AgOpenWeb or other harness running on the machine).

The report gets one table, a row per setting: from and to, the probe, what was expected,
what changed, and the verdict.

## Forwards or reverse at the start (fork)

`StartDirection.cs` drives the first metres after a start with one antenna, where the app cannot yet
tell forwards from reverse (the first movement is taken as forwards), and with two antennas while the
heading between them does not come (the app then works as with one). Each start is a short story on
the truth machine, standing, backing out or driving out, with the receiver's sentences, the IMU's
heading from a new zero at every power-up, and the steer module's wheel angle (PGN 253):

| Start | What it drives |
|---|---|
| S1, S2 | parked, the app closed and opened, backing out and driving out forwards |
| S3 | nothing kept: backs out, then a bend |
| S4, S5 | the heading the wrong way round with AutoSteer on (paused, and steering while backing): it is turned round only once AutoSteer is off |
| S6, S17 | moved with the app off: started somewhere else, and 2 m away with RTK fixed both times |
| S7 | parked back on the same spot the other way round, with the app off (the stated limit) |
| S8 | one antenna and no IMU |
| S9 | two antennas: the heading the antennas' own and kept where it parks; nothing said, nothing turned (a bend backing with the wheel angle sensor the wrong way round) |
| S10 | the kept heading's file cut short by a power cut |
| S11 | careless: the wheel angle sensor the wrong way round (Invert WAS) |
| S12 | the key off and on with the tablet left on |
| S13 | no steer module: only the travel rule can tell |
| S14 | Fork Extras › *Forwards or reverse known at the start* switched off: as the official app |
| S15 | the app opened with the tractor already backing off the spot |
| S16 | parked with RTK fixed, started on RTK float with the position reading 2 m off |
| S18, S19 | two antennas: the antennas' heading lost while backing, and while standing before backing out (trees, the second antenna's cable): the antennas' last heading goes on |
| S20 | two antennas: parked, the app closed and opened, backs out before the antennas' heading comes |
| S21 | Dual GPS on with the second antenna unplugged: backs out, then a bend |

The measure is the machine's own nose and way of travel against what the app says at every fix: the
heading's error and whether forwards or reverse is right while standing, a metre after the first
move, and the distance from which both stay right (the report's *Starts* table, with what the
operator was told). A start that does not go as its story says is a finding (`START-...`), with the
app's bug report dump as evidence, like any drive. About 4 minutes; they run with the careful
operator, or alone with `AGOPENWEB_SCENARIO_OPERATOR=start`.

## The random careless user (fork)

The careless operator makes the mistakes somebody thought of. `RandomCarelessTests.cs` draws them: a round
(`RandomRound.cs`) is half a minute of work on the line, in real time, with 3 to 9 mistakes and failures out of 28
kinds, two or three of them often within the same second. Which ones, when and for how long come from the round's
number, as do the machine and its receiver, so the same number is always the same round:

- what fails: the receiver, its satellites, RTK with the position off by a metre, positions held up and then all at
  once, the steer module, the machine module, the screen in control, the power (the app starts again on the files as
  they were on the disk), an ISOBUS implement that reports other sections than it is told;
- what the operator does: AutoSteer pressed (once, or six times in a second), the sections, a hand on the wheel,
  another line, nudges, A and B swapped, settings changed while working (half of them nonsense), the field closed and
  opened again, the simulator, contour, the U-turn button. One round in three has a steer switch on the module, which
  engages AutoSteer and is put off and on meanwhile.

Every fourth round is the operator who presses anything: 30 to 120 commands and settings out of every one a screen
can send, with whatever in the boxes, then a power cut.

What must always hold (`RandomWorld.cs`, looked at every 0.1 s):

- the app never throws, hangs or writes an error in its log;
- the module is not asked to steer from 1.9 s after the last position on, nor past the largest steer angle;
- AutoSteer never goes on by itself, and never off without the operator being told why;
- no section on from 4 s after the last position on (but one opened by hand since), for a second with no field open, or
  from 12 s after the last screen went on;
- nothing is painted while the machine module is silent, or while an ISOBUS implement says its sections are closed;
- the field opens again with its lines and its work (all of it after a close, all but the last 35 s after a power cut);
- with everything put right, AutoSteer steers on the line and the sections paint again, with no restart.

A round that breaks a rule is played again with events left out, down to the fewest that still break it.

```bash
Tools/random-user.sh 1000 60          # rounds 1000 to 1059, 12 side by side (Linux, root or sudo)
AGOPENWEB_RANDOM_FIRST=1018 AGOPENWEB_RANDOM_ROUNDS=1 AGOPENWEB_RANDOM_KEEP=2,5 AGOPENWEB_RANDOM_TRACE=1 \
  dotnet test Tests/AgOpenWeb.VehicleToolScenarios.Tests/ -c Release --filter TestCategory=RandomUser
```

The "Random careless user" workflow plays 360 new ones every night and 24 on a pull request that touches it. Its first
two faults: AutoSteer could be switched on with no position from the receiver, and contour with no line near the
tractor went off blaming the GPS.

## Host-loop budget

`HostLoopBudgetTests.cs` holds the host loop and the 10 Hz broadcast to a work budget with a
field open (`TestCategory=HotPath`, run by CI's `hot-path-budgets` job): a 300 x 400 m field
from a KML file with a 24 m headland, 40 more fields with their jobs on the disk, the tractor
standing, then driving a pass with AutoSteer and the sections on. The web server's loop is off;
the test runs each broadcast itself after each fix and counts what it cost (`CostMeter.cs`:
polygon edges, coverage lookups, bytes allocated, and on Linux the files read), and the rig's
dispatcher counts every work item on the host loop the same way. A broadcast that reads a file
with nothing changed on the disk fails (#604), as does a host-loop item that reads one while
driving (#169). With no network interfaces in the rig, the Status frame's list of IP
addresses reads nothing, so any read is the broadcast's own. It prints each phase's counts and
the host loop's work by name. About 16 s.

## Running

```bash
dotnet test Tests/AgOpenWeb.VehicleToolScenarios.Tests/ -c Release --filter "FullyQualifiedName~VehicleToolScenarioTests"
```

About 80 minutes in Release (careful about 9, careless about 15, the settings sweep about 50, measured before the third base run and the wider real-time stretches: expect it longer). CI only builds it; the full run is nightly on develop (`.github/workflows/vehicle-tool-scenarios.yml`, also run by hand from Actions), with the report kept as an artifact and in the run's summary. The report goes to `vehicle-tool-scenarios-report.md` in the test output
folder, or to `AGOPENWEB_SCENARIO_REPORT`. Other switches:

| Variable | Effect |
|---|---|
| `AGOPENWEB_SCENARIO_REPORT=path.md` | where to write the report |
| `AGOPENWEB_SCENARIO_OPERATOR=careful` | only one operator (`careful` or `careless`), only the settings sweep (`sweep`), or only the starts (`start`; they also run with `careful`); a comma-separated list for several (the nightly runs `careful,careless` and `sweep` as two jobs side by side) |
| `AGOPENWEB_SCENARIO_ONLY=V-WB` | only drives whose code or name contains this (`settings`, `profiles` for those checks; `S7` for a start); in the sweep, only settings or probes containing it (`Slope\|Deadzone`: either) |
| `AGOPENWEB_SCENARIO_VERBOSE=1` | the machine and AgOpenWeb side by side every 4 s, and every finding |
| `AGOPENWEB_SCENARIO_EVIDENCE=all` / `0` | evidence also at the end of every drive, sweep group and check / none |

The test fails only when the harness itself breaks. The findings are the product: the
report lists each kind once, most serious first, then a table of every drive, the settings
and what the app kept of them, and every pass.

**Evidence.** Each kind of finding leaves the app's bug report dump, taken where it was first
seen in the run, while that backend still runs and before the harness puts anything back: at
the end of a drive (the field and the job still open), right after a sweep row's run (the
setting still flipped), right after a wrong setting or profile action.
`evidence/<scenario>[-<moment>].zip` beside the report (named in the report under the finding;
the nightly keeps the folder as the `vehicle-tool-scenarios-evidence-<part>` artifacts). It
holds what a tester's dump holds (settings, state, the field, the app's log and GPS log), the
whole scenario's log and GPS log, and under `attachments/`: `commands.txt` (every command the
backend was sent, as the web client sends it, and the harness's steps), for a drive
`truth_track.csv` (fix by fix, the real machine and what AgOpenWeb's cycle said: pivot,
heading, implement, steer angle, distance from the line, pass, sections), for the sweep
`sweep_trace.csv` and `sweep_runs.json` (every probe run of the group, fix by fix, by name).
The fix is made from it and proven by a unit test built from it (failing on develop, passing
on the fix); the harness is not run again to look (`VtEvidence.cs`,
`Tests/ScenarioShared/Evidence.cs`, `Plans/HARNESS_EVIDENCE_PLAN.md`).

`SmokeTests.cs` holds an explicit single drive (the Puma with its sprayer) for working on
the harness; `VT_SLOPE`, `VT_GPS` and `VT_IMU` pick the slope and the receiver.

## Severity

| Severity | Meaning |
|---|---|
| Safety | AutoSteer takes the machine off its pass, swings it across the pass, or holds the wheels at the stop |
| Bug | wrong data or wrong behaviour the operator can hit (a careful setup off its line, a profile that comes back different) |
| Inconsistency | two parts of the app disagree (a value that changes when the profile is loaded again) |
| Robustness | an impossible value accepted and kept, with no word to the operator |
| Improvement | it works, but the operator is not told, or could be helped |

## What the harness does not model

Ground the machine slides on, a steering wheel angle sensor and its calibration (the steer
wizard's job), GPS noise and RTK float, curves and U-turns under AutoSteer. The passes are
straight; the headland turn is driven by hand.
