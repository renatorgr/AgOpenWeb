# Fork PRs and the official sprint each one would go into

*Fork only (renatorgr/AgOpenWeb). Made on 26 Dec 2026 from the 709 merged PRs of this fork (#1 to #770) and official develop at 4715b5e.*

Renato asked for the list of the fork's PRs and the "run" each one would go into. A run is read here as one of the official sprints after Release 1 (`Plans/SPRINTS_AFTER_R1_PLAN.md`, proposed on 29 Nov 2026; official develop has the same file today). What the official app does not have yet goes to:

- **Before Release 1**: the fix of a defect the official app still has. Until Release 1 only defect fixes are merged (`CONTRIBUTING.md`).
- **Sprint 1 to 6**: an enhancement. It waits for its sprint, which reviews its open PRs as one package. A new PR needs an accepted issue first and, from the first sprint on, a signed harness round (`Docs/HARNESS_ROUND.md`).
- **Not a sprint yet**: the implement's own GPS and the front implement's steering. Chris's research plan for them (`Plans/Ideas/IMPLEMENT_STEERING_PLAN.md` on official develop) builds nothing before Release 1 and has no sprint yet.

The rest is already in the official app, replaced by Chris's U-turn planner, kept in the fork only, or never meant to be carried over (syncs, CI, docs, the fork's harness work).

