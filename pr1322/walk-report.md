You were right on both points, and the description was wrong on one. I walked both builds as `Docs/HARNESS_ROUND.md` asks, and the walks showed a fault of this PR, now corrected on the branch.

**The 8 new cases: a fault of this PR, now gone.** Inside the tightest bends the offset of the curve leaves short pieces that lie across the passes that go round the corners (on the field of #1307 with 6 m passes: -19 to -23, 5 to 41 m long). Develop has those pieces as passes, and this PR kept them. AgOpenGPS has no pass there, because it offsets the curve with its extensions on. Now no piece is left over: any pass that a bend takes a point from is made from the lengthened curve, and where nothing of it is left there is no pass.

**Why passes get shorter.** The description said that a pass with no lost end was made as before. It was not so, and it is rewritten. On a wave, the offset takes away points near the end of the curve. Develop then extends the pass along the last points that are left, which still point into the bend, so the 200 m go the wrong way and sometimes cross the field for longer. The pass now goes on along the end of the curve, as AgOpenGPS's does. The far ends of some passes of `I03 slant|Curve wave|3m-r6|hard`:

| Pass | develop | its far end from AgOpenGPS's pass | this PR | its far end from AgOpenGPS's pass |
|---|---:|---:|---:|---:|
| -44 | 249.0 m | 1.4 m | 246.1 m | 0.0 m |
| -40 | 295.8 m | 8.0 m | 279.3 m | 0.0 m |
| -36 | 335.1 m | 11.4 m | 312.5 m | 0.0 m |
| -34 | 336.4 m | 10.1 m | 329.1 m | 0.0 m |
| -30 | 338.8 m | 7.3 m | 343.3 m | 0.0 m |
| -26 | 340.4 m | 4.3 m | 343.1 m | 0.0 m |

All the curves of the corpus, every rig, hard and soft (1,090 setups):

| | develop | this PR | change |
|---|---:|---:|---:|
| metres of pass in the field | 9,500,490 | 9,506,418 | +5,928 (+0.06 %) |
| metres of pass more than half a metre from AgOpenGPS's pass | 26,113 | 0 | -26,113 (-100 %) |
| setups with a pass a metre or more longer or shorter | | 112 of 1,090 | 10.3 % |
| passes a metre or more longer | | 534, by 12,126 m | |
| passes a metre or more shorter | | 355, by 6,144 m | |

AgOpenGPS's pass here is the offset of the curve lengthened by 200 m at both ends. Measured point by point over 24,455 passes, this PR's lie 0.32 m from it at most, and that is at the far end of the 200 m. In one pass of them all (-36 of 3 m on the field of #1307, the innermost one) AgOpenGPS's goes on 1.5 m further.

**The field of #1307, all 40 cases:**

| | develop | the PR as you walked it | now | develop to now |
|---|---:|---:|---:|---:|
| turns made | 670 | 649 | 565 | -105 (-15.7 %) |
| moves by hand | 97 | 115 | 55 | -42 (-43.3 %) |
| metres driven | 113,179 | 128,315 | 126,874 | +13,695 (+12.1 %) |
| metres driven before the first move by hand | 89,577 | 101,011 | 109,692 | +20,115 (+22.5 %) |
| stretches never driven | 24 | 37 | 1 | -23 (-95.8 %) |
| turns that break a rule | 1 | 0 | 0 | -1 (-100 %) |
| turns onto worked ground | 3 | 0 | 0 | -3 (-100 %) |
| app and planner differ, explained by the report | 9 | | 0 | -9 (-100 %) |
| app and planner differ, not explained by the report | 4 | 12 | 6 | +2 (+50 %) |
| turns lost / gained | | | 362 / 257 | |

- **Fewer turns** because the pieces left over are no longer passes, so nothing is turned onto or off them. The share of the passes driven goes from 87.1 % to 88.4 %, and 11 of the 40 cases have no move by hand (7 on develop).
- **The 6 cases still open** all say "End of field reached" in the app where the plain walk goes on to one more pass: `3m-r6|soft|snake` (pass 5), `6m-r6|soft|alt1`, `6m-r6|soft|skip1`, `6m-r6|soft|snake` (pass 2), `6m-r6|hard|normal`, `6m-r6|hard|alt1` (pass 1). Those passes lie wholly in the headland. The walk through the app has a 16 m headland line and the plain walk has none, so for the app no work is left there (#1145). Not one point of those passes is past the headland line: 0 of 38 on pass 5, 0 of 58 on pass 2, 0 of 83 and 0 of 48 on passes 1 and 2. Develop makes the same moves by hand, most of them behind an earlier difference.
- **One case has one more move by hand than develop**: `12m-r8|soft|normal`, 0 to 1. It is from pass -1 to pass 0, "End of field reached", for the same reason: pass 0 is at most 14.7 m from the fence. Develop drove it only on its way back to passes that it had skipped.
- **"The U-turn left pass 3L early: 18 m at its end is not worked"**, in `36m-r10|soft|alt1`, `|skip1` and `|snake`. Pass -3 went from 62.7 to 84.7 m, now to the fence. The turn onto pass -1 leaves it 18 m before its end, and the app says so, as it should. The notice of the same kind for `12m-r8|hard|skip1` is gone, and so are develop's three (`6m-r6|soft|skip1`, `6m-r6|soft|snake`, `21m-r8|soft|normal`).

## Walk report

`-c Release`, develop c446116 against the branch with that develop merged in (852c26ef5). What the branch has after it: a comment, the number in the "Curve too tight" message, one check in a test, and a merge of develop 7edc973 that touches nothing these walks use.

No new rule break with the planner. Every difference is explained below.

### 1. The planner alone, one case in 13 (428 cases)

| | develop | this PR | change |
|---|---:|---:|---:|
| turns made | 25,580 | 25,577 | -3 (-0.01 %) |
| moves by hand | 3,193 | 3,193 | 0 (0 %) |
| metres driven | 3,994,905 | 3,995,932 | +1,027 (+0.03 %) |
| metres driven before the first move by hand | 1,736,399 | 1,732,628 | -3,771 (-0.22 %) |
| stretches never driven | 0 | 0 | 0 |
| turns that break a rule | 0 | 0 | 0 |
| turns lost / gained | | 135 / 132 | |

344 cases are the same to the last figure. 84 differ, all on curves. The turns lost and gained are in 13 of them:

<details><summary>The 13 cases, each turn with why</summary>

Turns are written "-11 onto -10". Lengths are the pass in the field, develop to this PR.

1. `#1307 rounded|12m-r8|hard|normal`, turns 11 to 9, by hand 0 and 0. Lost: -11 onto -10, -10 onto -9, -5 onto -3, -2 onto -4, -4 onto -1. Gained: -5 onto -4, -4 onto -3, -2 onto -1. Why: passes -11 (21 m) and -10 (34 m) were pieces left over and are gone. The passes inside the bends are longer (-8 78 to 117 m, -7 109 to 180, -6 145 to 240, -5 240 to 295), so the walk takes them in order.
2. `#1307 rounded|3m-r6|hard|snake`, turns 46 to 40, by hand 4 to 1. Lost: -45 onto -43, -43 onto -40, -40 onto -38, -38 onto -36, -35 onto -37, -39 onto -41. Why: passes -45 to -37 (8 to 45 m) were pieces left over and are gone.
3. `G01 tip|3m-r6|soft|normal`, turns 153 to 156, by hand 3 to 5. Gained: 83 onto 84, 84 onto 85, 85 onto 86. Why: develop had 6 m of pass 84, 3 m of 85 and nothing past them. They go on to the fence at the tip now (84 to 91: 34, 30, 27, 22, 17, 12, 7 and 2 m). The last ones are too short to land on, so they are reached by hand.
4. `G01 tip|6m-r6|hard|skip1`, turns 75 to 76, by hand 3 to 5. Lost: 40 onto 38. Gained: 40 onto 42, 42 onto 38. Why: the same tip, passes 42 to 45 from 4, 0, 0 and 0 m to 33, 25, 14 and 4 m.
5. `G10 sidebay|3m-r6|hard|snake`, turns 99 to 98, by hand 6 to 7. Lost: -39 onto -41. Why: the passes at the tip are 1.0 to 1.6 m shorter (-43 2.7 to 1.1 m, -42 15.9 to 14.5, -41 29.0 to 27.8, -40 42.2 to 41.2), and the planner finds no room to land on the next one.
6. `G13 tip|3m-r6|hard|skip1`, turns 129 and 129, by hand 13 and 13. Lost: -69 onto -63, -63 onto -61, 62 onto 64, 64 onto 60, -64 onto -66. Gained: -71 onto -61, 63 onto 65, 64 onto 62, 62 onto 60, -63 onto -65. Why: passes -72 to -64 are 0.1 to 0.2 m longer. No turn fitted from -71 and -70 on develop, one does from -71 now, and the order goes on from there.
7. `G22 sidebay|6m-r6|hard|normal`, turns 50 to 49, by hand 4 to 5. Lost: 26 onto 1, -1 onto 27, 27 onto -18. Gained: 26 onto 27, 27 onto 1. Why: pass 27 is 25.8 to 26.0 m, so 26 onto 27 is found at once. Pass -18, at the other side, is then reached by hand.
8. `G23 blob|12m-r8|hard|normal`, turns 31 and 31, by hand 1 to 0. Lost: 15 onto the second piece of 16. Gained: 15 onto 16. Why: pass 16 was in two pieces and is one now (41.1 m in all, 41.0 m).
9. `G25 tip|6m-r6|soft|alt1`, turns 45 and 45, by hand 3 and 3. Lost: -29 onto -25, 18 onto -27. Gained: -28 onto -27, -27 onto -25. Why: the walk starts on the outermost pass, -29, which is 7.4 to 2.3 m (all of develop's 7.4 m ran the wrong way). No turn fits from 2.3 m, so its first move by hand comes at once, not after 4,880 m. This one case is all of the 0.22 % less before the first move by hand.
10. `G26 endbay|3m-r6|hard|skip1`, turns 108 to 109, by hand 7 to 5. Lost 107, gained 108. Why: the outermost pass, -72 (4 m), is gone, so the walk starts one pass over. Skipping one pass, it drives the even passes first, where develop drove the odd ones first: -70 onto -68, -68 onto -66 and so on, in place of -71 onto -65, -65 onto -63 and so on.
11. `G33 neck|12m-r8|hard|alt1`, turns 33 to 34, by hand 1 and 1. Lost: 14 onto -15. Gained: -17 onto -15, -15 onto -16. Why: passes -17 to -14 go on to the fence (10 to 34 m, 40 to 69, 82 to 116, 246 to 286). On the other side 11 to 13 are shorter (281 to 207 m, 242 to 175, 183 to 142), with 158, 125 and 70 m of develop's off AgOpenGPS's pass.
12. `G33 neck|6m-r6|soft|skip1`, turns 68 to 70, by hand 4 to 3. Gained: -36 onto -34, -3 onto -1. Why: passes -36 to -33 go on to the fence (0 to 4 m, 0 to 21, 13 to 37, 28 to 55). Passes 22 to 25 are shorter (284 to 227 m, 282 to 210, 281 to 194, 248 to 178), with 134 to 163 m of develop's off AgOpenGPS's pass.
13. `G35 blob|21m-r8|soft|skip1`, turns 13 to 12, by hand 1 to 2. Lost: 3 onto 5, 4 onto 2, 2 onto 0. Gained: 2 onto 4, 4 onto 0. Why: 4 and 5 are shorter (236 to 227 m, 122 to 98; 48 and 50 m of develop's were off AgOpenGPS's pass) and -8 is longer (70 to 82 m). Both walks drive every stretch.

Moves by hand that changed with no turn lost or gained: `G02 endbay|12m-r8|hard|skip1` 3 to 4 (pass -8 is 41 to 48 m and is now one more to do), `G25 tip|12m-r8|hard|snake` 3 to 2 (34 stretches to 30). In `G19 tip`, `I14 endbay` (2 cases) and `Quinta Torta|Curve` (2 cases) only the metres in the message changed, by 1 or 2 m.

</details>

### 2. The planner through the app's pipeline, one case in 119 (59 cases)

| | develop | this PR | change |
|---|---:|---:|---:|
| turns made | 3,237 | 3,237 | 0 (0 %) |
| moves by hand | 591 | 591 | 0 (0 %) |
| metres driven | 495,846 | 495,575 | -272 (-0.05 %) |
| metres driven before the first move by hand | 393,902 | 393,768 | -134 (-0.03 %) |
| stretches never driven | 49 | 49 | 0 (0 %) |
| turns that break a rule | 11 | 11, the same turns | 0 (0 %) |
| turns onto worked ground | 1 | 1 | 0 (0 %) |
| app and planner differ, explained / not explained | 12 / 18 | 12 / 18 | 0 (0 %) |
| turns lost / gained | | 2 / 2 | |

49 cases are the same to the last figure. The other 10:

<details><summary>The 10 cases</summary>

- `G08 endbay|Curve wave|3m-r6|hard|alt1`, the only one with other turns. Lost: -12 onto -10, 45 onto -11. Gained: 45 onto -10, -10 onto -11. One move by hand from -10 becomes one from -12, "No turn fits" both times. Passes 35 to 37 are longer (208 to 215 m, 204 to 208, 199 to 202) and -32 to -30 shorter (227 to 223, 233 to 229, 242 to 236). The app still differs from the plain walk at the same place, pass 45: the plain walk now turns onto -10, where it turned onto -11.
- `I03 slant|Curve wave|3m-r6|hard|skip1`: 27,392 to 27,168 m driven, the shorter passes of the table above.
- `G13 tip|3m-r6|soft|alt1` (2 m less driven), `G29 blob|6m-r6|hard|skip1` and `I17 endbay|3m-r6|soft|alt1` (11 and 4 m less driven): the same turns.
- `I14 endbay|12m-r8|hard|normal` (-3.2 m), `G19 tip|12m-r8|hard|skip1` (+2.0 m), `Quinta Torta|Curve|36m-r10|soft|skip1` (+0.2 m), `I04 blob|21m-r8|hard|normal` (-0.1 m): the same turns.
- `Quinta Torta|Curve|12m-r8|hard|snake` (-0.3 m): the same turns. One move by hand has another reason: "has only 20 m in the field at this end" is now "No turn fits between here and the next pass".

</details>

### 3. The method before the planner, one case in 119 (59 cases)

| | develop | this PR | change |
|---|---:|---:|---:|
| turns made | 3,496 | 3,554 | +58 (+1.66 %) |
| moves by hand | 1,301 | 1,298 | -3 (-0.23 %) |
| metres driven | 467,033 | 470,544 | +3,511 (+0.75 %) |
| stretches never driven | 179 | 183 | +4 (+2.23 %) |
| turns that break a rule | 246 | 245 | -1 (-0.41 %) |
| turns onto worked ground | 1,166 | 1,221 | +55 (+4.72 %) |
| metres driven again over worked ground | 117,538 | 126,164 | +8,626 (+7.34 %) |
| turns lost / gained | | 144 / 202 | |

49 cases are the same to the last figure. All the turns lost and gained are in two cases:

<details><summary>The two cases, and the rule breaks</summary>

- `G08 endbay|Curve wave|3m-r6|hard|alt1`: turns 104 to 163, lost 18, gained 77, by hand 28 to 24, never driven 6 to 5, onto worked ground 26 to 82. On develop AutoSteer went off twice with "past end of curve", at the ends of passes 35 and 38, which stopped inside the field: the fault of #1307. The turn 35 onto 37 is made now, and the order is another one from there. This method does not know which passes are done. After its last move by hand, its alternate order went to the near side on develop and ended after 6 turns. Now it goes the other way, over passes already worked, across the whole field. Develop does the same in other cases: 1,166 turns onto worked ground in this sample.
- `G13 tip|Curve wave|3m-r6|soft|alt1`: turns 244 to 243, lost 126, gained 125, by hand 19 to 20, never driven 4 to 9, onto worked ground 121 to 120. The passes at the tip are 0.1 to 0.2 m longer. At the first end (-65) develop drove out of the field, and now the turn -65 onto -63 is made. The order then crosses the field the other way round and leaves other passes for the end.
- Rule breaks: `I03 slant|3m-r6|hard|skip1` 15 to 8, `G08 endbay` 3 to 9, `G13 tip` 2 and 2, the rest the same. The 6 more on G08 are bends tighter than the radius (5.0, 4.1 and 2.7 m for 6.0 m set): -4 onto -2, 2 onto 4, 32 onto 34, 3 onto 5, 15 onto 17, 31 onto 30. Those passes are as long as before to 0.2 m. They are turns this method makes on its second time over the passes, and the first three break the same rule on develop too, once.

</details>

### 4. Every turn of the planner, one setup in 13 (134 setups)

| | develop | this PR | change |
|---|---:|---:|---:|
| turns asked for | 91,294 | 91,276 | -18 (-0.02 %) |
| turns made | 78,243 | 78,234 | -9 (-0.01 %) |
| turns lost / gained | | 15 / 6 | |
| of the turns asked for, those at a pass that ends inside the field | 208 | 114 | -94 (-45.2 %) |

The 114 left are all on `G33 neck|Curve bow|3m-r6|hard`, the same on both builds. The field is 450 m long there, and the 200 m extension itself ends before the fence, as AgOpenGPS's does.

<details><summary>Each turn lost and gained, with why</summary>

Lost, 15:

- 7 are no longer asked for, because their pass is gone or its end is another one: `G26 endbay|3m-r6|soft` -69 to -72, `G25 tip|12m-r8|soft` -12 to -15, `G02 endbay|12m-r8|hard` -5 to -7.
- 5 run out of the search's 5,000 poses. Develop found them late in the same search: `G00 slant|3m-r6|soft` 68 onto 65 (after 3,401), `G13 tip|3m-r6|soft` -71 onto -68 (5,000) and -72 onto -70 (4,333), `I03 slant|3m-r6|soft` -64 onto -62 (5,000), `I12 slant|6m-r6|hard` -44 onto -43 (5,000). Their passes are as long as before to 0.2 m: a few centimetres at the end of a pass change the order in which the search looks.
- 3 no longer fit: `G26 endbay|3m-r6|soft` -66, -67 and -68 onto -69, against the track. Pass -69 is 26.8 to 25.5 m, and 16 m of develop's were off AgOpenGPS's pass. The same turns are made at the other end.

Gained, 6: `G22 sidebay|6m-r6|hard` 24 (one end), 25 and 26 (both ends) onto 27 (25.8 to 26.0 m, no turn fitted before), and `G35 blob|6m-r6|hard` 22 onto 20 (out of poses before; 22 is 29.0 to 42.3 m, 20 is 68.5 to 98.3 m).

</details>

### Every pass that is a metre or more shorter

355 passes in 89 setups, 6,144 m. Each of them had a stretch on develop that does not lie on AgOpenGPS's pass, and each lies on it now. In 327 that stretch is more than half a metre off. In the other 28, marked `*`, it is 0.1 to 1.0 m off at the far end, and they lose 45 m in all, 5.2 m at most (`G25 tip|6m-r6|hard` pass 17).

<details><summary>The list</summary>

- `#1307 rounded|Curve rounded corners|12m-r8|hard`: -11: 21 to none; -10: 34 to none
- `#1307 rounded|Curve rounded corners|12m-r8|soft`: -11: 22 to none; -10: 37 to none
- `#1307 rounded|Curve rounded corners|21m-r8|hard`: -6: 26 to none
- `#1307 rounded|Curve rounded corners|21m-r8|soft`: -6: 26 to none
- `#1307 rounded|Curve rounded corners|36m-r10|hard`: -4: 4 to none
- `#1307 rounded|Curve rounded corners|36m-r10|soft`: -4: 4 to none
- `#1307 rounded|Curve rounded corners|3m-r6|hard`: -45: 8 to none; -44: 13 to none; -43: 20 to none; -42: 24 to none; -41: 30 to none; -40: 34 to none; -39: 37 to none; -38: 41 to none; -37: 45 to none; -36: 48 to 14; -35: 52 to 50
- `#1307 rounded|Curve rounded corners|3m-r6|soft`: -45: 8 to none; -44: 13 to none; -43: 20 to none; -42: 24 to none; -41: 30 to none; -40: 34 to none; -39: 37 to none; -38: 41 to none; -37: 45 to none; -36: 48 to 14; -35: 52 to 50
- `#1307 rounded|Curve rounded corners|6m-r6|hard`: -23: 5 to none; -22: 18 to none; -21: 28 to none; -20: 36 to none; -19: 41 to none; -18: 49 to 44
- `#1307 rounded|Curve rounded corners|6m-r6|soft`: -23: 5 to none; -22: 18 to none; -21: 28 to none; -20: 37 to none; -19: 42 to none; -18: 50 to 46
- `G01 tip|Curve wave|12m-r8|hard`: 19: 56 to 54; 20: 41 to 40
- `G01 tip|Curve wave|12m-r8|soft`: 19: 58 to 56; 20: 44 to 42
- `G01 tip|Curve wave|21m-r8|hard`: 11: 32 to 30
- `G01 tip|Curve wave|21m-r8|soft`: 11: 32 to 30
- `G01 tip|Curve wave|3m-r6|hard`: 75: 66.5 to 65.5; 76: 63 to 62; 77: 60 to 58; 78: 57 to 55; 79: 53 to 51; 80: 50 to 48; 81: 46 to 44; 82: 43 to 41; 83: 39 to 37
- `G01 tip|Curve wave|3m-r6|soft`: 75: 66.5 to 65.5; 76: 63 to 62; 77: 60 to 58; 78: 57 to 55; 79: 53 to 51; 80: 50 to 48; 81: 46 to 44; 82: 43 to 41; 83: 39 to 37
- `G01 tip|Curve wave|6m-r6|hard`: 38: 62 to 61; 39: 56 to 54; 40: 48 to 47; 41: 42 to 40
- `G01 tip|Curve wave|6m-r6|soft`: 38: 64 to 62; 39: 57 to 55; 40: 50 to 48; 41: 43 to 41
- `G08 endbay|Curve wave|12m-r8|hard`: -8: 227 to 225
- `G08 endbay|Curve wave|12m-r8|soft`: -8: 236 to 232
- `G08 endbay|Curve wave|3m-r6|hard`: -33: 217 to 216*; -32: 227 to 223; -31: 233 to 229; -30: 242 to 236
- `G08 endbay|Curve wave|3m-r6|soft`: -33: 217 to 216*; -32: 227 to 223; -31: 233 to 229; -30: 242 to 236
- `G08 endbay|Curve wave|6m-r6|hard`: -16: 228 to 225
- `G08 endbay|Curve wave|6m-r6|soft`: -16: 232 to 228
- `G10 sidebay|Curve wave|12m-r8|soft`: -11: 8 to 7*
- `G10 sidebay|Curve wave|21m-r8|hard`: -6: 14 to 13*
- `G10 sidebay|Curve wave|21m-r8|soft`: -6: 15 to 13*
- `G10 sidebay|Curve wave|3m-r6|hard`: -43: 3 to 1*; -42: 16 to 14*; -41: 29 to 28*; -40: 42 to 41*
- `G10 sidebay|Curve wave|3m-r6|soft`: -43: 3 to 1*; -42: 16 to 14*; -41: 29 to 28*; -40: 42 to 41*
- `G10 sidebay|Curve wave|6m-r6|hard`: -21: 21 to 20*
- `G10 sidebay|Curve wave|6m-r6|soft`: -21: 27 to 25*
- `G19 tip|Curve wave|3m-r6|hard`: -41: 50 to 47*
- `G19 tip|Curve wave|3m-r6|soft`: -41: 50 to 47*
- `G25 tip|Curve wave|12m-r8|hard`: -14: 10 to 9; 8: 34 to 30*
- `G25 tip|Curve wave|12m-r8|soft`: -15: 2 to none
- `G25 tip|Curve wave|3m-r6|hard`: -58: 4 to none; -57: 7 to 2; -56: 10 to 7; -55: 12 to 11
- `G25 tip|Curve wave|3m-r6|soft`: -58: 4 to none; -57: 7 to 2; -56: 10 to 7; -55: 12 to 11
- `G25 tip|Curve wave|6m-r6|hard`: -29: 6 to none; -28: 11 to 10; 17: 36 to 31*
- `G25 tip|Curve wave|6m-r6|soft`: -29: 7 to 2; -28: 13 to 11
- `G26 endbay|Curve wave|12m-r8|hard`: -18: 7 to 1
- `G26 endbay|Curve wave|12m-r8|soft`: -18: 14 to 11; -17: 46 to 45
- `G26 endbay|Curve wave|21m-r8|hard`: -10: 16 to 14
- `G26 endbay|Curve wave|21m-r8|soft`: -10: 16 to 14
- `G26 endbay|Curve wave|3m-r6|hard`: -72: 4 to none; -71: 11 to 7; -70: 19 to 17; -69: 27 to 26; -68: 35 to 33; -67: 42.5 to 41.5; -66: 50 to 49
- `G26 endbay|Curve wave|3m-r6|soft`: -72: 4 to none; -71: 11 to 7; -70: 19 to 17; -69: 27 to 26; -68: 35 to 33; -67: 42.5 to 41.5; -66: 50 to 49
- `G26 endbay|Curve wave|6m-r6|hard`: -36: 7 to 1; -35: 22 to 21; -34: 38 to 37; -33: 54 to 53
- `G26 endbay|Curve wave|6m-r6|soft`: -36: 10 to 5; -35: 26 to 24; -34: 41 to 40; -33: 57 to 56
- `G32 endbay|Curve wave|12m-r8|soft`: 15: 240 to 239*
- `G33 neck|Curve wave|12m-r8|hard`: 11: 281 to 207; 12: 242 to 175; 13: 183 to 142; 14: 70 to 62
- `G33 neck|Curve wave|12m-r8|soft`: 11: 281 to 215; 12: 259 to 182; 13: 202 to 150; 14: 137 to 117
- `G33 neck|Curve wave|21m-r8|hard`: 6: 268 to 193; 7: 176 to 135
- `G33 neck|Curve wave|21m-r8|soft`: 6: 268 to 193; 7: 177 to 135
- `G33 neck|Curve wave|36m-r10|hard`: 4: 69 to 66
- `G33 neck|Curve wave|36m-r10|soft`: 4: 71 to 68
- `G33 neck|Curve wave|3m-r6|hard`: 43: 283 to 236; 44: 283 to 228; 45: 281 to 220; 46: 281 to 212; 47: 281 to 204; 48: 281 to 195; 49: 268 to 187; 50: 252 to 179; 51: 245 to 171; 52: 228 to 162; 53: 211 to 154; 54: 202 to 146; 55: 184 to 138; 56: 166 to 130; 57: 147 to 122; 58: 132 to 113; 59: 51 to 45
- `G33 neck|Curve wave|3m-r6|soft`: 43: 283 to 236; 44: 283 to 228; 45: 281 to 220; 46: 281 to 212; 47: 281 to 204; 48: 281 to 195; 49: 268 to 187; 50: 252 to 179; 51: 245 to 171; 52: 228 to 162; 53: 211 to 154; 54: 202 to 146; 55: 184 to 138; 56: 166 to 130; 57: 147 to 122; 58: 132 to 113; 59: 51 to 45
- `G33 neck|Curve wave|6m-r6|hard`: 22: 279 to 224; 23: 282 to 207; 24: 274 to 191; 25: 242 to 174; 26: 217 to 158; 27: 190 to 142; 28: 154 to 125; 29: 72 to 61
- `G33 neck|Curve wave|6m-r6|soft`: 22: 284 to 227; 23: 282 to 210; 24: 281 to 194; 25: 248 to 178; 26: 224 to 161; 27: 198 to 145; 28: 162 to 128; 29: 102 to 85
- `G35 blob|Curve wave|12m-r8|hard`: 6: 276 to 272; 7: 260 to 253; 8: 245 to 228; 9: 159 to 134
- `G35 blob|Curve wave|12m-r8|soft`: 6: 281 to 277; 7: 266 to 258; 8: 253 to 235; 9: 214 to 187
- `G35 blob|Curve wave|21m-r8|hard`: 4: 236 to 227; 5: 122 to 97
- `G35 blob|Curve wave|21m-r8|soft`: 4: 236 to 227; 5: 122 to 98
- `G35 blob|Curve wave|36m-r10|hard`: 2: 219 to 213
- `G35 blob|Curve wave|36m-r10|soft`: 2: 219 to 213
- `G35 blob|Curve wave|3m-r6|hard`: 20: 287 to 286; 25: 282 to 280; 26: 280 to 275; 27: 277 to 270; 28: 274 to 265; 29: 269 to 261; 30: 266 to 256; 31: 261 to 251; 32: 256 to 245; 33: 253 to 239; 34: 255 to 232; 35: 252 to 225; 36: 245 to 218; 37: 224 to 196; 38: 175 to 147
- `G35 blob|Curve wave|3m-r6|soft`: 20: 287 to 286; 25: 282 to 280; 26: 280 to 275; 27: 277 to 270; 28: 274 to 265; 29: 269 to 261; 30: 266 to 256; 31: 261 to 251; 32: 256 to 245; 33: 253 to 239; 34: 255 to 232; 35: 252 to 225; 36: 245 to 218; 37: 224 to 196; 38: 175 to 147
- `G35 blob|Curve wave|6m-r6|hard`: 8: 285 to 284; 12: 284 to 282; 13: 279 to 273; 14: 270 to 263; 15: 263 to 253; 16: 253 to 242; 17: 253 to 228; 18: 230 to 204; 19: 160 to 133
- `G35 blob|Curve wave|6m-r6|soft`: 12: 284 to 282; 13: 281 to 275; 14: 274 to 265; 15: 266 to 256; 16: 257 to 244; 17: 256 to 231; 18: 240 to 213; 19: 170 to 142
- `I01 blob|Curve wave|12m-r8|hard`: 10: 175 to 174; 11: 135 to 133
- `I01 blob|Curve wave|12m-r8|soft`: 10: 186 to 185; 11: 145 to 143; 12: 104 to 102*
- `I01 blob|Curve wave|21m-r8|hard`: 6: 122 to 120
- `I01 blob|Curve wave|21m-r8|soft`: 6: 122 to 120
- `I01 blob|Curve wave|3m-r6|hard`: 42: 182 to 180; 43: 172 to 169; 44: 161 to 159; 45: 151 to 149; 46: 141 to 139; 47: 131 to 129; 48: 121 to 119; 49: 111 to 110; 50: 98 to 97
- `I01 blob|Curve wave|3m-r6|soft`: 42: 182 to 180; 43: 172 to 169; 44: 161 to 159; 45: 151 to 149; 46: 141 to 139; 47: 131 to 129; 48: 121 to 119; 49: 111 to 110; 50: 98 to 97
- `I01 blob|Curve wave|6m-r6|hard`: 21: 176 to 173; 22: 154 to 152; 23: 134 to 132; 24: 114 to 113
- `I01 blob|Curve wave|6m-r6|soft`: 21: 181 to 178; 22: 159 to 157; 23: 139 to 137; 24: 119 to 118; 25: 95 to 94*
- `I02 endbay|Curve wave|3m-r6|hard`: 41: 63 to 51
- `I02 endbay|Curve wave|3m-r6|soft`: 41: 63 to 51
- `I02 endbay|Curve wave|6m-r6|hard`: 20: 82 to 80
- `I03 slant|Curve wave|12m-r8|hard`: -11: 251 to 248; -10: 296 to 281; -9: 332 to 314; 6: 324 to 322*
- `I03 slant|Curve wave|12m-r8|soft`: -11: 266 to 258; -10: 310 to 291; -9: 336 to 324
- `I03 slant|Curve wave|21m-r8|hard`: -6: 268 to 259
- `I03 slant|Curve wave|21m-r8|soft`: -6: 268 to 259
- `I03 slant|Curve wave|3m-r6|hard`: -44: 249 to 246; -43: 261 to 254; -42: 274 to 263; -41: 284 to 271; -40: 296 to 279; -39: 306 to 288; -38: 317 to 296; -37: 326 to 304; -36: 335 to 312; -35: 336 to 321; -34: 336 to 329; 27: 319 to 318*
- `I03 slant|Curve wave|3m-r6|soft`: -44: 249 to 246; -43: 261 to 254; -42: 274 to 263; -41: 284 to 271; -40: 296 to 279; -39: 306 to 288; -38: 317 to 296; -37: 326 to 304; -36: 335 to 312; -35: 336 to 321; -34: 336 to 329; 27: 319 to 318*
- `I03 slant|Curve wave|6m-r6|hard`: -22: 253 to 249; -21: 276 to 266; -20: 299 to 282; -19: 320 to 298; -18: 336 to 315; -17: 337 to 332; 13: 324 to 322*
- `I03 slant|Curve wave|6m-r6|soft`: -22: 260 to 253; -21: 283 to 270; -20: 306 to 286; -19: 326 to 303; -18: 337 to 320; -17: 339 to 336
- `I17 endbay|Curve wave|3m-r6|hard`: -64: 200 to 199*
- `I17 endbay|Curve wave|3m-r6|soft`: -64: 200 to 199*

</details>

---
_Generated by [Claude Code](https://claude.ai/code)_
