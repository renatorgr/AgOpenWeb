# GPS receivers

How a receiver's position reaches AgOpenWeb, what the app decodes, and how to set a
receiver up. The design and its reasons are in `Plans/GPS_RECEIVER_SENTENCES_PLAN.md`.

## One transport: UDP

The app does not open serial ports on any head. A receiver either has a network port of
its own (Bynav T1-FD, Septentrio mosaic, UB9A0) or sits behind a serial-to-Ethernet
bridge: the AiO board (building `$PANDA` / `$PAOGI`, or in passthrough), a Teensy or ESP32
doing nothing but serial-to-UDP, or the HAT daemon. The app side is the same for all of
them.

The app listens on these UDP ports:

| Port | Use |
|---|---|
| 9999 | The module port: everything an AiO board sends, and a receiver with its own network port |
| 2211 | GPS1 (Ace's convention), for a bridge that keeps two receivers apart |
| 2222 | GPS2 |
| 9990 | Fork only, when switched on: a GPS on a trailed implement ([below](#a-gps-on-a-trailed-implement-fork-only)); steers only by moving the line a little, and places the sections where it really is, each when its option is on |
| 2233 | Fork only, and only while the positions come from another address than this computer's: the corrections a steer module's radio hears, which it shares with the other boards, read for the distance to the base (nothing is sent on) |

The System Data card (Network IO → GPS → More) names the source as `address · port`.

### Bridge contract

For HAT, Teensy and ESP32 firmware that forwards a receiver's serial output:

1. **Receiver → app.** Send to UDP 9999 (or 2211 / 2222) on the app's subnet, broadcast or
   unicast. Each datagram holds one or more **whole** lines, `$…*hh\r\n` (or a `#…*crc`
   log), never a partial line. Preferred: one line per datagram, sent as soon as the line is
   complete, which is what the AiO passthrough does.
2. **App → receiver.** Listen on UDP 2233 and write every datagram's bytes to the receiver's
   serial port unchanged. These are the RTCM corrections: datagrams of at most 512 bytes,
   at least 10 ms apart (`Plans/RTCM_FORWARDING_PLAN.md`), so a 1 KB buffer and a
   460800 baud link are enough.

A bridge that batches an epoch's burst into one datagram is fine. A bridge that cuts a line
across two datagrams is tolerated (the app joins the pieces) but it is a bug in the bridge;
the card's "Lines joined" counter points at it.

## What the app decodes

Every accepted sentence or sentence set yields one fix per receiver epoch. The app only
decides *when* a fix is used, never *what* is in it: nothing is paired across sentences
from different devices on the host (that is AgIO's GGA + IMU-PGN problem, which no
non-real-time host can do deterministically).

| Family | Sentences | From | Heading | Roll | HDOP / age |
|---|---|---|---|---|---|
| AiO | `$PANDA` (single antenna + IMU), `$PAOGI` (dual antenna) | AiO board, Ace Nav | IMU, or dual antenna | IMU, or antenna baseline | yes |
| KSXT | `$KSXT` | Bynav T1-FD, Unicore UM982 (direct or via passthrough) | dual antenna | baseline pitch, when fixed | no: both read "—" |
| Standard set | `GGA` or `GNS`, plus `VTG`, `HPR`, `HDT`, `THS` in any combination | UM982, Septentrio, F9P via a bridge | `HPR`/`HDT`/`THS` from the receiver (`GP`, `GN`…); from an IMU talker (`IN`, `HE`) it is the IMU heading | `HPR` pitch, when fixed | from `GGA`/`GNS` |
| INSPVAX | `#INSPVAXA`, `#INSPVAA` (long header) or `%INSPVAXSA`, `%INSPVASA` (short header) | Unicore UM981 (RTK + INS, single antenna) via a bridge | the INS azimuth | the INS roll | no: both read "—" |

### The standard set: epochs

A receiver printing `GGA`+`VTG`+`HPR` spreads one fix over three sentences. The app groups
them by the receiver's epoch: sentences carrying a UTC (`GGA`, `GNS`, `HPR`) belong to the
epoch with that UTC; sentences without one (`VTG`, `HDT`, `THS`) attach to the open epoch.

- **Warm-up.** For the first three epochs the fix is emitted when the next epoch starts
  (one epoch of lag), while the app learns which sentences the receiver prints per epoch.
- **Learned.** From then on the fix is emitted the moment the last sentence of the set
  arrives: no timer, no lag. The status bar shows the family as the receiver prints it,
  e.g. `GGA+VTG+HPR`.
- **A lost sentence.** If a member never comes, the next epoch's start closes the epoch
  with that member absent: heading invalid, roll 0, speed 0 for that fix (never a value
  carried over from the previous epoch). The card counts it under "Incomplete epochs".
- **Reconfigured.** If the receiver's set changes, it is relearned after three alike epochs.

`VTG`'s true track is only used through the fix-to-fix heading, like a single-antenna
`$PANDA` without an IMU. `HPR`'s pitch is the vehicle's roll with the antennas across the
cab (the AgOpenGPS convention); it is taken only when the heading solution is RTK fixed.

### INSPVAX

The UM981 fuses GNSS and its own IMU and prints one `#INSPVAXA` per epoch: position,
velocity, roll, pitch and azimuth. The app takes it as one fix: azimuth as the heading (no
IMU fusion on the host), speed from the north and east velocities, roll and pitch from the
INS. The fix quality follows the position type (`INS_RTKFIXED` 4, `INS_RTKFLOAT` 5,
`INS_PSRDIFF` 2, `INS_PSRSP` 1), and is none while the INS status is `INS_INACTIVE`. The
frame's CRC-32 is checked; a mismatch counts as a bad checksum.

### What the System Data card shows

| Row | Meaning |
|---|---|
| GPS rate | Fixes per second |
| Missed sentences | Fixes that did not come, judged from the learned rate |
| Not accepted | Lines the parser refused, with how many failed the checksum (a corrupted or mis-split line: look at the bridge) and how many are sentences this build does not decode (look at the receiver's output set) |
| Lines joined | Lines a bridge cut across datagrams and the app joined |
| Bytes dropped | Bytes in GPS text that belonged to no line |
| Incomplete epochs | Standard-set epochs closed with a learned member missing |
| Source | The sender's address and the port |

## When RTK is lost (fork only)

When a receiver leaves RTK fixed (the corrections stopped, or it lost the fix under trees), its
position steps half a metre to two metres sideways at once, and AutoSteer used to pull the tractor
across to it. With *Hold the line when RTK is lost* (Vehicle › GPS › RTK; on by default, saved with
the vehicle) the step is measured against where the tractor would be from its own travel (the last
two fixes, per epoch of the receiver) and taken out of the position (`RtkLossHold`, in
`GpsPipelineService` before the heading fusion), so the tractor stays on its pass. Each further change
of fix quality while held (float to DGPS) is taken out the same way; a position that wanders with no
change of quality is followed. The receiver's own error grows with the minutes, so the hold lasts
3 minutes at most (then the RTK lost sound, if the alarm is on); then, and when RTK fixed is back (its
own step taken out too, so no jump either way), the offset goes to 0 at 5 cm/s. The operator is told
each time in a message, and the fix label says how far the position is held. Steps over 5 m and
fixes more than 1 s apart are followed, not held; the simulator is never held.

## Forwards or reverse at the start, one antenna (fork only)

With one antenna the heading comes from the way the antenna moves, so the first movement after a start
is taken as forwards. Backed out of the shed first, the tractor is drawn the wrong way round, with
forwards and reverse swapped, until it is tapped on the map (Reset Direction). An IMU does not help:
a BNO085 and a TM171 start their heading from a new zero at every power-up. With Fork Extras ›
*Forwards or reverse known at the start (one antenna)* on (it is by definition) the app puts it right
three ways (`StartDirectionService`), with no change to the firmware:

1. **The heading kept where the tractor was parked.** Once the tractor has stood for 2 seconds with a
   heading the app trusts, the place and the heading are written to `ParkedHeading.json` in the data
   folder. At the next start, standing on the same spot (within 1 m with RTK fixed both times, 3 m
   otherwise), that heading is used at once, and a message says so as the tractor moves off. The file
   is deleted as soon as the tractor leaves the spot, so an old heading is never used somewhere else.
   The same happens after the key was turned off and on with the tablet left running.
2. **The first bend.** Going forwards the tractor turns to the side its wheels are turned to; in
   reverse it turns the other way. With the wheels 10° or more to one side and the tractor turned 20°,
   the app knows which it is, and turns the heading round if it was wrong. Only the side of the wheel
   angle counts, not its exact value. It needs the steer module's wheel angle (PGN 253) and *Invert
   WAS* set right.
3. **Travel.** Nobody backs up 100 m at over 7 km/h. A heading that reads as reversing all that way
   is turned round, and one that reads as forwards all that way is trusted from then on.

A heading is turned round only while AutoSteer is off: found wrong with AutoSteer on, the app says so
and waits until it is switched off. Nothing changes with reverse detection off or on the simulator,
nor with Dual GPS on while the receiver gives the heading between its antennas (below).

What it cannot know: a tractor moved with the app off and parked back on the same spot the other way
round starts the wrong way round, until the first bend, 100 m of driving or a tap on the tractor.

**Two antennas.** With Dual GPS on and the receiver giving the heading between its antennas, that
heading is used at every fix and reverse is read from the first 25 cm: none of the above acts. When
that heading stops coming (the receiver still starting up, trees over one antenna, the second
antenna's cable), the app works as with one antenna:

- The antennas' last heading goes on, when the fix without it comes within 2 seconds of one that had
  it: backing at that moment, the tractor stays the right way round. (The single-antenna heading was
  started from nothing there, the first movement taken as forwards.) This needs no Fork Extra.
- A two-antenna tractor keeps its heading where it parks too, so a start with the tractor backing out
  before the receiver gives its heading uses the heading kept.
- With Dual GPS left on and the second antenna unplugged, the first bend and the 100 m act as with
  one antenna.

`ParkedHeading.json`:

```json
{
  "format": "agopenweb-parked-heading",
  "version": 1,
  "latitude": 38.5712345,
  "longitude": -7.9123456,
  "headingDeg": 271.4,
  "knownBy": "Travel",
  "fixQuality": 4,
  "vehicle": "Maxxum",
  "savedUtc": "2026-12-23T08:15:02Z"
}
```

## A GPS on a trailed implement (fork only)

The app **models** a trailed implement: it follows the tractor's drawbar pin and never slides sideways. On a slope a
trailed drill slides downhill, and the model cannot know. A second GPS on the implement shows where it really is.

**What it does, and does not.** With Network IO › *Implement GPS* on, the app listens on **UDP 9990**, draws the real
implement beside the model's (a dashed magenta line where it works, its centre line to the pin, a dot for the antenna)
and writes every fix to a file. It changes nothing else: sections, coverage and turns still use the model. Three things
more only when asked: the board's WORK input as the work switch, the tractor's line moved so the implement works on the
pass, and the sections and the painted area placed where the implement really is (all below).

**The sender.** An AiO board on the implement, on the tractor's network cable, set to *Settings › Module role ›
Implement* (renatorgr/Boards, firmware README "Implement mode"): one `$PANDA` (F9P / X20P) or `$PAOGI` (UM982, dual F9P)
per fix to UDP 9990, nothing to 9999. Anything else that sends those sentences there works too; a sentence with a wrong
checksum, or of another kind, is counted as refused. For its receiver to get RTK corrections, turn on Network IO ›
*Broadcast corrections*.

**One board only.** The sentences carry no signature (nothing in this protocol does), so the app cannot tell a board
from anything else on the tractor's network that sends them. It follows **one sender at a time**: the first it hears,
until that one is silent for 5 s. A second one (another board left in the Implement role) is not used, and Network IO
says so with its address. The same position arriving twice is taken once, and positions above 50 Hz are not taken.
If another program already has the port, the app says so and tries again every 5 s.

**The measures** (Network IO › Implement GPS):

| Setting | What |
|---|---|
| Antenna height (m) | The position antenna over the ground |
| Antenna right of centre (m) | How far right of the implement's centre line it is; left is a minus. A dual's first antenna is on the right |
| Invert roll | When the roll shown is to the wrong side on a slope |
| Zero roll | Press on level ground: the roll read then is "level". Off while the tractor moves |
| Zero by turning round… | No level ground: opens its own card. Lift the implement, stand still and press; turn it round on the same spot (180 ± 5°, its centre line within 0.15 m across and 5 m along: the card shows the turn and the spot as you make them, green when they are taken) and press again. Each way is 10 s of roll, RTK fixed, with the dual's heading ($PAOGI) and standing still, no gap over 2 s; the zero is the mean of the two ways (the board's mounting error reads the same both ways, the ground's roll the other way round), and the message says how much the ground tilts there |

The pin and the working centre are the tool's own (Vehicle › Hitch, Tool › Hitch): only a **trailing** tool is solved.

**How the place is worked out.** Each implement fix is put beside the tractor's fix of the same receiver time (both
receivers send on the GNSS second; it waits up to 0.5 s for it, else the nearest one is used and said). The implement
is **not drawn** when that cannot be trusted: its receiver has no fix, or the tractor's fix of that instant is missing
and the nearest is more than 0.3 s away (the tractor's GPS silent). Network IO says which; the fix is still written. A trailed
implement's centre line runs through the pin, so its heading is from the antenna to the pin, once the antenna's height
through the roll and its place on the implement are taken out. Its working centre is the model's distance behind the
pin along that heading. Shown: that centre against the model's, across (+ right) and along, and the heading difference.

**The file.** `<data folder>/ImplementGps/ImplementGps_yyyy-MM-dd.csv`, one row per fix, numbers with a point. It holds
what the implement's GPS sent (`impl_*`: time, fix, position, roll as sent and as used), what was worked out
(`antenna_*`, `centre_*`, `work_*`, `across_cm`, `along_cm`, `heading_diff`), the model's implement (`model_*`), the
tractor (`pin_*`, `pivot_*`, heading, speed, roll, steer angle, `xte_cm`, AutoSteer, the pass), whether the two fixes
were of the same instant (`paired`, `time_diff_s`), the measures used, so it can be worked out again with others, the
tractor's own fix (`tractor_fix`, and `tractor_rtk_hold_m`: how far its position was held when RTK was lost) and, on a
row with nothing worked out, why (`no_pose`: `no_fix`, `not_rtk`, `no_tractor_fix`, `tractor_fix_missing`, `no_plane`,
`not_trailing`, `antenna_on_pin`). The implement is worked out and drawn only with its receiver on RTK (fixed, or float
drawn pale): plain GPS or DGPS is metres out, and its row says `not_rtk`. `steer_angle` is the angle AutoSteer asks for;
the last column, `wheel_angle`, is the front wheels' angle as the steer module's sensor read it (degrees, + right, at most
0.5 s old), empty with none heard and in the simulator. Every position heard gets a row; one that could not be written is counted, and
Network IO shows the count. It grows by about 10 MB an hour while the implement's GPS sends, and the app never deletes
these files: turn the setting off when the measuring is done, and delete the old ones by hand. A day's file stops at
512 MB (two days without a stop), and Network IO says so.

**In work or lifted: the board's WORK input.** A trailed drill does not follow the tractor the same way in work (its
wheels off the ground, the discs holding it sideways) and lifted (rolling on its wheels). A sensor on the implement,
wired to the WORK input of the implement's own board (AmpSeal pin 9; an NPN, normally open proximity sensor or a switch
to ground: the firmware README has the wiring), tells which, and the board sends it with each position as one more
field at the end of the sentence: `W1` closed to ground, `W0` open. Network IO shows it and the file has it
(`impl_work_input`: 1, 0, or empty from a board whose firmware does not send it). The board sends its sentences with
no position in them too (no antenna on a bench, the sky lost under trees): nothing is drawn or written then, and the
WORK input is read all the same, so Network IO says *Heard, with no position* with the input under it.

*Its WORK input is the work switch* (Network IO › Implement GPS, off by default) puts that input in the place of the
tractor module's work switch: **Tool › Switches › Work switch** then acts on it (on or off, *Active low (closed)* or
*Active high (open)*, the Auto or the manual sections), so the sections go on when the implement goes into work and off
when it is lifted. While it is on, the tractor module's own work switch is not used. As with any work switch, the app
acts when the input **changes**: the section buttons stay the operator's in between. An input that is not known is
never "in work": with the board silent for 2 s (its power, its cable) or a firmware that does not send the input, it
reads as lifted, the sections go off, and the operator is told once; they come back on when the board is heard in work
again, or by hand. The implement's receiver losing its position is not the board silent: its sentences still come,
and the sections stay with the input (they are placed by the tractor's GPS, not the implement's). Like the tractor
module's switch, it is taken from the network as it comes: with the option on, whatever sends its sentences to UDP
9990 first can switch the sections.

**The line moved so the implement stays on it.** *Move the line so the implement stays on it* (Network IO › Implement
GPS, off by default) moves the tractor's line the other way to the implement's slip, so a drill that slides downhill
works on the pass. The slip is the real implement against the model's (`across_cm`), averaged over the last 10 m
driven; the line moves at most 20 cm either way, at most 2 cm for each metre driven and never more than 2 cm in one
fix, so it never jerks the wheels and nothing moves while the tractor stands. It is measured only when it can be trusted: both receivers RTK fixed, their two
fixes of the same instant, the tractor faster than 2 km/h, the implement nearly behind the tractor, and the implement
**in work by its board's WORK input** (as *Tool › Switches › Work switch* reads it, whether the input is the work switch
or not): without a sensor on the WORK input nothing is corrected. A measure older than the last 10 m driven no longer
counts. Each pass starts again from 0 (driven back, the slip is on the other side): on another pass the shift is dropped
at once (the steering moves the line only of the pass the shift was measured on), and a measure taken on the last pass is
not used on the new one.

*The first metres of a pass.* Out of a U-turn the implement is still swinging in behind the tractor, and that is no slip:
taken for one, it moved the line the wrong way for some 20 m (24 December 2026, a slope test). So no slip is taken in the
first 15 m of a pass, nor in the 15 m after the implement last stood more than 10° off the tractor's heading (the end of
a turn, a tight bend). There the slip comes from the tractor's roll: from every slip measured, the app learns how far
the implement slides for each degree the tractor leans, and tells it from the roll until the slip is measured again. It
needs 50 m measured first, so the day's first passes start with the line on the pass. It is learned with the option off
too, fades over about 2 km measured, is not saved, and is forgotten with another tool or when a measure behind it is
changed (the antenna's place, a roll zero, the drawbar). A tractor with no roll sensor uses the mean slip.

In a U-turn and on a way driven onto the line the line goes back to its pass (a way only offered changes nothing). With no
measure for 10 m (RTK lost on one receiver, the implement lifted) the line goes back to its pass at the same rate, and
so it does when *Implement GPS* is switched off. Another tool that is not trailing forgets the shift, and so does
another tool profile, trailed too: each implement starts from its own measures. The pass, the map and the U-turns are not moved: only the line steered. The option can be switched with
AutoSteer on: the line eases across. Network IO says how far the line is moved now, and the file has two more columns,
`line_would_cm` (how far it would be moved, with the option off too, so a day's work shows what it would have done) and
`line_shift_cm` (how far it was moved), then `line_steer` (1 when the option was on for that row, 0 when off; the app's log says when it was switched, so a test with it off and then on needs no notes) and `slip_by_roll_cm`: the slip the tractor's roll told then, + right of the way driven, empty until enough is learned. The coverage follows the model unless the next option is on. Before using it,
check the measures:
with the implement on flat ground and driven straight both ways, Network IO should read about 0 across; a constant
reading there is a measure to put right (*Antenna right of centre*, *Zero roll*, Tool › Offset), not a slope.

**Sections and painting where it really is.** *Sections and painting where it really is* (Network IO › Implement GPS,
off by default) switches the sections and paints the area where the implement's own GPS puts it, not where the model
puts it: the model's working line turned about the drawbar pin by the angle between the real implement and the model.
It follows the implement's GPS only while both receivers are RTK fixed at the same instant and the implement is within
15° of the model; without that for 1 s it goes back to the model's place. It moves at most 3° for each metre driven, so
starting, stopping and every change leave no step in the painted area, and nothing moves while the tractor stands
(under 0.2 m/s, so a receiver's noise moves nothing).
The steering, the U-turns, the map's implement and the line are not moved. Network IO says whether the sections follow
the implement's GPS and how far right or left of the model that puts them (the tool's side offset counted). Check the measures first, as for the line
above: a wrong *Antenna right of centre* or roll zero moves the painted area by as much.

A day's file begun by a build with other columns is left as it is: the rows go to `ImplementGps_yyyy-MM-dd_2.csv`.

## Setting up a receiver

### Bynav T1-FD / Unicore UM982, dual antenna

Reviewed against the Unicore N4 reference manual R1.4 on a T1-FD (2026-10-09):

```
CONFIG HEADING FIXLENGTH
CONFIG HEADING LENGTH 160 20     # baseline in cm, then the tolerance in cm; measure it
CONFIG HEADING OFFSET 90         # antennas across the cab: the receiver applies this itself
CONFIG RTK TIMEOUT 60            # the only stale-corrections guard on $KSXT, which has no age field
KSXT 0.1                         # one sentence per epoch, or:
GPGGA 0.1
GPVTG 0.1
GPHPR 0.1
```

With `HEADING OFFSET` set on the receiver, the app's Dual Heading Offset stays 0. The
receiver's `SMOOTH` settings do their own filtering; the app adds none.

`RTK TIMEOUT` is also how long the receiver keeps RTK fixed on the last corrections when they
stop (a valley with no mobile network): a few minutes takes a tractor through a short gap with
no step at all, the accuracy fading slowly; past it, the receiver falls to a plain fix.

The app holds the dual heading against the way the antenna moves (`GpsHeadingFusionService`,
every 2 m above 2 km/h). An offset 90° out (antennas across the cab with neither offset
set) reads as a tractor driving sideways: AutoSteer won't engage and, if engaged, stops with
the reason. One 180° out (both offsets set, or the antennas swapped) reads as reversing while
the tractor drives forward: AutoSteer won't engage while the dual antenna reads reversing.

### Unicore UM981, single antenna with INS

```
INSPVAXA 0.1
```

Through the AiO passthrough or any bridge; the `#` frame passes unchanged.

### A receiver on a USB or serial port, no board

`Tools/serial-to-udp.py` is the reference bridge: it reads the port, sends each whole line
as one datagram to the app's GPS port, and writes what arrives on 2233 back to the port.
With the app on the same machine:

```
pip install pyserial
Tools/serial-to-udp.py /dev/tty.usbserial-1420 --baud 115200
```

Add `--to 192.168.5.255:9999` when the app runs on another host. `Tools/nmea-capture.py`
beside it records what the receiver prints, which is what a bug report or a new receiver
family needs.

### An AiO board

Nothing to set up: the board builds `$PANDA` (with its IMU) or `$PAOGI` (dual antenna) and
sends one per epoch to 9999. With "GPS-UDP passthrough" on, the board forwards the
receiver's own sentences instead, and the app decodes those as above.

## Captures and replay

`Tools/nmea-capture.py` records what arrives on the GPS ports, one datagram per line with
its arrival time, which is what a bug report or a new receiver family needs.
`Tools/nmea-replay.py` sends a capture back onto the network, each datagram at the moment
it arrived in the original, so the app sees the reporter's stream with its chunking and
gaps intact. The test fixtures are captures in the same format:

```
Tools/nmea-replay.py Tests/AgOpenWeb.Services.Tests/Fixtures/nmea/um982-gga-vtg-hpr.txt --loop
```

`--to host:port` aims it at another host, `--speed 4` runs it faster, `--speed 0` sends
without pauses. The Source row shows the replaying machine, and the age column shows the
capture's correction ages, not today's.

A receiver family is supported from a capture, not from its manual alone: the manual gives
the field table, the capture gives the output order, the chunking, the empty-field habits
and what the receiver prints without a fix. Families with no capture yet wait for one.