**How it was sorted.** Where an official PR or issue exists, it names the sprint (the plan's lists, or the PR's own words: [official #1007] says "a feature for Sprint 5"). Where there is neither, the sprint is the one the change fits best: Chris decides when that sprint opens. The official project board was not read; the plan file was. A review fix (Sourcery's review, a follow-up) is in the row of the PR it fixes, after a "+". Numbers alone are this fork's PRs; "official" numbers are PRs and issues of AgOpenGPS-Official/AgOpenWeb.

## In short

| Where | Merged fork PRs |
|---|---|
| Before Release 1, open official PR | 6 |
| Before Release 1, not sent yet | 9 |
| Sprint 1: Cab screen | 25 |
| Sprint 2: Turns and coverage | 23 |
| Sprint 3: Obstacles | 58 |
| Sprint 4: Implement and jobs | 20 |
| Sprint 5: Tractor and steering | 82 |
| Sprint 6: Add-ons | 9 |
| Not a sprint yet (implement GPS, front implement steering) | 28 |
| Already in the official app | 155 |
| Replaced by the U-turn planner | 75 |
| Fork only | 67 |
| Not carried over (syncs, CI, docs, harness work) | 152 |
| **All** | **709** |

The fork also has 19 open PRs, all drafts: review copies of official PRs, kept for Sourcery's review (#620 to #641). Fork PRs closed without a merge are not listed.

## Before Release 1

### With an official PR open

Chris accepted the bug; the PR waits for his review.

| Fork PR | What | Official | Note |
|---|---|---|---|
| [#760] | U-turn planner: a question put as a search ends keeps the GPS cycle | [official #1185] | accepted bug [official #1182] |
| [#744] | Read the painted map as one whole while its grid grows | [official #1186] | accepted bug [official #1167] |
| [#750] | Save a field file another program holds for a moment | [official #1187] | accepted bug [official #1168] |
| [#749] | Help: a gap between the buttons | [official #1188] | accepted bug [official #1165] |
| [#759] | Sync implements-extras with official develop 84529fd (#1170-#1180) | [official #1190] | a sync; its map-frame fix (tram lines without the points that add nothing) is accepted bug [official #1181] |
| [#701] | Steering wheel on the AutoSteer Configuration button | [official #1191] | accepted bug [official #1104] |

### Not sent yet

Defects the official app still has. Each waits for the reason in its row.

| Fork PR | What | Why it waits |
|---|---|---|
| [#432] | Snake end with no turn: log, sound and message once | parked: the snake-end log line once (official writes it every cycle); goes in an official PR about U-turn log lines |
| [#441] | Snake end log: keep the last few ends | goes with [#432] |
| [#458] | Rig reach: fix doc example, pin fence-tip stop | parked: PassEnd.cs comment numbers; add to an official PR touching that file |
| [#487] (+ [#526], [#560]) | AutoSteer: a runaway after good steering is not the wiring | parked until hand test 214 |
| [#504] (+ [#569]) | Name a steer module stop that answers the reverse pause | parked until hand test 217 |
| [#644] | Pipeline: a track pushed mid-cycle gets its own nudge | found in the review of the copy of [official #1043]: official develop still gives a track pushed while a GPS cycle runs the last track's pass and nudge in that cycle |

## Sprint 1: Cab screen

Official PRs in the sprint's list: [official #826], [official #824], [official #823].

### In an open official PR

| Fork PR | What | Official | Note |
|---|---|---|---|
| [#222] | Enter in a new field's name box creates the field | [official #826] |  |
| [#218] | Bug report: Take Screenshot without the panel | [official #824] |  |
| [#217] | Bug report: background image left out unless ticked | [official #823] |  |
| [#643] | Bug report and page boxes: Sourcery on official PRs | [official #823] [official #824] [official #826] | review fixes of those PRs; its box part is official ([official #1033]) |

### With an official issue

| Fork PR | What | Official | Note |
|---|---|---|---|
| [#746] | Check for Updates says if there is a newer beta | [official #1169] |  |
| [#751] | A green dot when a newer beta is out | [official #1169] |  |
| [#757] | Closing box: exit, switch the computer off, or cancel | [official #1196] |  |

### No official issue yet

An issue first, then the PR when the sprint opens.

| Fork PR | What | Topic |
|---|---|---|
| [#748] | Android: open AgOpenWeb when the tablet is switched on | Android start with the tablet |
| [#754] | Start with the Tablet: sooner, never on an empty folder | Android start with the tablet |
| [#649] | Ask before keeping a nudge nobody may have made | ask about a nudge nobody may have made |
| [#427] (+ [#429], [#502]) | Bar Buttons page: hide the bar buttons you never use | Bar Buttons page |
| [#282] (+ [#587]) | Bug report: log what the operator was told | bug report log |
| [#645] (+ [#646]) | Logs: the whole day's GPS and log, sent with a report | day logs |
| [#708] | Whole day's logs off by definition | day logs |
| [#225] | Log which network link changed when the modules go quiet | logging |
| [#479] (+ [#601]) | Log and tell every line nudge; longer bug report log | nudge notices |
| [#720] | Quick buttons on the bottom bar: up to 5, picked on Bar Buttons | quick buttons |
| [#608] | Reload a page whose host is another build | reload a page after an update of the host |
| [#699] | Fork Extras: XTE display filter (off by definition) | XTE display filter |
| [#715] | XTE display filter: sliders with − and +, not number boxes | XTE display filter |

## Sprint 2: Turns and coverage

Official PRs in the sprint's list: [official #806].

### In an open official PR

| Fork PR | What | Official | Note |
|---|---|---|---|
| [#195] | U-turn skip: each field keeps its own mode after a restart | [official #806] |  |

### With an official issue

| Fork PR | What | Official | Note |
|---|---|---|---|
| [#201] | Snake U-turns: a pass left short of this end is still to do there | [official #815] | old snake order; the planner may make it moot |
| [#233] | End of the pass: seen on a pass bent round trees too | [official #815] |  |
| [#234] | Snake: a pass is worked by the map, not by a section on it | [official #815] |  |
| [#207] | Cut a closed lap where it does not fit across a neck | [official #864] | boundary curve laps (Chris's issue [official #864]) |
| [#366] | U-turn: plan the turn for a front implement's centre | [official #869] | implement-centred U-turn; rebuild on the planner |
| [#367] | Map: U-turn path drawn where a trailed implement works | [official #869] | implement-centred U-turn; rebuild on the planner |
| [#368] | U-turn: exit swung wide for a trailed implement | [official #869] | implement-centred U-turn; rebuild on the planner |
| [#371] | U-turn: the whole turn sized for a trailed implement | [official #869] | implement-centred U-turn; rebuild on the planner |
| [#761] | Fix the painted area by hand: mark, erase, undo, strips | [official #1192] |  |

### No official issue yet

An issue first, then the PR when the sprint opens.

| Fork PR | What | Topic |
|---|---|---|
| [#355] | Cycle button onto a closed track and back: U-turns back | goes with [#319] |
| [#245] | Field Builder: headland along the passes | headland along the passes |
| [#198] | Join a new line at the pass start through the headland | line entry; rebuild on the planner |
| [#226] | AutoSteer engaged in the headland joins the nearest clean pass | line entry; rebuild on the planner |
| [#668] | Lined up on a headland pass: AutoSteer keeps it | line entry; rebuild on the planner |
| [#684] | Lined up on a pass in the headland: AutoSteer keeps it | line entry; rebuild on the planner |
| [#480] (+ [#596]) | Keep a headland per implement in each field | per implement |
| [#481] | Keep the U-turn skip and chosen line per implement | per implement |
| [#319] | U-turns back on after leaving a closed track | U-turns back after a closed track |
| [#297] (+ [#590]) | Tell when automatic U-turns are switched off | when automatic U-turns are switched off |
| [#299] | Drive the headland to the turn line with U-turns off | when automatic U-turns are switched off |

## Sprint 3: Obstacles

Official PRs in the sprint's list: [official #613], [official #623], [official #624], [official #620].

### In an open official PR

| Fork PR | What | Official | Note |
|---|---|---|---|
| [#56] | Choose per obstacle: U-turn, go round or drive through | [official #613] |  |
| [#58] (+ [#59]) | U-turn at obstacles chosen as U-turn | [official #613] |  |
| [#60] | Round obstacles: place, edit and make round circles in the boundary list | [official #613] | round obstacles |
| [#85] | Obstacle scenarios on real fields: three fixes and the real-field rig | [official #613] | three obstacle fixes + the real-field rig |
| [#143] | U-turn obstacles: hard reach from the sections' width; name the obstacle when no turn fits | [official #613] |  |
| [#221] | Round all: only obstacles up to 10 m across | [official #613] |  |
| [#231] | Boundary list: Size all gives every tree circle one diameter | [official #613] | round obstacles |
| [#288] (+ [#589]) | Obstacles: the rest of Sourcery's review of #613 | [official #613] | review fixes of [official #613] |
| [#607] | Round obstacles: Move and diameter keep their circle | [official #613] | round obstacles |
| [#62] | Go around obstacles: bend the pass round each Go around obstacle | [official #623] |  |
| [#63] | Go around settings: two columns with pictures | [official #623] |  |
| [#66] | Go around: add a trailed implement's cut-in to the safety margin | [official #623] |  |
| [#179] | Go around: pass the curve pass's new end flags through (official #763), so pulverizador builds again | [official #623] | build fix for Go around after a sync |
| [#230] | Front boom: back on the line after a Go-around bend | [official #623] |  |
| [#264] | Keep a front boom on a Go around bend round a tree | [official #623] |  |
| [#265] (+ [#266]) | U-turn from a Go around bend; say why none fits | [official #623] |  |
| [#318] (+ [#593]) | Bend boundary curve laps round Go around obstacles | [official #623] |  |
| [#321] (+ [#585]) | Warn to slow down before a Go around bend | [official #623] |  |
| [#364] | Go around: one bend for the line steered and the U-turn | [official #623] |  |
| [#369] | Go around: let a passed obstacle's side go on other passes | [official #623] |  |
| [#378] | Go around: group obstacles only when their bends meet | [official #623] |  |
| [#533] (+ [#563]) | Go around: next pass keeps only pins on its side | [official #623] |  |
| [#236] | Boundary list: tick obstacles and delete them together | [official #624] |  |
| [#240] | + Polygon: double tap closes, drawing goes on | [official #624] |  |
| [#337] | Obstacle drawn past the fence: keep the field part | [official #624] |  |
| [#70] | U-turn: drive on across a narrow headland gap instead of turning there | [official #620] |  |
| [#111] | U-turn: drive on across a narrow headland gap (bico), on the new obstacle code | [official #620] | headland gap on the obstacle code |

### With an official issue

| Fork PR | What | Official | Note |
|---|---|---|---|
| [#395] (+ [#460]) | Mark an obstacle as low (a ditch) | [official #1009] | low obstacles |
| [#396] (+ [#473]) | Let a mounted implement pass over low obstacles | [official #1009] | low obstacles |
| [#397] | Keep only the tractor clear of a ditch the boom passes | [official #1009] | low obstacles |
| [#402] (+ [#453]) | Low obstacles: state and logic in a service | [official #1009] | low obstacles as a service |

### No official issue yet

An issue first, then the PR when the sprint opens.

| Fork PR | What | Topic |
|---|---|---|
| [#686] | Fence guard: stop a U-turn driven wide over a hard fence | fence guard |
| [#733] | Fence guard: look ahead from the wheels the tractor drives | fence guard |
| [#216] | First lap by a hard fence: guard on bends, module answer, no line outside | fence guard on bends; its module-echo fix is for Renato's firmware only |
| [#681] | Fence guard: stop the look only at a turn the tractor can join | fence guard with the planner |
| [#677] | Planner turns: no Go around bend beside them | Go around with the planner |
| [#678] | Guards read the planner's answer: stop where it has no turn | guards with the planner |
| [#679] | Keep a planner turn's last fix the planner's | guards with the planner |
| [#197] | AutoSteer off entering the headland with no U-turn (hard fence) | hard fence guard family |
| [#252] | AutoSteer off outside a hard fence, line staying out | hard fence guard family |
| [#259] | Fence guard: also up to a U-turn planned ahead | hard fence guard family |
| [#308] | AutoSteer off: implement in a hard obstacle by the pass | hard obstacle guard family |
| [#315] | Off the line: implement in a hard obstacle, at a crawl | hard obstacle guard family |
| [#317] | Near the line: implement in a hard Go around obstacle | hard obstacle guard family |
| [#291] (+ [#582]) | AutoSteer off before the boom enters a hard obstacle | hard obstacle guard; its part 2 was pushed to [official #613] |
| [#202] | AutoSteer in the headland facing out of the field: turn round or say so | needs the fork's hard fence guard |
| [#325] | AutoSteer in the headland: refuse only with the fence near | needs the fork's hard fence guard |
| [#696] | Take AutoSteer off with the tractor in an obstacle | obstacle guard |

## Sprint 4: Implement and jobs

### With an official issue

| Fork PR | What | Official | Note |
|---|---|---|---|
| [#298] | Field card: Rate counts only the sections that are on | [official #542] | work rate |
| [#326] (+ [#583]) | Field stats: left unpainted, time left at job pace | [official #542] | its Left % fix is official ([official #932]) |
| [#327] | Map tool: unpainted ground in a selected area | [official #542] | area tool |
| [#559] (+ [#567]) | Field progress: a service of its own, out of MainViewModel | [official #542] | field progress as a service: the base of a PR for issue [official #542] |
| [#561] | Job pace: the simulator's 10x gets its pace | [official #542] |  |
| [#568] (+ [#571]) | Field card: work time, see-through background, compact | [official #542] | work time; see-through card |
| [#671] | Field card: Session row and a card as wide as its rows | [official #542] | session row |
| [#766] | Field card: Rate is the mean of the last 30 s of work | [official #542] | work rate |
| [#469] (+ [#516]) | Resume Job: show each job's work type | [official #1000] | work type in Resume Job |
| [#687] | Fields and Jobs: set a job's work type after the start | [official #1096] |  |
| [#762] | The job's report: what a day's work was, in the app | [official #1193] | its job.json totals are bug [official #1195] (before Release 1) |
| [#769] | Job report: moving time at 10x, 1 time | [official #1193] | fix to [#762] |
| [#763] | The treatment record: what was sprayed, kept with the job | [official #1194] |  |

### No official issue yet

An issue first, then the PR when the sprint opens.

| Fork PR | What | Topic |
|---|---|---|
| [#765] | The boards' own log lines in the app's log | boards' log lines; send after hand test 286 on real boards |
| [#719] | Highlight tram passes: one pass in N on the map | tram passes (a Tool setting) |
| [#753] | Quick button: tram pass here | tram passes (a Tool setting) |

## Sprint 5: Tractor and steering

Official PRs in the sprint's list: [official #765], [official #805], [official #936], [official #945]. [official #1007] is not on the list (it came after the plan) and names Sprint 5 itself.

### In an open official PR

| Fork PR | What | Official | Note |
|---|---|---|---|
| [#181] | Steer Wizard: a step that tunes the wheels by itself | [official #765] |  |
| [#275] (+ [#584]) | Tune steering: Max Limit at the knee, never above yours | [official #765] |  |
| [#191] | Tune on Line: tune Steer Response or the Stanley gains on the line | [official #805] |  |
| [#284] (+ [#592]) | Tune on the line: fixes from two tractor runs | [official #805] |  |
| [#541] (+ [#565]) | Tune on the Line: try both modes, suggest the better | [official #805] | follow-up |
| [#333] (+ [#498], [#535]) | Vehicle colours by maker, and headers for combines | [official #936] | the combine headers are fork only |
| [#334] (+ [#495]) | Keep the tyres black on a coloured vehicle; add JCB | [official #936] |  |
| [#344] | Colour rows: keep the button level with the list | [official #936] |  |
| [#348] | Draw dual wheels on the tractor, combine and articulated | [official #936] | dual wheels, listed in the comment on [official #936] |
| [#351] | Dual wheels: soil between every pair, spacer under tyres | [official #936] |  |
| [#357] | Map: rolling wheels, the tread moving as the wheels roll | [official #936] | rolling wheels, listed in the comment on [official #936] |
| [#363] | Tail lights on the mudguards, brake lights, 3-point links | [official #936] | lights and links, listed in the comment on [official #936] |
| [#438] (+ [#500], [#536]) | Vehicle > Wheels: tractor tyres drawn at their size | [official #936] | tyre sizes, listed in the comment on [official #936] |
| [#539] | Map: the tractor's GPS antennas from its settings | [official #936] | GPS antennas, listed in the comment on [official #936] |
| [#542] | Vehicle > Cab roof: the tractor's roof drawn to size | [official #936] | cab roof, listed in the comment on [official #936] |
| [#581] | Combines: New Holland yellow, header in the combine's colour | [official #936] |  |
| [#606] (+ [#617]) | Map tyres: same look rolling or still, lugs forward | [official #936] |  |
| [#331] (+ [#496], [#534]) | Draw the implement's picture at its real hitch points | [official #945] |  |
| [#332] (+ [#493]) | List the implement pictures made for the tool type | [official #945] |  |
| [#339] | Draw eleven more implements on the map | [official #945] |  |
| [#340] | Draw five hay rakes on the map | [official #945] |  |
| [#341] | Draw two air seeders and two planters on the map | [official #945] |  |
| [#342] | Let the implement's colour on the map be chosen | [official #945] |  |
| [#345] | Implement colour: one colour for every picture, red by default | [official #945] |  |
| [#350] | Painted area: a texture for each implement's work | [official #945] | work textures, listed in the comment on [official #945] |
| [#435] | Seed drill picture: links at the balls, antennas on the rail | [official #945] |  |
| [#436] (+ [#494], [#532]) | Seed drill picture: wheels further in, rolling when lifted | [official #945] |  |
| [#439] (+ [#491]) | Hold a trailed implement at its largest angle | [official #945] | trailed largest angle, listed in the comment on [official #945] |
| [#579] (+ [#604]) | Implement pictures: drawbar, header, tramlines, rakes | [official #945] |  |
| [#580] | Ploughs and mower conditioner paint where they work | [official #945] | plough and mower work side, listed in the comment on [official #945] |
| [#697] | Import machine pictures drawn by users (phase 1) | [official #945] | imported pictures, listed in the comment on [official #936] |
| [#722] | Seven more implement pictures: harrow, mowers, tedder... | [official #945] |  |
| [#724] | A new tool profile starts with Sections only | [official #945] |  |
| [#755] | A new tool profile gets its implement's name | [official #945] |  |
| [#407] (+ [#464], [#513]) | Steer wizard: each side its own Min To Move and speed | [official #1007] |  |
| [#410] (+ [#448]) | AutoSteer: Minimum To Move Right and Left | [official #1007] |  |
| [#642] | Steering: Sourcery's points on official #1007 #765 #805 | [official #1007] [official #765] [official #805] | review fixes for those PRs |

### With an official issue

| Fork PR | What | Official | Note |
|---|---|---|---|
| [#215] | Simulator 10x runs time faster, not the tractor | [official #726] |  |
| [#656] | Steer wizard Roll: zero by turning round | [official #1059] |  |
| [#674] | Roll zero by turning round in Roll Correction + Vehicle | [official #1059] |  |
| [#727] | Roll zero by turning round with one antenna | [official #1059] |  |
| [#736] | Roll zero by turning round: the spot drawn, held closer | [official #1059] |  |
| [#704] | Installer lock: a PIN hides and refuses chosen parts | [official #1108] |  |
| [#716] | Installer Lock: a part's button reads Not locked, not Free | [official #1108] |  |
| [#705] | Restore points: keep the settings and put them back | [official #1109] |  |
| [#738] | One antenna: forwards or reverse known at the start | [official #1143] | after Release 1 (Chris) |

### No official issue yet

An issue first, then the PR when the sprint opens.

| Fork PR | What | Topic |
|---|---|---|
| [#193] | Hold the line when RTK is lost | after a tractor test |
| [#422] (+ [#492], [#530], [#570]) | Keep every value a calibration measures, per vehicle | calibration history |
| [#737] | Show the distance to the RTK base | distance to the RTK base |
| [#752] | The distance to the RTK base with the radio too | distance to the RTK base |
| [#434] (+ [#490], [#528]) | Simulator: wheels stop at the tractor's Max Steer Angle | simulator |
| [#573] (+ [#575]) | Simulator drives the tractor in the vehicle profile | simulator |
| [#662] | Each implement's own steer angle in work | steer angle per implement |
| [#279] | Max angle test: say what to check when wheels stop short | steer wizard; goes with [official #765] |
| [#287] (+ [#588]) | Steer wizard: the tests' results go to the log | steer wizard; goes with [official #765] |
| [#652] | Steer wizard: left / right check by the module's PWM | steer wizard; goes with [official #765] and [official #1007] |

## Sprint 6: Add-ons

Official PRs in the sprint's list: [official #540], [official #545].

### In an open official PR

| Fork PR | What | Official | Note |
|---|---|---|---|
| [#39] | VT and web cards: finger-sized header buttons | [official #540] |  |
| [#42] | Web cards: a card opened with ＋ comes on top | [official #545] |  |

### With an official issue

| Fork PR | What | Official | Note |
|---|---|---|---|
| [#49] | Web cards: Search the network asks by mDNS first | [official #774] | mDNS search of the network |
| [#183] | Web cards search: find Wi-Fi modules by their mDNS name | [official #774] |  |

### No official issue yet

An issue first, then the PR when the sprint opens.

| Fork PR | What | Official | Topic |
|---|---|---|---|
| [#610] | Card pane: a card keeps inside it when its header wraps |  | card pane |
| [#758] | Keep the ISOBUS conversation for the bug report |  | ISOBUS in the bug report (VT cards are off in official) |
| [#45] | Web cards: Search the network for pages to add as bookmarks | [official #543], closed | its official PR ([official #543]) was closed |
| [#41] | Web cards: page zoom |  | page zoom; goes after [official #540] |
| [#257] | Web card zoom: open dropdown lists at the control |  | web card zoom |

## Not a sprint yet

The implement's own GPS (the drill's board: drawn, recorded, its WORK input, the line moved, sections where it really is, its roll) and the front implement's steering. Chris's plan keeps both until after Release 1, with no sprint; it compares the fork's way with two other forks. No official issue or PR.

| Fork PR | What | Topic |
|---|---|---|
| [#209] (+ [#451]) | Drive an S onto a line beside a hard fence | front implement steering |
| [#210] | Steer inside bends so a front implement runs on the line | front implement steering |
| [#360] | Front implement: follow the bend where it starts and ends | front implement steering |
| [#365] | Map: green path drawn where the front implement goes | front implement steering |
| [#380] | Implement GPS: draw and record the real trailed drill | implement GPS |
| [#398] (+ [#444], [#503]) | Implement GPS: the board's WORK input as the work switch | implement GPS |
| [#401] | Implement GPS: read the WORK input with no position | implement GPS |
| [#467] (+ [#597]) | Implement GPS: keep tractor fixes with late corrections | implement GPS |
| [#477] | Implement GPS: write cross-track and pass to the log | implement GPS |
| [#648] | Show the drill's roll on the roll gauge | implement GPS |
| [#655] | Draw the implement only when its GPS has RTK | implement GPS |
| [#734] | Implement GPS: log whether the line is moved | implement GPS |
| [#400] | Architecture budgets: take the implement GPS work input | implement GPS (architecture budgets) |
| [#404] | Implement GPS: its state and logic in a service | implement GPS as a service |
| [#476] (+ [#521], [#553]) | Bug report: carry the implement GPS and largest angle | implement GPS in the bug report |
| [#484] (+ [#524], [#557]) | Move the tractor's line so the drill stays on its pass | implement GPS line shift |
| [#756] | Move the line: the swing out of a U-turn is no slip | implement GPS line shift |
| [#651] | Zero the drill roll by turning round, no level ground | implement GPS roll zero |
| [#653] | Implement roll zero: a card with the live turn and spot | implement GPS roll zero |
| [#654] | Implement GPS: sections and painting where the drill is | implement GPS sections |

## Already in the official app

The official PR named in the row has the change (merged), or Chris made the same change himself. Where only part of it went in, the note says which part stayed in the fork.

| Fork PR | What | Official | Note |
|---|---|---|---|
| [#10] | U-turn: Ignore worked tracks never turns onto a worked pass | [official #423] |  |
| [#13] | On-screen keyboard: double-tap Shift for caps lock | [official #438] |  |
| [#15] | On-screen keyboard: show the field's text when the keyboard hides it | [official #441] |  |
| [#16] | Log why AutoSteer turns off | [official #442] |  |
| [#17] | Show on screen why the app turned AutoSteer off |  | official tells why AutoSteer went off (ReportFailure "AutoSteer off: ...") |
| [#21] | Show which side of the reference line the pass is on | [official #452] |  |
| [#22] | Pass label as AgOpenGPS: "1R", larger, shown with either bar | [official #460] |  |
| [#23] | Light bar: show the distance to the line with AutoSteer off | [official #461] |  |
| [#30] | On-screen keyboard: commit the value when leaving the field; Save Profile saves the box being edited | [official #507] |  |
| [#31] | On-screen keyboard: #+= key for symbols, so web addresses can be typed | [official #510] |  |
| [#54] | Fix KML import list and rings on one line | [official #603] |  |
| [#55] | List the Import folder only when a picker opens |  | official made the same change (import.scan when a picker opens) |
| [#57] | Observers may send import.scan on the client too; a failed scan can scan again |  | official made the same change (import.scan when a picker opens) |
| [#69] | Web client: a page loaded with a field and a line open no longer loses the frame loop (review copy) | [official #615] |  |
| [#91] | Steer wizard: close it when the browser loses control | [official #640] |  |
| [#92] | Steer wizard: the motor tests never drive the wheels the wrong way | [official #641] |  |
| [#93] | Steer wizard: refuse a CPD or Ackermann circle that wasn't driven right | [official #642] |  |
| [#94] | Steer wizard: closing it leaves the current step | [official #643] |  |
| [#97] | Vehicle & Tool scenarios: a careful and a careless operator set up five machines | [official #651] | harness |
| [#98] | Refuse Vehicle & Tool values no machine has, with the reason | [official #648] |  |
| [#99] | Turn AutoSteer off when a setting it steers by changes under it | [official #649] |  |
| [#100] | Vehicle & Tool picker: New puts the new profile in use, names are file names, refusals say why | [official #650] |  |
| [#106] | Steer wizard: Zero WAS and Zero Roll check the reading before taking it | [official #660] |  |
| [#107] | AutoSteer won't steer with a dual heading that doesn't match the travel | [official #655] |  |
| [#109] | Vehicle & Tool scenarios: the module steers only while PGN 254 asks it to | [official #657] | harness |
| [#110] | Invert WAS keeps the centre | [official #661] |  |
| [#112] | Send the steer settings again when the module is heard after a gap | [official #662] |  |
| [#113] | Refuse an AutoSteer value no machine has, with the reason | [official #663] |  |
| [#115] | Steer wizard: the Finish page names the tests not run | [official #665] |  |
| [#116] | Steer wizard: the motor test stops when the wheels are held | [official #666] |  |
| [#117] | Free drive takes commands up to 60°, so the max steer angle test reaches the lock | [official #667] |  |
| [#118] | Steer wizard: remove the motor step's dead max angle part and two test files out of the build | [official #668] |  |
| [#121] | Add a machine module scenario harness | [official #689] | harness |
| [#122] | Name relay functions 19 and 20 as the machine firmware drives them | [official #671] |  |
| [#123] | Send the machine module its settings when it appears | [official #670] |  |
| [#124] | Add a field job scenario harness | [official #690] | harness |
| [#125] | Read a $PAOGI with an empty heading as no dual heading | [official #672] |  |
| [#126] | Reconnect NTRIP soon after a network change | [official #673] |  |
| [#127] | Show no correction age when the receiver reports none | [official #674] |  |
| [#128] | Add a GPS and NTRIP scenario harness | [official #682] | harness |
| [#129] | U-turn: only onto a pass with room inside the field at this end | [official #712] | the landing check is official ([official #712]); its drive-on part (GapAhead) is old U-turn code |
| [#131] | U-turn: build the turn from the headland crossing ahead of the tractor | [official #711] |  |
| [#132] | Map: draw a trailed or TBT tool where it works | [official #691] |  |
| [#137] | Add an ISOBUS scenario harness | [official #696] | harness |
| [#140] | Update scenarios: does a season's work survive an update, a restart, a power cut? | [official #719] | harness |
| [#141] | Keep the boundary list's place while Hard / Soft is toggled | [official #718] |  |
| [#144] | Import AgOpenGPS 6.8.2+ tractors, implements and AgIO's NTRIP caster | [official #791] |  |
| [#145] | Add path job scenarios: curves, boundary laps, a water pivot, contour, a recorded path | [official #725] | harness |
| [#146] | Stop everything when the operator's screen goes (Free Drive, hand-switched sections, quiet link) + web client harness | [official #884] [official #722] | the sections part is [official #884]; its web client harness [official #722] |
| [#148] | Quiet link: say Disconnected but keep the socket; reconnect only after 10 s |  | official has its own quiet-link watchdog (transport.js) |
| [#150] | Working day scenario harness: an eight-hour day in one process | [official #729] | harness |
| [#151] | Vehicle & Tool harness: settings-effect sweep and host-loop budget | [official #734] | harness |
| [#152] | AgOpenGPS import: read DefaultEnvironment.xml on a fresh 6.8.2+ install | [official #791] |  |
| [#153] | Field job harness: rig jobs, turn interventions and an imperial pass (plan 3.1, 3.2, 3.6) | [official #740] | harness |
| [#157] | Web client harness: the operator flows (harness plan item 3.5) | [official #746] | harness |
| [#158] | Show the commit hash, not an old tag, beside the version in About |  | official shows the commit hash (git describe) |
| [#159] | U-turn: signed turn offset, alternative skip direction, end-of-field text (#740 findings 3-5) |  | parts 1 and 2 are Chris's [official #756]; part 3 (end-of-field text) is old U-turn code |
| [#164] | Steer wizard harness: the module keeps the engage edge, the AutoSteer check must reach its situation, a diffable report | [official #750] | harness |
| [#165] | Field harness: tram display on sends 1 and is checked, one finding per message, a diffable report | [official #751] | harness |
| [#166] | Nightly reports: the codes the first reports listed are known, the update report names no temp folder | [official #752] | harness |
| [#167] | Dump replay harness: the reporter's U-turn compensation goes in as the panel's percent | [official #753] | harness |
| [#168] | Field job harness: one job per operator, the report survives the time limit | [official #754] | harness |
| [#170] | Closing a field switches the sections off, as AgOpenGPS JobClose does |  | official switches the sections off at close (SwitchAllSectionsOff) |
| [#171] | Closing a field ends the recorded path, and the section buttons need an open field | [official #956] |  |
| [#174] | Field job harness: the operator takes over at a missed-turn warning; where the ground left lies | [official #760] | harness |
| [#175] | Steer wizard harness: the emulated module reads the engage edge as the AIO v4 firmware does | [official #750] | harness |
| [#178] | Field job harness: the take-over follows #761's warning wording; the end of the field first | [official #760] | harness |
| [#182] | Follow Chris's review commits on official #750 and #752 | [official #750] [official #752] | harness |
| [#184] | Modules dot: count the machine module's own PGN 237, 160 and 161 | [official #773] |  |
| [#185] | Simulator never steers the real module; Bench button | [official #775] | the hold and the bench choice are [official #775]; the Bench button on the sim bar is issue [official #799], Sprint 5 |
| [#189] | U-turn: highlighted line moves to the landing pass at the start | [official #798] |  |
| [#190] | Manual U-turn beside a hard boundary: turn away allowed, refusals shown | [official #804] | part 1 official; part 2 (manual turn beside a hard boundary) is old U-turn code |
| [#196] | Snake U-turns: nearest open pass, hard fence guard | [official #807] |  |
| [#206] | Web map: a long curve no longer freezes the screen | [official #818] | its extra guidelines that never enter the field are fork only |
| [#211] | Headland distance box: no frozen value with the headland off | [official #819] |  |
| [#212] | Stop a closed pass doubling back at its seam | [official #821] |  |
| [#213] | Test the arc round a closed pass's seam like any other | [official #821] |  |
| [#219] | U-turn tried again off a hard fence stays at the end of the pass | [official #828] |  |
| [#220] | Log and show every lateral move | [official #827] | log part official; the on-screen notice is fork only |
| [#237] | Boundary menu: + Polygon draws an obstacle (from #624) | [official #1083] | Chris made his own "Draw obstacle" ([official #1083]); [official #624] can be closed or keep its extras |
| [#241] | Fix false U-turn blocked when entering the field | [official #844] |  |
| [#242] | Make a typed job name a safe folder name | [official #886] |  |
| [#244] | Drop a field's old headland polygon on Delete All | [official #845] |  |
| [#246] | Short AB lines get passes; AutoSteer off with no line | [official #847] | short AB line official; its AutoSteer-off part not sent |
| [#260] | U-turn: normal and alternative modes retry every 1.5 s | [official #885] |  |
| [#277] | Sections off in a notch of the fence | [official #876] |  |
| [#278] | Section test: 10 m clearance grid, faster than before | [official #876] |  |
| [#280] | PolygonClearGrid: built from the slab index alone | [official #876] |  |
| [#281] | Steer wizard: say when the program has closed it | [official #883] |  |
| [#285] | Max angle test: short both ways, or out of time | [official #882] |  |
| [#286] | Motor test: read the minimum whatever is set | [official #881] |  |
| [#292] | Steer wizard: Sourcery points from official #881-#883 | [official #881] to [official #883] | same changes as the official PRs |
| [#293] | Sourcery's points from official #884-#890 | [official #884] to [official #890] | same changes as the official PRs |
| [#294] | Chris's review of official #883, #887, #888, #890 | [official #883] [official #888] [official #890] | same changes as the official PRs |
| [#300] | Coverage: a boundary edit keeps the job's worked area | [official #902] |  |
| [#301] | Boundary menu: ask before replacing the outer boundary | [official #903] |  |
| [#302] | Boundary menu: words under the icons, a title per recording | [official #904] |  |
| [#303] | One font in every panel (no Times New Roman / Arial) | [official #905] |  |
| [#304] | Boundary menu: correct the note on AgOpenGPS | [official #908] |  |
| [#309] | Fix XSS findings in Network IO and wizard pages | [official #910] |  |
| [#310] | Hide rows marked hidden; page note on one line | [official #911] [official #912] |  |
| [#311] | Review repeats: numbers, U-turn limits, snake, log | [official #912] [official #915] [official #916] [official #917] |  |
| [#312] | Wide U-turn: next pass's real end, omega fallback | [official #924] | its omega fallback part is old U-turn code |
| [#313] | A long command from a screen arrives whole | [official #920] |  |
| [#336] | AutoSteer panel scrolls at a bigger UI size | [official #942] |  |
| [#347] | Skip the chosen rows in the ignore-worked-tracks mode | [official #946] |  |
| [#349] | Wide U-turn: walk the turn line the shorter way | [official #947] |  |
| [#354] | Painted area's edge 0.6 m on the ground in 3D | [official #949] |  |
| [#356] | Recorded path playback: draw the way to the path | [official #951] |  |
| [#362] | Steer wizard: step changes safe from the module thread | [official #957] |  |
| [#376] | Pass ends where the rig does not fit by a hard fence | [official #996] |  |
| [#377] | AutoSteer panel: same width on every tab | [official #993] |  |
| [#389] | U-turn seated back along the pass beside a side fence | [official #994] |  |
| [#394] | Hard fence: take the rig's reach on each side of the pass | [official #999] |  |
| [#399] | Wide U-turn: round the turn line's corners | [official #1002] |  |
| [#411] (+ [#462], [#508], [#537]) | Warn to slow down before a U-turn |  | official has its own turn-speed notice (Chris's [official #1069]) |
| [#417] | Wide U-turn: round each piece cut by a neck | [official #1008] |  |
| [#437] (+ [#440]) | Painted area: sharp edge instead of a blurred band | [official #1087] |  |
| [#471] | Map frame rate: edges in pieces, shorter rest | [official #1150] | FRAME_REST stays fork only |
| [#478] (+ [#595]) | Keep a track's nudge when the implement width changes | [official #1022] |  |
| [#499] (+ [#564]) | Painted area edge as one mesh: no mask per line | [official #1150] |  |
| [#548] | Never translate a field name, wherever it is shown | [official #1032] |  |
| [#562] | Sourcery fixes: articulated antennas, refused box value | [official #1033] | its antenna part goes with [official #936] |
| [#576] (+ [#586]) | Lines open with their own nudge, not a made-up one | [official #1043] |  |
| [#598] (+ [#618]) | Vehicle & Tool picker: lists follow the profile in use | [official #1053] |  |
| [#605] | Web card search and zoom: Sourcery on #41-#183 | [official #1051] | the sound unlock is official; its web card part goes with [#41] |
| [#619] | Tracks: the nudge kept is worked out by pure helpers | [official #1022] |  |
| [#657] | Smart WAS: only straight stretches, fresh samples after Apply | [official #1060] |  |
| [#660] | Smart WAS: take fixes on old corrections, say why left out | [official #1060] |  |
| [#675] | Planner makes the U-turns by default (official #1078) | [official #1078] | the fork's side of the planner by default |
| [#688] | Tool offset: always a number, held to its range when read | [official #1099] | covered by Chris's settings check ([official #1099]; [official #1095] closed) |
| [#689] | PGN 229: implement tip speeds in Lspeed/Rspeed | [official #1097] |  |
| [#702] | Android full screen button, background behind the XTE number | [official #1107] [official #1110] |  |
| [#707] | New steering defaults to Cytron and single A/D, as AgOpenGPS | [official #1106] |  |
| [#710] | Android app: full screen icon drawn, bars' room counted once | [official #1110] |  |
| [#711] | About: the version shown on Android and iOS | [official #1111] |  |
| [#713] | The fork's app icon: the logo with its pin red | [official #1112] | the red pin stays fork only |
| [#717] | Panels: a gap between the Back arrow and the title | [official #1117] | Chris's fix of issue [official #1115] |
| [#721] | The app's whole logo above the text while it starts | [official #1119] |  |
| [#725] | Steer wizard: antenna offset box, Start buttons aligned | [official #1126] |  |
| [#726] | Icons sharp on big screens, lit at night | [official #1123] [official #1124] [official #1125] |  |
| [#728] | Start-up: a failed start shows its reason, no logo | [official #1119] |  |
| [#729] | Map bars' icons sharp on big screens, same drawing | [official #1138] |  |
| [#731] | Bars' dark icons brighter on the night theme | [official #1125] |  |
| [#740] | Two antennas: keep the heading when theirs is lost | [official #1152] | its part b goes with issue [official #1143] |
| [#741] | AutoSteer off when the U-turn switch drops a turn | [official #1149] | Chris's own rule ([official #1149]) |
| [#742] | U-turns switched off in a turn: finish the turn first | [official #1149] | Chris's own rule ([official #1149]) |

## Replaced by the U-turn planner

Changes to the U-turn method before Chris's search planner, which makes the turns since official #1078 (13 Dec 2026); the old method is to be deleted. By Renato's rule of 5 Dec 2026 the fork adds no U-turn shapes of its own: a case the planner should handle goes to Chris as a test (issue [official #1031]).

| Fork PR | What | Official | Note |
|---|---|---|---|
| [#200] | U-turn: drop a planned turn when the tractor turns round; remember a failed end |  |  |
| [#223] | Snake order: nearest pass still to do before a far one |  |  |
| [#228] | Snake: look at every pass nearer than a far order pass |  |  |
| [#232] | Snake: a pass left at its end only if the turn gets there |  |  |
| [#235] | Snake, manual U-turn, line entry: same to-do pass test |  |  |
| [#243] | Say how many passes are left when the snake can't turn |  |  |
| [#247] | Snake: no second turn onto a piece already worked |  |  |
| [#250] | Snake: U-turn obstacle cuts the pass in end tests |  |  |
| [#254] (+ [#268]) | Snake: no U-turn at the edge across other passes' crop |  |  |
| [#290] | Wide U-turn: no crash when the arc's first point touches |  | crash in fork-only turn code |
| [#324] (+ [#594]) | Snake U-turn search no longer stalls the GPS cycle |  |  |
| [#335] | U-turn: try a failed end again only after moving on |  |  |
| [#353] | U-turn: seat a turn up to 60 m back before a tree |  |  |
| [#375] | Open turn: find a swing just above the least one |  |  |
| [#379] | U-turn toast: pass left ends at the obstacle |  |  |
| [#382] | Snake: stop the loop between two passes |  |  |
| [#383] | No drive-on past a fence tip the rig does not fit by |  |  |
| [#385] | No snake turn onto a piece of a pass with no crop |  |  |
| [#386] | Snake: no turn onto a worked piece of a pass |  |  |
| [#392] | U-turn retry: obstacle beside the tractor keeps its line |  |  |
| [#393] (+ [#449]) | Seat a U-turn along the pass when it slides far back |  |  |
| [#412] (+ [#456], [#486], [#525], [#555]) | Drive through the headland at a dead end |  | the planner's search does the same |
| [#413] (+ [#468], [#515]) | U-turn: teardrop where an obstacle stops the pass |  |  |
| [#414] | Search the headland way off the cycle, once per end |  |  |
| [#415] (+ [#470], [#517], [#549]) | U-turn build over GPS cycles, warm-up at start |  |  |
| [#419] (+ [#459], [#506]) | U-turn: teardrop leaves and joins passes near their ends |  |  |
| [#431] (+ [#466], [#514], [#545]) | U-turns near the crop, sections off in the headland |  | near the crop |
| [#445] | U-turn: no landing on a pass that ends again at once | [official #1017], closed | the planner's pass table covers it |
| [#450] (+ [#507], [#540]) | Wide U-turn: Sourcery points on #417 | [official #1019], closed |  |
| [#454] | Wide U-turn: no walk round a corner an arc reaches into | [official #1020], closed |  |
| [#455] | Wide U-turn: measure the walk where it joins the arcs | [official #1020], closed |  |
| [#461] (+ [#509], [#538]) | Dead-end way over passes already worked (phase 2) |  |  |
| [#463] (+ [#511], [#543]) | Dead-end way back along one pass already worked |  |  |
| [#472] (+ [#518], [#550]) | U-turn landing before a Go around bend is not seated back |  | Go around bend landing |
| [#474] (+ [#519], [#551]) | Snake order goes on the way the U-turn arrow sent it |  |  |
| [#475] (+ [#520], [#552]) | Go round a fence corner the implement does not fit past |  | fence corner: offered to Chris as a planner idea |
| [#483] (+ [#522]) | Snake: weigh a nearer pass when the turn is seated back |  |  |
| [#497] | U-turn: first turn to the side still to do; arrow kept |  | a case for issue [official #1031] if the planner does the same |
| [#505] | U-turn: only the pivot's plan makes the fallback |  |  |
| [#531] (+ [#558]) | U-turn: not done until driven the way it faces |  |  |
| [#547] (+ [#566]) | Snake: no pass beside where a turn landed before |  |  |
| [#572] (+ [#574]) | Refuse a U-turn tighter than AutoSteer steers | [official #1031] | a radius tighter than the steering: a case for issue [official #1031] |

## Fork only

Kept in the fork on purpose: Chris chose another way, the change is about this fork itself (its name, its bug reports, its Android app, its beta), or Renato chose not to send it.

| Fork PR | What | Official | Why |
|---|---|---|---|
| [#205] | Speeds read km/h again (fork) |  | Chris chose "kph" ([official #275]) |
| [#296] | Drop module datagrams copied on a second network link | [official #900], closed | Chris chose [official #944] (a warning only); the fork keeps the stop |
| [#130] | U-turn: keep the simple fallback's arc inside the boundary |  | Chris chose to refuse a fallback that leaves the field ([official #698], status line [official #716]) |
| [#370] | Implement's place between fixes: the receiver's time | [official #971], closed | Chris closed [official #971] and changed the harness instead ([official #975]) |
| [#229] | Snake: skip passes with no crop at this end when the headland is on | [official #887], declined | Chris declined it ([official #887]) |
| [#224] | Settings sliders move only by their thumb; log steering setting changes | [official #889], declined | Chris declined it ([official #889]) |
| [#135] | U-turn: seat the fallback arc back to the crossing and into the field |  | Chris refused it: official refuses a fallback that leaves the field ([official #698], status line [official #716]) |
| [#694] | Android: own app ID beside official, fork signing key |  | fork Android app |
| [#745] | Beta page: list the changes since the previous beta |  | fork beta page |
| [#359] | Bug report: ask who it goes to, Renato first |  | fork bug reports |
| [#510] | Bug reports for Renato go straight to GitHub |  | fork bug reports |
| [#609] | Report service: one report per zip, safe unzip |  | fork bug reports |
| [#693] | Bug report: Send Report always goes to Renato |  | fork bug reports |
| [#343] | Count only PGN 237 in machine module data line |  | fork data line |
| [#409] (+ [#430]) | Fork Extras page: switch the fork's extras off |  | Fork Extras page |
| [#418] | Fork Extras: switch a front implement's bends and the S |  | Fork Extras page |
| [#420] (+ [#489]) | Fork Extras: switch the 10x time-lapse and skip per field |  | Fork Extras page |
| [#421] | Fork extras: a switch for the diagnostics line |  | Fork Extras page |
| [#423] | Fork Extras: switch Go around obstacles and U-turn extras |  | Fork Extras page |
| [#424] (+ [#443]) | Fork Extras: switch field tools, steer tests, drawings, report |  | Fork Extras page |
| [#425] | Fork Extras: SIM button only while the simulator is on |  | Fork Extras page |
| [#426] | Fork Extras: tilt and view buttons folded away |  | Fork Extras page |
| [#577] (+ [#603]) | Fork Extras: Map drawings switches the green path |  | Fork Extras page |
| [#616] | Fork Extras: switch for the official U-turn planner |  | Fork Extras page |
| [#647] | Fork Extras: the page in 8 groups that fold |  | Fork Extras page |
| [#659] | Say it is the fork in About and every window title |  | fork name |
| [#403] (+ [#501]) | Guided hand tests: one window, steps and results |  | guided hand tests |
| [#405] | Hand tests: the app prepares a test (pack version 2) |  | guided hand tests |
| [#406] | Hand tests: simulator at the start, what the app told |  | guided hand tests |
| [#433] (+ [#488], [#529], [#556]) | Hand tests: a new job and the U-turn skip in the copy |  | guided hand tests |
| [#602] | Hand tests: Bug Report from the menu is the test's |  | guided hand tests |
| [#709] | Hand tests: fold groups, see-through window, Drive folder |  | guided hand tests |
| [#192] (+ [#599]) | Offset Fix: move the field instead, for a field drawn on a photo |  | judged a rare case on 13 Nov, not sent |
| [#208] | Open the field data card beside the right nav |  | layout taste |
| [#544] | Vehicle rename: name rules, disk errors said |  | more rename checks; only if Chris asks for them on [official #1023] |
| [#767] | Replay a recorded day in the app |  | needs two fork-only records (day logs, implement GPS) |
| [#673] | U-turn tab: fold the orange notes behind a "?" |  | notes official does not have |
| [#329] | Field card: roll gauge and zoom pad go under it |  | official card is not affected |
| [#672] | Rates: write an hour as "h" (ha/h), not "hr" |  | official writes "ha/hr" on purpose |
| [#703] | Fork Extras: colours on the Steer Response slider |  | Renato chose not to send it (20 Dec) |
| [#706] | Steer Response colours: red up to 2, green to 3.5 |  | Renato chose not to send it (20 Dec) |
| [#712] | Fork Extras: Steer Response colours' words name 2 and 3.5 |  | Renato chose not to send it (20 Dec) |
| [#600] | Extra guidelines across a narrow part of the field |  | review of the fork-only part of [#206] |
| [#262] | Security scan: no innerHTML in 4 spots, pin release action |  | security scan of fork code; the official part went in [official #910] |
| [#1] | Sprayer readout: pressure, flow, L/ha and alarms from the machine module |  | sprayer readout inside the app |
| [#3] | Sprayer readout: target rate (L/ha) with the pressure to set |  | sprayer readout inside the app |
| [#4] | Sprayer readout: section squares in the section bar colours |  | sprayer readout inside the app |
| [#5] | Sprayer readout: warn when the module does not follow a section |  | sprayer readout inside the app |
| [#6] | Sprayer readout: small section squares beside the values |  | sprayer readout inside the app |
| [#38] | Sprayer strip: white text on the red alarm strip in the day theme |  | sprayer readout inside the app |
| [#46] | Sprayer readout: use the module's own rate, target and alarms (PGN 161) |  | sprayer readout inside the app |
| [#47] | Sprayer: settings only on the module |  | sprayer readout inside the app |
| [#764] | The sprayer's tank: what is left and where it runs out |  | sprayer UI inside the app |
| [#768] | All of the sprayer in one box over the section buttons |  | sprayer UI inside the app |
| [#316] | Copies on a second link: allow them 5 s, not 2 | [official #900], closed | two network links: Chris chose [official #944] |
| [#328] (+ [#591]) | Modules on two network links: stop, as official #900 | [official #900], closed | two network links: Chris chose [official #944] |
| [#770] | Write data rates in Hz |  | wording (Hz) |

## Not carried over

- **Syncs with official develop** (100): [#2], [#7], [#9], [#11], [#12], [#18], [#19], [#20], [#24], [#25], [#26], [#27], [#28], [#29], [#32], [#33], [#34], [#35], [#36], [#37], [#40], [#43], [#44], [#48], [#50], [#52], [#53], [#61], [#64], [#65], [#71], [#76], [#86], [#87], [#88], [#89], [#104], [#119], [#134], [#139], [#149], [#155], [#156], [#172], [#173], [#176], [#186], [#187], [#188], [#194], [#203], [#214], [#227], [#239], [#248], [#249], [#251], [#253], [#255], [#256], [#258], [#261], [#263], [#276], [#289], [#295], [#305], [#314], [#320], [#330], [#338], [#361], [#372], [#381], [#390], [#416], [#442], [#457], [#482], [#527], [#578], [#611], [#650], [#665], [#667], [#669], [#670], [#676], [#680], [#683], [#685], [#692], [#695], [#698], [#700], [#714], [#723], [#732], [#739], [#743].
- **Harness work for the fork only (the harnesses themselves are official, above)** (18): [#103], [#147], [#169], [#238], [#283], [#322], [#373], [#374], [#384], [#387], [#388], [#391], [#428], [#446], [#447], [#485] (+ [#523]), [#747].
- **CI and workflows** (7): [#102], [#136], [#142], [#199], [#204], [#306], [#307].
- **Docs and notes** (7): [#8], [#180], [#323], [#346], [#358], [#546], [#666].
- **Other** (20):
  - [#14] Schedules: upstream sync at 18:00 UTC, nightly at 22:00 UTC: fork schedules.
  - [#51] Machine tab: drop the sprayer note: took a fork note out (Machine tab = official again).
  - [#105] Make develop a copy of the official develop again: fork develop reset.
  - [#108] AutoSteer doesn't engage far from its line: Chris closed its official PR; reverted in the fork by [#120].
  - [#114] Steer wizard: Cancel puts the settings back as they were: Chris closed its official PR; reverted in the fork by [#120].
  - [#120] Revert the two fork fixes the official repo closed (#108, #114): revert of [#108] and [#114].
  - [#267] Sourcery review of older fork PRs: safety fixes: review fixes of several fork PRs; its [#260] part is [official #885].
  - [#269] Review fixes: line tune, line entry, go around, obstacles: review fixes of several fork PRs (line tune, line entry, Go around, obstacles).
  - [#270] Review fixes: neck, RTK hold, obstacle turns, snake ends: review fixes of several fork PRs.
  - [#271] Review fixes: gap setting, snake arrow, landing, end of pass: review fixes of several fork PRs; its arrow part is [official #888].
  - [#272] Review fixes: distance, manual turn corners, bench: review fixes of several fork PRs.
  - [#273] Review fixes: fallback turn, no-turn reason, failsafe: review fixes of several fork PRs; its sections part is [official #884].
  - [#274] Review fixes: sprayer strip, No data sound, cut-in: review fixes of fork PRs (sprayer strip, cut-in).
  - [#352] Frame rate test page (?fpstest) for real screens: test page (tool).
  - [#408] Name the default branch implements-extras: branch rename.
  - [#452] INSPVAX allocation test: measure the steady state: test.
  - [#465] Settings readers: the headland way reads the tool width: tooling.
  - [#554] Planner: issue 1031 field cases as tests (not for merge): field cases for [official #1031] as planner tests, on the fork's develop branch only.
  - [#664] Sync develop with official, fix planner case tests: on the fork's develop branch only.
  - [#718] Panels: the Back arrow gap as official #1117: lines made equal to [official #1117].

<!-- Links -->
[#1]: https://github.com/renatorgr/AgOpenWeb/pull/1
[#2]: https://github.com/renatorgr/AgOpenWeb/pull/2
[#3]: https://github.com/renatorgr/AgOpenWeb/pull/3
[#4]: https://github.com/renatorgr/AgOpenWeb/pull/4
[#5]: https://github.com/renatorgr/AgOpenWeb/pull/5
[#6]: https://github.com/renatorgr/AgOpenWeb/pull/6
[#7]: https://github.com/renatorgr/AgOpenWeb/pull/7
[#8]: https://github.com/renatorgr/AgOpenWeb/pull/8
[#9]: https://github.com/renatorgr/AgOpenWeb/pull/9
[#10]: https://github.com/renatorgr/AgOpenWeb/pull/10
[#11]: https://github.com/renatorgr/AgOpenWeb/pull/11
[#12]: https://github.com/renatorgr/AgOpenWeb/pull/12
[#13]: https://github.com/renatorgr/AgOpenWeb/pull/13
[#14]: https://github.com/renatorgr/AgOpenWeb/pull/14
[#15]: https://github.com/renatorgr/AgOpenWeb/pull/15
[#16]: https://github.com/renatorgr/AgOpenWeb/pull/16
[#17]: https://github.com/renatorgr/AgOpenWeb/pull/17
[#18]: https://github.com/renatorgr/AgOpenWeb/pull/18
[#19]: https://github.com/renatorgr/AgOpenWeb/pull/19
[#20]: https://github.com/renatorgr/AgOpenWeb/pull/20
[#21]: https://github.com/renatorgr/AgOpenWeb/pull/21
[#22]: https://github.com/renatorgr/AgOpenWeb/pull/22
[#23]: https://github.com/renatorgr/AgOpenWeb/pull/23
[#24]: https://github.com/renatorgr/AgOpenWeb/pull/24
[#25]: https://github.com/renatorgr/AgOpenWeb/pull/25
[#26]: https://github.com/renatorgr/AgOpenWeb/pull/26
[#27]: https://github.com/renatorgr/AgOpenWeb/pull/27
[#28]: https://github.com/renatorgr/AgOpenWeb/pull/28
[#29]: https://github.com/renatorgr/AgOpenWeb/pull/29
[#30]: https://github.com/renatorgr/AgOpenWeb/pull/30
[#31]: https://github.com/renatorgr/AgOpenWeb/pull/31
[#32]: https://github.com/renatorgr/AgOpenWeb/pull/32
[#33]: https://github.com/renatorgr/AgOpenWeb/pull/33
[#34]: https://github.com/renatorgr/AgOpenWeb/pull/34
[#35]: https://github.com/renatorgr/AgOpenWeb/pull/35
[#36]: https://github.com/renatorgr/AgOpenWeb/pull/36
[#37]: https://github.com/renatorgr/AgOpenWeb/pull/37
[#38]: https://github.com/renatorgr/AgOpenWeb/pull/38
[#39]: https://github.com/renatorgr/AgOpenWeb/pull/39
[#40]: https://github.com/renatorgr/AgOpenWeb/pull/40
[#41]: https://github.com/renatorgr/AgOpenWeb/pull/41
[#42]: https://github.com/renatorgr/AgOpenWeb/pull/42
[#43]: https://github.com/renatorgr/AgOpenWeb/pull/43
[#44]: https://github.com/renatorgr/AgOpenWeb/pull/44
[#45]: https://github.com/renatorgr/AgOpenWeb/pull/45
[#46]: https://github.com/renatorgr/AgOpenWeb/pull/46
[#47]: https://github.com/renatorgr/AgOpenWeb/pull/47
[#48]: https://github.com/renatorgr/AgOpenWeb/pull/48
[#49]: https://github.com/renatorgr/AgOpenWeb/pull/49
[#50]: https://github.com/renatorgr/AgOpenWeb/pull/50
[#51]: https://github.com/renatorgr/AgOpenWeb/pull/51
[#52]: https://github.com/renatorgr/AgOpenWeb/pull/52
[#53]: https://github.com/renatorgr/AgOpenWeb/pull/53
[#54]: https://github.com/renatorgr/AgOpenWeb/pull/54
[#55]: https://github.com/renatorgr/AgOpenWeb/pull/55
[#56]: https://github.com/renatorgr/AgOpenWeb/pull/56
[#57]: https://github.com/renatorgr/AgOpenWeb/pull/57
[#58]: https://github.com/renatorgr/AgOpenWeb/pull/58
[#59]: https://github.com/renatorgr/AgOpenWeb/pull/59
[#60]: https://github.com/renatorgr/AgOpenWeb/pull/60
[#61]: https://github.com/renatorgr/AgOpenWeb/pull/61
[#62]: https://github.com/renatorgr/AgOpenWeb/pull/62
[#63]: https://github.com/renatorgr/AgOpenWeb/pull/63
[#64]: https://github.com/renatorgr/AgOpenWeb/pull/64
[#65]: https://github.com/renatorgr/AgOpenWeb/pull/65
[#66]: https://github.com/renatorgr/AgOpenWeb/pull/66
[#69]: https://github.com/renatorgr/AgOpenWeb/pull/69
[#70]: https://github.com/renatorgr/AgOpenWeb/pull/70
[#71]: https://github.com/renatorgr/AgOpenWeb/pull/71
[#76]: https://github.com/renatorgr/AgOpenWeb/pull/76
[#85]: https://github.com/renatorgr/AgOpenWeb/pull/85
[#86]: https://github.com/renatorgr/AgOpenWeb/pull/86
[#87]: https://github.com/renatorgr/AgOpenWeb/pull/87
[#88]: https://github.com/renatorgr/AgOpenWeb/pull/88
[#89]: https://github.com/renatorgr/AgOpenWeb/pull/89
[#91]: https://github.com/renatorgr/AgOpenWeb/pull/91
[#92]: https://github.com/renatorgr/AgOpenWeb/pull/92
[#93]: https://github.com/renatorgr/AgOpenWeb/pull/93
[#94]: https://github.com/renatorgr/AgOpenWeb/pull/94
[#97]: https://github.com/renatorgr/AgOpenWeb/pull/97
[#98]: https://github.com/renatorgr/AgOpenWeb/pull/98
[#99]: https://github.com/renatorgr/AgOpenWeb/pull/99
[#100]: https://github.com/renatorgr/AgOpenWeb/pull/100
[#102]: https://github.com/renatorgr/AgOpenWeb/pull/102
[#103]: https://github.com/renatorgr/AgOpenWeb/pull/103
[#104]: https://github.com/renatorgr/AgOpenWeb/pull/104
[#105]: https://github.com/renatorgr/AgOpenWeb/pull/105
[#106]: https://github.com/renatorgr/AgOpenWeb/pull/106
[#107]: https://github.com/renatorgr/AgOpenWeb/pull/107
[#108]: https://github.com/renatorgr/AgOpenWeb/pull/108
[#109]: https://github.com/renatorgr/AgOpenWeb/pull/109
[#110]: https://github.com/renatorgr/AgOpenWeb/pull/110
[#111]: https://github.com/renatorgr/AgOpenWeb/pull/111
[#112]: https://github.com/renatorgr/AgOpenWeb/pull/112
[#113]: https://github.com/renatorgr/AgOpenWeb/pull/113
[#114]: https://github.com/renatorgr/AgOpenWeb/pull/114
[#115]: https://github.com/renatorgr/AgOpenWeb/pull/115
[#116]: https://github.com/renatorgr/AgOpenWeb/pull/116
[#117]: https://github.com/renatorgr/AgOpenWeb/pull/117
[#118]: https://github.com/renatorgr/AgOpenWeb/pull/118
[#119]: https://github.com/renatorgr/AgOpenWeb/pull/119
[#120]: https://github.com/renatorgr/AgOpenWeb/pull/120
[#121]: https://github.com/renatorgr/AgOpenWeb/pull/121
[#122]: https://github.com/renatorgr/AgOpenWeb/pull/122
[#123]: https://github.com/renatorgr/AgOpenWeb/pull/123
[#124]: https://github.com/renatorgr/AgOpenWeb/pull/124
[#125]: https://github.com/renatorgr/AgOpenWeb/pull/125
[#126]: https://github.com/renatorgr/AgOpenWeb/pull/126
[#127]: https://github.com/renatorgr/AgOpenWeb/pull/127
[#128]: https://github.com/renatorgr/AgOpenWeb/pull/128
[#129]: https://github.com/renatorgr/AgOpenWeb/pull/129
[#130]: https://github.com/renatorgr/AgOpenWeb/pull/130
[#131]: https://github.com/renatorgr/AgOpenWeb/pull/131
[#132]: https://github.com/renatorgr/AgOpenWeb/pull/132
[#134]: https://github.com/renatorgr/AgOpenWeb/pull/134
[#135]: https://github.com/renatorgr/AgOpenWeb/pull/135
[#136]: https://github.com/renatorgr/AgOpenWeb/pull/136
[#137]: https://github.com/renatorgr/AgOpenWeb/pull/137
[#139]: https://github.com/renatorgr/AgOpenWeb/pull/139
[#140]: https://github.com/renatorgr/AgOpenWeb/pull/140
[#141]: https://github.com/renatorgr/AgOpenWeb/pull/141
[#142]: https://github.com/renatorgr/AgOpenWeb/pull/142
[#143]: https://github.com/renatorgr/AgOpenWeb/pull/143
[#144]: https://github.com/renatorgr/AgOpenWeb/pull/144
[#145]: https://github.com/renatorgr/AgOpenWeb/pull/145
[#146]: https://github.com/renatorgr/AgOpenWeb/pull/146
[#147]: https://github.com/renatorgr/AgOpenWeb/pull/147
[#148]: https://github.com/renatorgr/AgOpenWeb/pull/148
[#149]: https://github.com/renatorgr/AgOpenWeb/pull/149
[#150]: https://github.com/renatorgr/AgOpenWeb/pull/150
[#151]: https://github.com/renatorgr/AgOpenWeb/pull/151
[#152]: https://github.com/renatorgr/AgOpenWeb/pull/152
[#153]: https://github.com/renatorgr/AgOpenWeb/pull/153
[#155]: https://github.com/renatorgr/AgOpenWeb/pull/155
[#156]: https://github.com/renatorgr/AgOpenWeb/pull/156
[#157]: https://github.com/renatorgr/AgOpenWeb/pull/157
[#158]: https://github.com/renatorgr/AgOpenWeb/pull/158
[#159]: https://github.com/renatorgr/AgOpenWeb/pull/159
[#164]: https://github.com/renatorgr/AgOpenWeb/pull/164
[#165]: https://github.com/renatorgr/AgOpenWeb/pull/165
[#166]: https://github.com/renatorgr/AgOpenWeb/pull/166
[#167]: https://github.com/renatorgr/AgOpenWeb/pull/167
[#168]: https://github.com/renatorgr/AgOpenWeb/pull/168
[#169]: https://github.com/renatorgr/AgOpenWeb/pull/169
[#170]: https://github.com/renatorgr/AgOpenWeb/pull/170
[#171]: https://github.com/renatorgr/AgOpenWeb/pull/171
[#172]: https://github.com/renatorgr/AgOpenWeb/pull/172
[#173]: https://github.com/renatorgr/AgOpenWeb/pull/173
[#174]: https://github.com/renatorgr/AgOpenWeb/pull/174
[#175]: https://github.com/renatorgr/AgOpenWeb/pull/175
[#176]: https://github.com/renatorgr/AgOpenWeb/pull/176
[#178]: https://github.com/renatorgr/AgOpenWeb/pull/178
[#179]: https://github.com/renatorgr/AgOpenWeb/pull/179
[#180]: https://github.com/renatorgr/AgOpenWeb/pull/180
[#181]: https://github.com/renatorgr/AgOpenWeb/pull/181
[#182]: https://github.com/renatorgr/AgOpenWeb/pull/182
[#183]: https://github.com/renatorgr/AgOpenWeb/pull/183
[#184]: https://github.com/renatorgr/AgOpenWeb/pull/184
[#185]: https://github.com/renatorgr/AgOpenWeb/pull/185
[#186]: https://github.com/renatorgr/AgOpenWeb/pull/186
[#187]: https://github.com/renatorgr/AgOpenWeb/pull/187
[#188]: https://github.com/renatorgr/AgOpenWeb/pull/188
[#189]: https://github.com/renatorgr/AgOpenWeb/pull/189
[#190]: https://github.com/renatorgr/AgOpenWeb/pull/190
[#191]: https://github.com/renatorgr/AgOpenWeb/pull/191
[#192]: https://github.com/renatorgr/AgOpenWeb/pull/192
[#193]: https://github.com/renatorgr/AgOpenWeb/pull/193
[#194]: https://github.com/renatorgr/AgOpenWeb/pull/194
[#195]: https://github.com/renatorgr/AgOpenWeb/pull/195
[#196]: https://github.com/renatorgr/AgOpenWeb/pull/196
[#197]: https://github.com/renatorgr/AgOpenWeb/pull/197
[#198]: https://github.com/renatorgr/AgOpenWeb/pull/198
[#199]: https://github.com/renatorgr/AgOpenWeb/pull/199
[#200]: https://github.com/renatorgr/AgOpenWeb/pull/200
[#201]: https://github.com/renatorgr/AgOpenWeb/pull/201
[#202]: https://github.com/renatorgr/AgOpenWeb/pull/202
[#203]: https://github.com/renatorgr/AgOpenWeb/pull/203
[#204]: https://github.com/renatorgr/AgOpenWeb/pull/204
[#205]: https://github.com/renatorgr/AgOpenWeb/pull/205
[#206]: https://github.com/renatorgr/AgOpenWeb/pull/206
[#207]: https://github.com/renatorgr/AgOpenWeb/pull/207
[#208]: https://github.com/renatorgr/AgOpenWeb/pull/208
[#209]: https://github.com/renatorgr/AgOpenWeb/pull/209
[#210]: https://github.com/renatorgr/AgOpenWeb/pull/210
[#211]: https://github.com/renatorgr/AgOpenWeb/pull/211
[#212]: https://github.com/renatorgr/AgOpenWeb/pull/212
[#213]: https://github.com/renatorgr/AgOpenWeb/pull/213
[#214]: https://github.com/renatorgr/AgOpenWeb/pull/214
[#215]: https://github.com/renatorgr/AgOpenWeb/pull/215
[#216]: https://github.com/renatorgr/AgOpenWeb/pull/216
[#217]: https://github.com/renatorgr/AgOpenWeb/pull/217
[#218]: https://github.com/renatorgr/AgOpenWeb/pull/218
[#219]: https://github.com/renatorgr/AgOpenWeb/pull/219
[#220]: https://github.com/renatorgr/AgOpenWeb/pull/220
[#221]: https://github.com/renatorgr/AgOpenWeb/pull/221
[#222]: https://github.com/renatorgr/AgOpenWeb/pull/222
[#223]: https://github.com/renatorgr/AgOpenWeb/pull/223
[#224]: https://github.com/renatorgr/AgOpenWeb/pull/224
[#225]: https://github.com/renatorgr/AgOpenWeb/pull/225
[#226]: https://github.com/renatorgr/AgOpenWeb/pull/226
[#227]: https://github.com/renatorgr/AgOpenWeb/pull/227
[#228]: https://github.com/renatorgr/AgOpenWeb/pull/228
[#229]: https://github.com/renatorgr/AgOpenWeb/pull/229
[#230]: https://github.com/renatorgr/AgOpenWeb/pull/230
[#231]: https://github.com/renatorgr/AgOpenWeb/pull/231
[#232]: https://github.com/renatorgr/AgOpenWeb/pull/232
[#233]: https://github.com/renatorgr/AgOpenWeb/pull/233
[#234]: https://github.com/renatorgr/AgOpenWeb/pull/234
[#235]: https://github.com/renatorgr/AgOpenWeb/pull/235
[#236]: https://github.com/renatorgr/AgOpenWeb/pull/236
[#237]: https://github.com/renatorgr/AgOpenWeb/pull/237
[#238]: https://github.com/renatorgr/AgOpenWeb/pull/238
[#239]: https://github.com/renatorgr/AgOpenWeb/pull/239
[#240]: https://github.com/renatorgr/AgOpenWeb/pull/240
[#241]: https://github.com/renatorgr/AgOpenWeb/pull/241
[#242]: https://github.com/renatorgr/AgOpenWeb/pull/242
[#243]: https://github.com/renatorgr/AgOpenWeb/pull/243
[#244]: https://github.com/renatorgr/AgOpenWeb/pull/244
[#245]: https://github.com/renatorgr/AgOpenWeb/pull/245
[#246]: https://github.com/renatorgr/AgOpenWeb/pull/246
[#247]: https://github.com/renatorgr/AgOpenWeb/pull/247
[#248]: https://github.com/renatorgr/AgOpenWeb/pull/248
[#249]: https://github.com/renatorgr/AgOpenWeb/pull/249
[#250]: https://github.com/renatorgr/AgOpenWeb/pull/250
[#251]: https://github.com/renatorgr/AgOpenWeb/pull/251
[#252]: https://github.com/renatorgr/AgOpenWeb/pull/252
[#253]: https://github.com/renatorgr/AgOpenWeb/pull/253
[#254]: https://github.com/renatorgr/AgOpenWeb/pull/254
[#255]: https://github.com/renatorgr/AgOpenWeb/pull/255
[#256]: https://github.com/renatorgr/AgOpenWeb/pull/256
[#257]: https://github.com/renatorgr/AgOpenWeb/pull/257
[#258]: https://github.com/renatorgr/AgOpenWeb/pull/258
[#259]: https://github.com/renatorgr/AgOpenWeb/pull/259
[#260]: https://github.com/renatorgr/AgOpenWeb/pull/260
[#261]: https://github.com/renatorgr/AgOpenWeb/pull/261
[#262]: https://github.com/renatorgr/AgOpenWeb/pull/262
[#263]: https://github.com/renatorgr/AgOpenWeb/pull/263
[#264]: https://github.com/renatorgr/AgOpenWeb/pull/264
[#265]: https://github.com/renatorgr/AgOpenWeb/pull/265
[#266]: https://github.com/renatorgr/AgOpenWeb/pull/266
[#267]: https://github.com/renatorgr/AgOpenWeb/pull/267
[#268]: https://github.com/renatorgr/AgOpenWeb/pull/268
[#269]: https://github.com/renatorgr/AgOpenWeb/pull/269
[#270]: https://github.com/renatorgr/AgOpenWeb/pull/270
[#271]: https://github.com/renatorgr/AgOpenWeb/pull/271
[#272]: https://github.com/renatorgr/AgOpenWeb/pull/272
[#273]: https://github.com/renatorgr/AgOpenWeb/pull/273
[#274]: https://github.com/renatorgr/AgOpenWeb/pull/274
[#275]: https://github.com/renatorgr/AgOpenWeb/pull/275
[#276]: https://github.com/renatorgr/AgOpenWeb/pull/276
[#277]: https://github.com/renatorgr/AgOpenWeb/pull/277
[#278]: https://github.com/renatorgr/AgOpenWeb/pull/278
[#279]: https://github.com/renatorgr/AgOpenWeb/pull/279
[#280]: https://github.com/renatorgr/AgOpenWeb/pull/280
[#281]: https://github.com/renatorgr/AgOpenWeb/pull/281
[#282]: https://github.com/renatorgr/AgOpenWeb/pull/282
[#283]: https://github.com/renatorgr/AgOpenWeb/pull/283
[#284]: https://github.com/renatorgr/AgOpenWeb/pull/284
[#285]: https://github.com/renatorgr/AgOpenWeb/pull/285
[#286]: https://github.com/renatorgr/AgOpenWeb/pull/286
[#287]: https://github.com/renatorgr/AgOpenWeb/pull/287
[#288]: https://github.com/renatorgr/AgOpenWeb/pull/288
[#289]: https://github.com/renatorgr/AgOpenWeb/pull/289
[#290]: https://github.com/renatorgr/AgOpenWeb/pull/290
[#291]: https://github.com/renatorgr/AgOpenWeb/pull/291
[#292]: https://github.com/renatorgr/AgOpenWeb/pull/292
[#293]: https://github.com/renatorgr/AgOpenWeb/pull/293
[#294]: https://github.com/renatorgr/AgOpenWeb/pull/294
[#295]: https://github.com/renatorgr/AgOpenWeb/pull/295
[#296]: https://github.com/renatorgr/AgOpenWeb/pull/296
[#297]: https://github.com/renatorgr/AgOpenWeb/pull/297
[#298]: https://github.com/renatorgr/AgOpenWeb/pull/298
[#299]: https://github.com/renatorgr/AgOpenWeb/pull/299
[#300]: https://github.com/renatorgr/AgOpenWeb/pull/300
[#301]: https://github.com/renatorgr/AgOpenWeb/pull/301
[#302]: https://github.com/renatorgr/AgOpenWeb/pull/302
[#303]: https://github.com/renatorgr/AgOpenWeb/pull/303
[#304]: https://github.com/renatorgr/AgOpenWeb/pull/304
[#305]: https://github.com/renatorgr/AgOpenWeb/pull/305
[#306]: https://github.com/renatorgr/AgOpenWeb/pull/306
[#307]: https://github.com/renatorgr/AgOpenWeb/pull/307
[#308]: https://github.com/renatorgr/AgOpenWeb/pull/308
[#309]: https://github.com/renatorgr/AgOpenWeb/pull/309
[#310]: https://github.com/renatorgr/AgOpenWeb/pull/310
[#311]: https://github.com/renatorgr/AgOpenWeb/pull/311
[#312]: https://github.com/renatorgr/AgOpenWeb/pull/312
[#313]: https://github.com/renatorgr/AgOpenWeb/pull/313
[#314]: https://github.com/renatorgr/AgOpenWeb/pull/314
[#315]: https://github.com/renatorgr/AgOpenWeb/pull/315
[#316]: https://github.com/renatorgr/AgOpenWeb/pull/316
[#317]: https://github.com/renatorgr/AgOpenWeb/pull/317
[#318]: https://github.com/renatorgr/AgOpenWeb/pull/318
[#319]: https://github.com/renatorgr/AgOpenWeb/pull/319
[#320]: https://github.com/renatorgr/AgOpenWeb/pull/320
[#321]: https://github.com/renatorgr/AgOpenWeb/pull/321
[#322]: https://github.com/renatorgr/AgOpenWeb/pull/322
[#323]: https://github.com/renatorgr/AgOpenWeb/pull/323
[#324]: https://github.com/renatorgr/AgOpenWeb/pull/324
[#325]: https://github.com/renatorgr/AgOpenWeb/pull/325
[#326]: https://github.com/renatorgr/AgOpenWeb/pull/326
[#327]: https://github.com/renatorgr/AgOpenWeb/pull/327
[#328]: https://github.com/renatorgr/AgOpenWeb/pull/328
[#329]: https://github.com/renatorgr/AgOpenWeb/pull/329
[#330]: https://github.com/renatorgr/AgOpenWeb/pull/330
[#331]: https://github.com/renatorgr/AgOpenWeb/pull/331
[#332]: https://github.com/renatorgr/AgOpenWeb/pull/332
[#333]: https://github.com/renatorgr/AgOpenWeb/pull/333
[#334]: https://github.com/renatorgr/AgOpenWeb/pull/334
[#335]: https://github.com/renatorgr/AgOpenWeb/pull/335
[#336]: https://github.com/renatorgr/AgOpenWeb/pull/336
[#337]: https://github.com/renatorgr/AgOpenWeb/pull/337
[#338]: https://github.com/renatorgr/AgOpenWeb/pull/338
[#339]: https://github.com/renatorgr/AgOpenWeb/pull/339
[#340]: https://github.com/renatorgr/AgOpenWeb/pull/340
[#341]: https://github.com/renatorgr/AgOpenWeb/pull/341
[#342]: https://github.com/renatorgr/AgOpenWeb/pull/342
[#343]: https://github.com/renatorgr/AgOpenWeb/pull/343
[#344]: https://github.com/renatorgr/AgOpenWeb/pull/344
[#345]: https://github.com/renatorgr/AgOpenWeb/pull/345
[#346]: https://github.com/renatorgr/AgOpenWeb/pull/346
[#347]: https://github.com/renatorgr/AgOpenWeb/pull/347
[#348]: https://github.com/renatorgr/AgOpenWeb/pull/348
[#349]: https://github.com/renatorgr/AgOpenWeb/pull/349
[#350]: https://github.com/renatorgr/AgOpenWeb/pull/350
[#351]: https://github.com/renatorgr/AgOpenWeb/pull/351
[#352]: https://github.com/renatorgr/AgOpenWeb/pull/352
[#353]: https://github.com/renatorgr/AgOpenWeb/pull/353
[#354]: https://github.com/renatorgr/AgOpenWeb/pull/354
[#355]: https://github.com/renatorgr/AgOpenWeb/pull/355
[#356]: https://github.com/renatorgr/AgOpenWeb/pull/356
[#357]: https://github.com/renatorgr/AgOpenWeb/pull/357
[#358]: https://github.com/renatorgr/AgOpenWeb/pull/358
[#359]: https://github.com/renatorgr/AgOpenWeb/pull/359
[#360]: https://github.com/renatorgr/AgOpenWeb/pull/360
[#361]: https://github.com/renatorgr/AgOpenWeb/pull/361
[#362]: https://github.com/renatorgr/AgOpenWeb/pull/362
[#363]: https://github.com/renatorgr/AgOpenWeb/pull/363
[#364]: https://github.com/renatorgr/AgOpenWeb/pull/364
[#365]: https://github.com/renatorgr/AgOpenWeb/pull/365
[#366]: https://github.com/renatorgr/AgOpenWeb/pull/366
[#367]: https://github.com/renatorgr/AgOpenWeb/pull/367
[#368]: https://github.com/renatorgr/AgOpenWeb/pull/368
[#369]: https://github.com/renatorgr/AgOpenWeb/pull/369
[#370]: https://github.com/renatorgr/AgOpenWeb/pull/370
[#371]: https://github.com/renatorgr/AgOpenWeb/pull/371
[#372]: https://github.com/renatorgr/AgOpenWeb/pull/372
[#373]: https://github.com/renatorgr/AgOpenWeb/pull/373
[#374]: https://github.com/renatorgr/AgOpenWeb/pull/374
[#375]: https://github.com/renatorgr/AgOpenWeb/pull/375
[#376]: https://github.com/renatorgr/AgOpenWeb/pull/376
[#377]: https://github.com/renatorgr/AgOpenWeb/pull/377
[#378]: https://github.com/renatorgr/AgOpenWeb/pull/378
[#379]: https://github.com/renatorgr/AgOpenWeb/pull/379
[#380]: https://github.com/renatorgr/AgOpenWeb/pull/380
[#381]: https://github.com/renatorgr/AgOpenWeb/pull/381
[#382]: https://github.com/renatorgr/AgOpenWeb/pull/382
[#383]: https://github.com/renatorgr/AgOpenWeb/pull/383
[#384]: https://github.com/renatorgr/AgOpenWeb/pull/384
[#385]: https://github.com/renatorgr/AgOpenWeb/pull/385
[#386]: https://github.com/renatorgr/AgOpenWeb/pull/386
[#387]: https://github.com/renatorgr/AgOpenWeb/pull/387
[#388]: https://github.com/renatorgr/AgOpenWeb/pull/388
[#389]: https://github.com/renatorgr/AgOpenWeb/pull/389
[#390]: https://github.com/renatorgr/AgOpenWeb/pull/390
[#391]: https://github.com/renatorgr/AgOpenWeb/pull/391
[#392]: https://github.com/renatorgr/AgOpenWeb/pull/392
[#393]: https://github.com/renatorgr/AgOpenWeb/pull/393
[#394]: https://github.com/renatorgr/AgOpenWeb/pull/394
[#395]: https://github.com/renatorgr/AgOpenWeb/pull/395
[#396]: https://github.com/renatorgr/AgOpenWeb/pull/396
[#397]: https://github.com/renatorgr/AgOpenWeb/pull/397
[#398]: https://github.com/renatorgr/AgOpenWeb/pull/398
[#399]: https://github.com/renatorgr/AgOpenWeb/pull/399
[#400]: https://github.com/renatorgr/AgOpenWeb/pull/400
[#401]: https://github.com/renatorgr/AgOpenWeb/pull/401
[#402]: https://github.com/renatorgr/AgOpenWeb/pull/402
[#403]: https://github.com/renatorgr/AgOpenWeb/pull/403
[#404]: https://github.com/renatorgr/AgOpenWeb/pull/404
[#405]: https://github.com/renatorgr/AgOpenWeb/pull/405
[#406]: https://github.com/renatorgr/AgOpenWeb/pull/406
[#407]: https://github.com/renatorgr/AgOpenWeb/pull/407
[#408]: https://github.com/renatorgr/AgOpenWeb/pull/408
[#409]: https://github.com/renatorgr/AgOpenWeb/pull/409
[#410]: https://github.com/renatorgr/AgOpenWeb/pull/410
[#411]: https://github.com/renatorgr/AgOpenWeb/pull/411
[#412]: https://github.com/renatorgr/AgOpenWeb/pull/412
[#413]: https://github.com/renatorgr/AgOpenWeb/pull/413
[#414]: https://github.com/renatorgr/AgOpenWeb/pull/414
[#415]: https://github.com/renatorgr/AgOpenWeb/pull/415
[#416]: https://github.com/renatorgr/AgOpenWeb/pull/416
[#417]: https://github.com/renatorgr/AgOpenWeb/pull/417
[#418]: https://github.com/renatorgr/AgOpenWeb/pull/418
[#419]: https://github.com/renatorgr/AgOpenWeb/pull/419
[#420]: https://github.com/renatorgr/AgOpenWeb/pull/420
[#421]: https://github.com/renatorgr/AgOpenWeb/pull/421
[#422]: https://github.com/renatorgr/AgOpenWeb/pull/422
[#423]: https://github.com/renatorgr/AgOpenWeb/pull/423
[#424]: https://github.com/renatorgr/AgOpenWeb/pull/424
[#425]: https://github.com/renatorgr/AgOpenWeb/pull/425
[#426]: https://github.com/renatorgr/AgOpenWeb/pull/426
[#427]: https://github.com/renatorgr/AgOpenWeb/pull/427
[#428]: https://github.com/renatorgr/AgOpenWeb/pull/428
[#429]: https://github.com/renatorgr/AgOpenWeb/pull/429
[#430]: https://github.com/renatorgr/AgOpenWeb/pull/430
[#431]: https://github.com/renatorgr/AgOpenWeb/pull/431
[#432]: https://github.com/renatorgr/AgOpenWeb/pull/432
[#433]: https://github.com/renatorgr/AgOpenWeb/pull/433
[#434]: https://github.com/renatorgr/AgOpenWeb/pull/434
[#435]: https://github.com/renatorgr/AgOpenWeb/pull/435
[#436]: https://github.com/renatorgr/AgOpenWeb/pull/436
[#437]: https://github.com/renatorgr/AgOpenWeb/pull/437
[#438]: https://github.com/renatorgr/AgOpenWeb/pull/438
[#439]: https://github.com/renatorgr/AgOpenWeb/pull/439
[#440]: https://github.com/renatorgr/AgOpenWeb/pull/440
[#441]: https://github.com/renatorgr/AgOpenWeb/pull/441
[#442]: https://github.com/renatorgr/AgOpenWeb/pull/442
[#443]: https://github.com/renatorgr/AgOpenWeb/pull/443
[#444]: https://github.com/renatorgr/AgOpenWeb/pull/444
[#445]: https://github.com/renatorgr/AgOpenWeb/pull/445
[#446]: https://github.com/renatorgr/AgOpenWeb/pull/446
[#447]: https://github.com/renatorgr/AgOpenWeb/pull/447
[#448]: https://github.com/renatorgr/AgOpenWeb/pull/448
[#449]: https://github.com/renatorgr/AgOpenWeb/pull/449
[#450]: https://github.com/renatorgr/AgOpenWeb/pull/450
[#451]: https://github.com/renatorgr/AgOpenWeb/pull/451
[#452]: https://github.com/renatorgr/AgOpenWeb/pull/452
[#453]: https://github.com/renatorgr/AgOpenWeb/pull/453
[#454]: https://github.com/renatorgr/AgOpenWeb/pull/454
[#455]: https://github.com/renatorgr/AgOpenWeb/pull/455
[#456]: https://github.com/renatorgr/AgOpenWeb/pull/456
[#457]: https://github.com/renatorgr/AgOpenWeb/pull/457
[#458]: https://github.com/renatorgr/AgOpenWeb/pull/458
[#459]: https://github.com/renatorgr/AgOpenWeb/pull/459
[#460]: https://github.com/renatorgr/AgOpenWeb/pull/460
[#461]: https://github.com/renatorgr/AgOpenWeb/pull/461
[#462]: https://github.com/renatorgr/AgOpenWeb/pull/462
[#463]: https://github.com/renatorgr/AgOpenWeb/pull/463
[#464]: https://github.com/renatorgr/AgOpenWeb/pull/464
[#465]: https://github.com/renatorgr/AgOpenWeb/pull/465
[#466]: https://github.com/renatorgr/AgOpenWeb/pull/466
[#467]: https://github.com/renatorgr/AgOpenWeb/pull/467
[#468]: https://github.com/renatorgr/AgOpenWeb/pull/468
[#469]: https://github.com/renatorgr/AgOpenWeb/pull/469
[#470]: https://github.com/renatorgr/AgOpenWeb/pull/470
[#471]: https://github.com/renatorgr/AgOpenWeb/pull/471
[#472]: https://github.com/renatorgr/AgOpenWeb/pull/472
[#473]: https://github.com/renatorgr/AgOpenWeb/pull/473
[#474]: https://github.com/renatorgr/AgOpenWeb/pull/474
[#475]: https://github.com/renatorgr/AgOpenWeb/pull/475
[#476]: https://github.com/renatorgr/AgOpenWeb/pull/476
[#477]: https://github.com/renatorgr/AgOpenWeb/pull/477
[#478]: https://github.com/renatorgr/AgOpenWeb/pull/478
[#479]: https://github.com/renatorgr/AgOpenWeb/pull/479
[#480]: https://github.com/renatorgr/AgOpenWeb/pull/480
[#481]: https://github.com/renatorgr/AgOpenWeb/pull/481
[#482]: https://github.com/renatorgr/AgOpenWeb/pull/482
[#483]: https://github.com/renatorgr/AgOpenWeb/pull/483
[#484]: https://github.com/renatorgr/AgOpenWeb/pull/484
[#485]: https://github.com/renatorgr/AgOpenWeb/pull/485
[#486]: https://github.com/renatorgr/AgOpenWeb/pull/486
[#487]: https://github.com/renatorgr/AgOpenWeb/pull/487
[#488]: https://github.com/renatorgr/AgOpenWeb/pull/488
[#489]: https://github.com/renatorgr/AgOpenWeb/pull/489
[#490]: https://github.com/renatorgr/AgOpenWeb/pull/490
[#491]: https://github.com/renatorgr/AgOpenWeb/pull/491
[#492]: https://github.com/renatorgr/AgOpenWeb/pull/492
[#493]: https://github.com/renatorgr/AgOpenWeb/pull/493
[#494]: https://github.com/renatorgr/AgOpenWeb/pull/494
[#495]: https://github.com/renatorgr/AgOpenWeb/pull/495
[#496]: https://github.com/renatorgr/AgOpenWeb/pull/496
[#497]: https://github.com/renatorgr/AgOpenWeb/pull/497
[#498]: https://github.com/renatorgr/AgOpenWeb/pull/498
[#499]: https://github.com/renatorgr/AgOpenWeb/pull/499
[#500]: https://github.com/renatorgr/AgOpenWeb/pull/500
[#501]: https://github.com/renatorgr/AgOpenWeb/pull/501
[#502]: https://github.com/renatorgr/AgOpenWeb/pull/502
[#503]: https://github.com/renatorgr/AgOpenWeb/pull/503
[#504]: https://github.com/renatorgr/AgOpenWeb/pull/504
[#505]: https://github.com/renatorgr/AgOpenWeb/pull/505
[#506]: https://github.com/renatorgr/AgOpenWeb/pull/506
[#507]: https://github.com/renatorgr/AgOpenWeb/pull/507
[#508]: https://github.com/renatorgr/AgOpenWeb/pull/508
[#509]: https://github.com/renatorgr/AgOpenWeb/pull/509
[#510]: https://github.com/renatorgr/AgOpenWeb/pull/510
[#511]: https://github.com/renatorgr/AgOpenWeb/pull/511
[#513]: https://github.com/renatorgr/AgOpenWeb/pull/513
[#514]: https://github.com/renatorgr/AgOpenWeb/pull/514
[#515]: https://github.com/renatorgr/AgOpenWeb/pull/515
[#516]: https://github.com/renatorgr/AgOpenWeb/pull/516
[#517]: https://github.com/renatorgr/AgOpenWeb/pull/517
[#518]: https://github.com/renatorgr/AgOpenWeb/pull/518
[#519]: https://github.com/renatorgr/AgOpenWeb/pull/519
[#520]: https://github.com/renatorgr/AgOpenWeb/pull/520
[#521]: https://github.com/renatorgr/AgOpenWeb/pull/521
[#522]: https://github.com/renatorgr/AgOpenWeb/pull/522
[#523]: https://github.com/renatorgr/AgOpenWeb/pull/523
[#524]: https://github.com/renatorgr/AgOpenWeb/pull/524
[#525]: https://github.com/renatorgr/AgOpenWeb/pull/525
[#526]: https://github.com/renatorgr/AgOpenWeb/pull/526
[#527]: https://github.com/renatorgr/AgOpenWeb/pull/527
[#528]: https://github.com/renatorgr/AgOpenWeb/pull/528
[#529]: https://github.com/renatorgr/AgOpenWeb/pull/529
[#530]: https://github.com/renatorgr/AgOpenWeb/pull/530
[#531]: https://github.com/renatorgr/AgOpenWeb/pull/531
[#532]: https://github.com/renatorgr/AgOpenWeb/pull/532
[#533]: https://github.com/renatorgr/AgOpenWeb/pull/533
[#534]: https://github.com/renatorgr/AgOpenWeb/pull/534
[#535]: https://github.com/renatorgr/AgOpenWeb/pull/535
[#536]: https://github.com/renatorgr/AgOpenWeb/pull/536
[#537]: https://github.com/renatorgr/AgOpenWeb/pull/537
[#538]: https://github.com/renatorgr/AgOpenWeb/pull/538
[#539]: https://github.com/renatorgr/AgOpenWeb/pull/539
[#540]: https://github.com/renatorgr/AgOpenWeb/pull/540
[#541]: https://github.com/renatorgr/AgOpenWeb/pull/541
[#542]: https://github.com/renatorgr/AgOpenWeb/pull/542
[#543]: https://github.com/renatorgr/AgOpenWeb/pull/543
[#544]: https://github.com/renatorgr/AgOpenWeb/pull/544
[#545]: https://github.com/renatorgr/AgOpenWeb/pull/545
[#546]: https://github.com/renatorgr/AgOpenWeb/pull/546
[#547]: https://github.com/renatorgr/AgOpenWeb/pull/547
[#548]: https://github.com/renatorgr/AgOpenWeb/pull/548
[#549]: https://github.com/renatorgr/AgOpenWeb/pull/549
[#550]: https://github.com/renatorgr/AgOpenWeb/pull/550
[#551]: https://github.com/renatorgr/AgOpenWeb/pull/551
[#552]: https://github.com/renatorgr/AgOpenWeb/pull/552
[#553]: https://github.com/renatorgr/AgOpenWeb/pull/553
[#554]: https://github.com/renatorgr/AgOpenWeb/pull/554
[#555]: https://github.com/renatorgr/AgOpenWeb/pull/555
[#556]: https://github.com/renatorgr/AgOpenWeb/pull/556
[#557]: https://github.com/renatorgr/AgOpenWeb/pull/557
[#558]: https://github.com/renatorgr/AgOpenWeb/pull/558
[#559]: https://github.com/renatorgr/AgOpenWeb/pull/559
[#560]: https://github.com/renatorgr/AgOpenWeb/pull/560
[#561]: https://github.com/renatorgr/AgOpenWeb/pull/561
[#562]: https://github.com/renatorgr/AgOpenWeb/pull/562
[#563]: https://github.com/renatorgr/AgOpenWeb/pull/563
[#564]: https://github.com/renatorgr/AgOpenWeb/pull/564
[#565]: https://github.com/renatorgr/AgOpenWeb/pull/565
[#566]: https://github.com/renatorgr/AgOpenWeb/pull/566
[#567]: https://github.com/renatorgr/AgOpenWeb/pull/567
[#568]: https://github.com/renatorgr/AgOpenWeb/pull/568
[#569]: https://github.com/renatorgr/AgOpenWeb/pull/569
[#570]: https://github.com/renatorgr/AgOpenWeb/pull/570
[#571]: https://github.com/renatorgr/AgOpenWeb/pull/571
[#572]: https://github.com/renatorgr/AgOpenWeb/pull/572
[#573]: https://github.com/renatorgr/AgOpenWeb/pull/573
[#574]: https://github.com/renatorgr/AgOpenWeb/pull/574
[#575]: https://github.com/renatorgr/AgOpenWeb/pull/575
[#576]: https://github.com/renatorgr/AgOpenWeb/pull/576
[#577]: https://github.com/renatorgr/AgOpenWeb/pull/577
[#578]: https://github.com/renatorgr/AgOpenWeb/pull/578
[#579]: https://github.com/renatorgr/AgOpenWeb/pull/579
[#580]: https://github.com/renatorgr/AgOpenWeb/pull/580
[#581]: https://github.com/renatorgr/AgOpenWeb/pull/581
[#582]: https://github.com/renatorgr/AgOpenWeb/pull/582
[#583]: https://github.com/renatorgr/AgOpenWeb/pull/583
[#584]: https://github.com/renatorgr/AgOpenWeb/pull/584
[#585]: https://github.com/renatorgr/AgOpenWeb/pull/585
[#586]: https://github.com/renatorgr/AgOpenWeb/pull/586
[#587]: https://github.com/renatorgr/AgOpenWeb/pull/587
[#588]: https://github.com/renatorgr/AgOpenWeb/pull/588
[#589]: https://github.com/renatorgr/AgOpenWeb/pull/589
[#590]: https://github.com/renatorgr/AgOpenWeb/pull/590
[#591]: https://github.com/renatorgr/AgOpenWeb/pull/591
[#592]: https://github.com/renatorgr/AgOpenWeb/pull/592
[#593]: https://github.com/renatorgr/AgOpenWeb/pull/593
[#594]: https://github.com/renatorgr/AgOpenWeb/pull/594
[#595]: https://github.com/renatorgr/AgOpenWeb/pull/595
[#596]: https://github.com/renatorgr/AgOpenWeb/pull/596
[#597]: https://github.com/renatorgr/AgOpenWeb/pull/597
[#598]: https://github.com/renatorgr/AgOpenWeb/pull/598
[#599]: https://github.com/renatorgr/AgOpenWeb/pull/599
[#600]: https://github.com/renatorgr/AgOpenWeb/pull/600
[#601]: https://github.com/renatorgr/AgOpenWeb/pull/601
[#602]: https://github.com/renatorgr/AgOpenWeb/pull/602
[#603]: https://github.com/renatorgr/AgOpenWeb/pull/603
[#604]: https://github.com/renatorgr/AgOpenWeb/pull/604
[#605]: https://github.com/renatorgr/AgOpenWeb/pull/605
[#606]: https://github.com/renatorgr/AgOpenWeb/pull/606
[#607]: https://github.com/renatorgr/AgOpenWeb/pull/607
[#608]: https://github.com/renatorgr/AgOpenWeb/pull/608
[#609]: https://github.com/renatorgr/AgOpenWeb/pull/609
[#610]: https://github.com/renatorgr/AgOpenWeb/pull/610
[#611]: https://github.com/renatorgr/AgOpenWeb/pull/611
[#616]: https://github.com/renatorgr/AgOpenWeb/pull/616
[#617]: https://github.com/renatorgr/AgOpenWeb/pull/617
[#618]: https://github.com/renatorgr/AgOpenWeb/pull/618
[#619]: https://github.com/renatorgr/AgOpenWeb/pull/619
[#642]: https://github.com/renatorgr/AgOpenWeb/pull/642
[#643]: https://github.com/renatorgr/AgOpenWeb/pull/643
[#644]: https://github.com/renatorgr/AgOpenWeb/pull/644
[#645]: https://github.com/renatorgr/AgOpenWeb/pull/645
[#646]: https://github.com/renatorgr/AgOpenWeb/pull/646
[#647]: https://github.com/renatorgr/AgOpenWeb/pull/647
[#648]: https://github.com/renatorgr/AgOpenWeb/pull/648
[#649]: https://github.com/renatorgr/AgOpenWeb/pull/649
[#650]: https://github.com/renatorgr/AgOpenWeb/pull/650
[#651]: https://github.com/renatorgr/AgOpenWeb/pull/651
[#652]: https://github.com/renatorgr/AgOpenWeb/pull/652
[#653]: https://github.com/renatorgr/AgOpenWeb/pull/653
[#654]: https://github.com/renatorgr/AgOpenWeb/pull/654
[#655]: https://github.com/renatorgr/AgOpenWeb/pull/655
[#656]: https://github.com/renatorgr/AgOpenWeb/pull/656
[#657]: https://github.com/renatorgr/AgOpenWeb/pull/657
[#659]: https://github.com/renatorgr/AgOpenWeb/pull/659
[#660]: https://github.com/renatorgr/AgOpenWeb/pull/660
[#662]: https://github.com/renatorgr/AgOpenWeb/pull/662
[#664]: https://github.com/renatorgr/AgOpenWeb/pull/664
[#665]: https://github.com/renatorgr/AgOpenWeb/pull/665
[#666]: https://github.com/renatorgr/AgOpenWeb/pull/666
[#667]: https://github.com/renatorgr/AgOpenWeb/pull/667
[#668]: https://github.com/renatorgr/AgOpenWeb/pull/668
[#669]: https://github.com/renatorgr/AgOpenWeb/pull/669
[#670]: https://github.com/renatorgr/AgOpenWeb/pull/670
[#671]: https://github.com/renatorgr/AgOpenWeb/pull/671
[#672]: https://github.com/renatorgr/AgOpenWeb/pull/672
[#673]: https://github.com/renatorgr/AgOpenWeb/pull/673
[#674]: https://github.com/renatorgr/AgOpenWeb/pull/674
[#675]: https://github.com/renatorgr/AgOpenWeb/pull/675
[#676]: https://github.com/renatorgr/AgOpenWeb/pull/676
[#677]: https://github.com/renatorgr/AgOpenWeb/pull/677
[#678]: https://github.com/renatorgr/AgOpenWeb/pull/678
[#679]: https://github.com/renatorgr/AgOpenWeb/pull/679
[#680]: https://github.com/renatorgr/AgOpenWeb/pull/680
[#681]: https://github.com/renatorgr/AgOpenWeb/pull/681
[#683]: https://github.com/renatorgr/AgOpenWeb/pull/683
[#684]: https://github.com/renatorgr/AgOpenWeb/pull/684
[#685]: https://github.com/renatorgr/AgOpenWeb/pull/685
[#686]: https://github.com/renatorgr/AgOpenWeb/pull/686
[#687]: https://github.com/renatorgr/AgOpenWeb/pull/687
[#688]: https://github.com/renatorgr/AgOpenWeb/pull/688
[#689]: https://github.com/renatorgr/AgOpenWeb/pull/689
[#692]: https://github.com/renatorgr/AgOpenWeb/pull/692
[#693]: https://github.com/renatorgr/AgOpenWeb/pull/693
[#694]: https://github.com/renatorgr/AgOpenWeb/pull/694
[#695]: https://github.com/renatorgr/AgOpenWeb/pull/695
[#696]: https://github.com/renatorgr/AgOpenWeb/pull/696
[#697]: https://github.com/renatorgr/AgOpenWeb/pull/697
[#698]: https://github.com/renatorgr/AgOpenWeb/pull/698
[#699]: https://github.com/renatorgr/AgOpenWeb/pull/699
[#700]: https://github.com/renatorgr/AgOpenWeb/pull/700
[#701]: https://github.com/renatorgr/AgOpenWeb/pull/701
[#702]: https://github.com/renatorgr/AgOpenWeb/pull/702
[#703]: https://github.com/renatorgr/AgOpenWeb/pull/703
[#704]: https://github.com/renatorgr/AgOpenWeb/pull/704
[#705]: https://github.com/renatorgr/AgOpenWeb/pull/705
[#706]: https://github.com/renatorgr/AgOpenWeb/pull/706
[#707]: https://github.com/renatorgr/AgOpenWeb/pull/707
[#708]: https://github.com/renatorgr/AgOpenWeb/pull/708
[#709]: https://github.com/renatorgr/AgOpenWeb/pull/709
[#710]: https://github.com/renatorgr/AgOpenWeb/pull/710
[#711]: https://github.com/renatorgr/AgOpenWeb/pull/711
[#712]: https://github.com/renatorgr/AgOpenWeb/pull/712
[#713]: https://github.com/renatorgr/AgOpenWeb/pull/713
[#714]: https://github.com/renatorgr/AgOpenWeb/pull/714
[#715]: https://github.com/renatorgr/AgOpenWeb/pull/715
[#716]: https://github.com/renatorgr/AgOpenWeb/pull/716
[#717]: https://github.com/renatorgr/AgOpenWeb/pull/717
[#718]: https://github.com/renatorgr/AgOpenWeb/pull/718
[#719]: https://github.com/renatorgr/AgOpenWeb/pull/719
[#720]: https://github.com/renatorgr/AgOpenWeb/pull/720
[#721]: https://github.com/renatorgr/AgOpenWeb/pull/721
[#722]: https://github.com/renatorgr/AgOpenWeb/pull/722
[#723]: https://github.com/renatorgr/AgOpenWeb/pull/723
[#724]: https://github.com/renatorgr/AgOpenWeb/pull/724
[#725]: https://github.com/renatorgr/AgOpenWeb/pull/725
[#726]: https://github.com/renatorgr/AgOpenWeb/pull/726
[#727]: https://github.com/renatorgr/AgOpenWeb/pull/727
[#728]: https://github.com/renatorgr/AgOpenWeb/pull/728
[#729]: https://github.com/renatorgr/AgOpenWeb/pull/729
[#731]: https://github.com/renatorgr/AgOpenWeb/pull/731
[#732]: https://github.com/renatorgr/AgOpenWeb/pull/732
[#733]: https://github.com/renatorgr/AgOpenWeb/pull/733
[#734]: https://github.com/renatorgr/AgOpenWeb/pull/734
[#736]: https://github.com/renatorgr/AgOpenWeb/pull/736
[#737]: https://github.com/renatorgr/AgOpenWeb/pull/737
[#738]: https://github.com/renatorgr/AgOpenWeb/pull/738
[#739]: https://github.com/renatorgr/AgOpenWeb/pull/739
[#740]: https://github.com/renatorgr/AgOpenWeb/pull/740
[#741]: https://github.com/renatorgr/AgOpenWeb/pull/741
[#742]: https://github.com/renatorgr/AgOpenWeb/pull/742
[#743]: https://github.com/renatorgr/AgOpenWeb/pull/743
[#744]: https://github.com/renatorgr/AgOpenWeb/pull/744
[#745]: https://github.com/renatorgr/AgOpenWeb/pull/745
[#746]: https://github.com/renatorgr/AgOpenWeb/pull/746
[#747]: https://github.com/renatorgr/AgOpenWeb/pull/747
[#748]: https://github.com/renatorgr/AgOpenWeb/pull/748
[#749]: https://github.com/renatorgr/AgOpenWeb/pull/749
[#750]: https://github.com/renatorgr/AgOpenWeb/pull/750
[#751]: https://github.com/renatorgr/AgOpenWeb/pull/751
[#752]: https://github.com/renatorgr/AgOpenWeb/pull/752
[#753]: https://github.com/renatorgr/AgOpenWeb/pull/753
[#754]: https://github.com/renatorgr/AgOpenWeb/pull/754
[#755]: https://github.com/renatorgr/AgOpenWeb/pull/755
[#756]: https://github.com/renatorgr/AgOpenWeb/pull/756
[#757]: https://github.com/renatorgr/AgOpenWeb/pull/757
[#758]: https://github.com/renatorgr/AgOpenWeb/pull/758
[#759]: https://github.com/renatorgr/AgOpenWeb/pull/759
[#760]: https://github.com/renatorgr/AgOpenWeb/pull/760
[#761]: https://github.com/renatorgr/AgOpenWeb/pull/761
[#762]: https://github.com/renatorgr/AgOpenWeb/pull/762
[#763]: https://github.com/renatorgr/AgOpenWeb/pull/763
[#764]: https://github.com/renatorgr/AgOpenWeb/pull/764
[#765]: https://github.com/renatorgr/AgOpenWeb/pull/765
[#766]: https://github.com/renatorgr/AgOpenWeb/pull/766
[#767]: https://github.com/renatorgr/AgOpenWeb/pull/767
[#768]: https://github.com/renatorgr/AgOpenWeb/pull/768
[#769]: https://github.com/renatorgr/AgOpenWeb/pull/769
[#770]: https://github.com/renatorgr/AgOpenWeb/pull/770
[official #275]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/275
[official #423]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/423
[official #438]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/438
[official #441]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/441
[official #442]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/442
[official #452]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/452
[official #460]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/460
[official #461]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/461
[official #507]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/507
[official #510]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/510
[official #540]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/540
[official #542]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/542
[official #543]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/543
[official #545]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/545
[official #603]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/603
[official #613]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/613
[official #615]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/615
[official #620]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/620
[official #623]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/623
[official #624]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/624
[official #640]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/640
[official #641]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/641
[official #642]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/642
[official #643]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/643
[official #648]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/648
[official #649]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/649
[official #650]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/650
[official #651]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/651
[official #655]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/655
[official #657]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/657
[official #660]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/660
[official #661]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/661
[official #662]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/662
[official #663]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/663
[official #665]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/665
[official #666]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/666
[official #667]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/667
[official #668]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/668
[official #670]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/670
[official #671]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/671
[official #672]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/672
[official #673]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/673
[official #674]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/674
[official #682]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/682
[official #689]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/689
[official #690]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/690
[official #691]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/691
[official #696]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/696
[official #698]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/698
[official #711]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/711
[official #712]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/712
[official #716]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/716
[official #718]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/718
[official #719]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/719
[official #722]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/722
[official #725]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/725
[official #726]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/726
[official #729]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/729
[official #734]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/734
[official #740]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/740
[official #746]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/746
[official #750]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/750
[official #751]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/751
[official #752]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/752
[official #753]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/753
[official #754]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/754
[official #756]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/756
[official #760]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/760
[official #765]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/765
[official #773]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/773
[official #774]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/774
[official #775]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/775
[official #791]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/791
[official #798]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/798
[official #799]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/799
[official #804]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/804
[official #805]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/805
[official #806]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/806
[official #807]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/807
[official #815]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/815
[official #818]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/818
[official #819]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/819
[official #821]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/821
[official #823]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/823
[official #824]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/824
[official #826]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/826
[official #827]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/827
[official #828]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/828
[official #844]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/844
[official #845]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/845
[official #847]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/847
[official #864]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/864
[official #869]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/869
[official #876]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/876
[official #881]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/881
[official #882]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/882
[official #883]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/883
[official #884]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/884
[official #885]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/885
[official #886]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/886
[official #887]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/887
[official #888]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/888
[official #889]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/889
[official #890]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/890
[official #900]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/900
[official #902]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/902
[official #903]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/903
[official #904]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/904
[official #905]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/905
[official #908]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/908
[official #910]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/910
[official #911]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/911
[official #912]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/912
[official #915]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/915
[official #916]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/916
[official #917]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/917
[official #920]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/920
[official #924]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/924
[official #932]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/932
[official #936]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/936
[official #942]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/942
[official #944]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/944
[official #945]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/945
[official #946]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/946
[official #947]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/947
[official #949]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/949
[official #951]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/951
[official #956]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/956
[official #957]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/957
[official #971]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/971
[official #975]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/975
[official #993]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/993
[official #994]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/994
[official #996]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/996
[official #999]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/999
[official #1000]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1000
[official #1002]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1002
[official #1007]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1007
[official #1008]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1008
[official #1009]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1009
[official #1017]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1017
[official #1019]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1019
[official #1020]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1020
[official #1022]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1022
[official #1023]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1023
[official #1031]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1031
[official #1032]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1032
[official #1033]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1033
[official #1043]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1043
[official #1051]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1051
[official #1053]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1053
[official #1059]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1059
[official #1060]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1060
[official #1069]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1069
[official #1078]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1078
[official #1083]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1083
[official #1087]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1087
[official #1095]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1095
[official #1096]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1096
[official #1097]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1097
[official #1099]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1099
[official #1104]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1104
[official #1106]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1106
[official #1107]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1107
[official #1108]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1108
[official #1109]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1109
[official #1110]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1110
[official #1111]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1111
[official #1112]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1112
[official #1115]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1115
[official #1117]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1117
[official #1119]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1119
[official #1123]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1123
[official #1124]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1124
[official #1125]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1125
[official #1126]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1126
[official #1138]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1138
[official #1143]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1143
[official #1149]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1149
[official #1150]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1150
[official #1152]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1152
[official #1165]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1165
[official #1167]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1167
[official #1168]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1168
[official #1169]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1169
[official #1181]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1181
[official #1182]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1182
[official #1185]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1185
[official #1186]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1186
[official #1187]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1187
[official #1188]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1188
[official #1190]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1190
[official #1191]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1191
[official #1192]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1192
[official #1193]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1193
[official #1194]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1194
[official #1195]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1195
[official #1196]: https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1196
