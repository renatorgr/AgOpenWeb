# Installing AgOpenWeb

This guide walks you through installing and running AgOpenWeb on **Windows**, **Linux**, and
**mobile** devices.

AgOpenWeb runs as a small background **host** program that does all the guidance work, and shows
its screen as a **web page**. Whatever device you install it on, the host also publishes that same
screen on your local network at:

```
http://<host-ip>:5174
```

So a mini-PC in the cab can run the host while a phone or tablet just opens a browser to its
address — no extra install on the tablet. Every download is **self-contained**: you do *not* need
to install .NET or any other framework first.

> **Where to download:** All files come from this fork's
> [**beta release**](https://github.com/renatorgr/AgOpenWeb/releases/tag/beta) page. Each download
> includes a small `README` listing any prerequisites for that platform.

Pick the platform below.

- [Windows](#windows)
- [Linux](#linux)
- [Mobile (Android / iOS)](#mobile)
- [Updating](#updating)
- [Connecting from a phone or tablet](#connecting-a-tablet-or-phone-over-wi-fi)
- [Troubleshooting](#troubleshooting)

---

## Windows

There are two ways to run AgOpenWeb on Windows. Both come from the **same download**:
`agopenweb-win-x64.zip`.

| Mode | Best for | What you do |
|------|----------|-------------|
| **Desktop window** | Running guidance directly on this PC | Double-click the app |
| **Windows Service** | An always-on in-cab PC that boots straight into guidance | Run the installer once |

**Before you start:** AgOpenWeb needs the **Microsoft Edge WebView2 Runtime**. This is already
installed on Windows 11 and current Windows 10. If it is missing, download the free "Evergreen"
runtime from Microsoft and install it.

### Option A — Desktop window (simplest)

1. Download `agopenweb-win-x64.zip` from the beta release page.
2. Right-click the zip → **Extract All…** to a folder you'll remember (for example `C:\AgOpenWeb`).
3. Open that folder and double-click **`AgOpenWeb.Desktop.exe`**.
4. A full window opens showing the guidance screen. That's it.

The host is now running. Other devices on the same network can reach it at
`http://<this-pc-ip>:5174` (see [Connecting a tablet](#connecting-a-tablet-or-phone-over-wi-fi)).

**Closing it, and switching the PC off** (this version only): closing the window asks what to do. **Exit** saves and closes
AgOpenWeb, and the PC stays on. **Switch Off the Computer** asks once more, then saves, closes and switches the PC off (not
with AutoSteer on or the tractor moving). **Cancel** goes back. With work that could not be saved the PC stays on and says so.

On a tablet or laptop, File / Application Menu › App Settings › *Switch Off When the Power Goes* does it by itself, for a
charger that goes off with the ignition: 10 seconds without power, then a 60 second count on the screen with a **Keep It On**
button. It is off until you turn it on.

### Option B — Windows Service (auto-starts on boot)

Use this when the PC lives in the cab and you want guidance available the moment it powers on,
with no one logged in.

1. Extract `agopenweb-win-x64.zip` as above.
2. In the extracted folder, **right-click `install-service.cmd` → Run as administrator**.
3. The installer registers the service, starts it, and opens the firewall so tablets can connect.

The screen is now available in any browser at `http://localhost:5174` on the PC itself, or
`http://<pc-ip>:5174` from another device.

**To remove the service later**, open an administrator command prompt in the same folder and run:

```
install-service.cmd -Action uninstall
```

---

## Linux

Linux also has two flavors, from **one download**: a desktop launcher (opens a window), and for
advanced users a headless daemon (no window, runs as a system service), installed from a terminal
with a switch. The download is `agopenweb-linux-x64.tar.gz`, or `-arm64` for SBCs and mini-PCs
like the Raspberry Pi or the Uno Q. (A Raspberry Pi with the AOW HAT has a download of its own,
`agopenweb-hat-linux-arm64.tar.gz`, which the HAT's installer puts on the unit.)

### Option A — Desktop launcher (opens a window)

```bash
tar xzf agopenweb-linux-x64.tar.gz
cd agopenweb-linux-x64
./run.sh
```

A window opens with the guidance screen. To add it to your applications menu so you can launch it
like any other app (per-user, no `sudo` needed):

```bash
./install.sh
```

To remove it again: `./install.sh --uninstall`.

**Prerequisites** (install once via your package manager — they are *not* bundled):

```bash
sudo apt-get install libwebkit2gtk-4.1-0 libsoup-3.0-0 libicu-dev libfontconfig1 libgl1
```

### Option B — Headless daemon (auto-starts on boot)

This is the recommended setup for an in-cab mini-PC or SBC: no window, starts automatically at
boot, restarts itself if it ever crashes, and serves the screen to any browser on the network.

The same download, installed with a switch:

```bash
tar xzf agopenweb-linux-x64.tar.gz
cd agopenweb-linux-x64
sudo ./install.sh --service
```

It needs none of the launcher's prerequisites (no WebKit); the installer fetches the few
libraries the service does need. The installer puts the app to `/opt/agopenweb`, creates a dedicated `agopenweb` user, installs
a `systemd` service, and starts it. From then on it comes up on every boot.

Open a browser (on the box or another device) to `http://<host-ip>:5174`.

**Managing the daemon:**

```bash
systemctl status agopenweb       # is it running?
journalctl -u agopenweb -f       # watch the live log
systemctl restart agopenweb      # restart it
sudo ./uninstall-service.sh          # remove it (keeps your field data)
sudo ./uninstall-service.sh --purge  # remove it AND all field data
```

Your field data, vehicle profiles, and settings live in `/home/agopenweb/AgOpenWeb/` and are
preserved across updates (unless you `--purge`).

---

## Mobile

### Android

AgOpenWeb runs entirely on the tablet — host and screen together — as an all-in-one app.

1. Download `agopenweb-android.apk` from the beta release page to the tablet.
2. Open it. Android will ask you to allow installing apps from this source — approve it (this is
   normal for apps installed outside the Play Store, known as *sideloading*).
3. Launch **AgOpenWeb**. The guidance screen fills the display.
4. On first launch, allow the **notification** permission — Android requires a persistent
   notification while the host runs in the background.

Requirements: **Android 6.0 or newer**. The app keeps running when backgrounded (so connected
cab devices stay live); to fully stop it, force-stop the app from Android settings.

**Opening by itself when the tablet is switched on** (this version only, off until you turn it on): File / Application
Menu › App Settings › *Start with the Tablet*. From Android 10 the tablet then asks you to let AgOpenWeb (fork)
*display over other apps*; without it Android does not let an app open by itself. If that switch is greyed out, which
happens from Android 15 with an app installed from a browser or a file manager, open Android's Settings › Apps ›
AgOpenWeb (fork) › ⋮ › *Allow restricted settings* and try again. AgOpenWeb opens soon after Android's home screen does,
or once you unlock a tablet that has a PIN or a pattern, and shows *Starting AgOpenWeb (fork)…* until it is ready.
Switching the tablet itself on when the charger gets power is up to the tablet: not every maker offers it.

Because the tablet is also the host, other devices on the same Wi-Fi can connect to it at
`http://<tablet-ip>:5174`.

### iOS / iPadOS

Like Android, iOS runs all-in-one on the device — host and screen together. iOS builds are
distributed through Apple's **App Store / TestFlight** (rather than sideloading).

1. Install AgOpenWeb from the App Store, or accept a **TestFlight** invite for a beta build and
   install it from the TestFlight app.
2. Launch **AgOpenWeb**. The guidance screen fills the display.

iOS does not allow true background daemons, so keep the app in the foreground while guiding (use
**Guided Access** to keep it pinned). Because the device is also the host, other devices on the
same Wi-Fi can connect to it at `http://<device-ip>:5174`.

> Any iPhone or iPad can also be used purely **as a client** to a host running elsewhere — just
> open Safari and go to `http://<host-ip>:5174`, no install needed.

---

## Updating

**File / Application Menu › Help › Check for Updates** asks GitHub whether there is a newer beta than the one you are
running. It needs internet, asks only when you press it, and installs nothing by itself. Your fields, jobs, profiles and
settings are kept apart from the program, so an update leaves them as they are.

- **Android:** press **Download**, open the downloaded `agopenweb-android.apk` and tap **Update**.
- **Windows, desktop window:** press **Download**, close AgOpenWeb, then extract `agopenweb-win-x64.zip` over the folder it
  runs from and start it again.
- **Windows, service:** in the program's folder, from an administrator command prompt, run
  `install-service.cmd -Action stop`, extract the zip over the folder, then run `install-service.cmd -Action start`.
- **Linux and macOS:** press **Beta Page**, take the file for your computer and install it as the first time.

On a phone or tablet that only shows another device's AgOpenWeb there is nothing to install: update the device it runs
on, then reload the page.

---

## Connecting a tablet or phone over Wi-Fi

Any running host — Windows, Linux, or Android — publishes the guidance screen on the local network.
To use a separate phone or tablet as the in-cab display:

1. Make sure the device is on the **same Wi-Fi network** as the host.
2. Find the host's IP address:
   - **Windows:** open Command Prompt, run `ipconfig`, look for the IPv4 address.
   - **Linux:** run `ip addr` (or `hostname -I`).
   - **Android:** Settings → About → Status → IP address.
3. On the phone/tablet, open a web browser and go to `http://<host-ip>:5174`
   (for example `http://192.168.1.50:5174`).

The same host serves every connected device at once, so the cab PC and a tablet can show the
screen simultaneously.

Wi-Fi is for the screen only. The steer, GPS and machine modules must reach the host by Ethernet
cable, as with AgOpenGPS: see [Why the modules need a cable](MODULE_LINK.md).

---

## Moving from AgOpenGPS

AgOpenGPS can stay installed: AgOpenWeb never changes its folder.

**In the app** (this fork): File / Application Menu › **Import from AgOpenGPS**. It finds `Documents/AgOpenGPS` on the
computer AgOpenWeb runs on, or reads another folder you type, and lists the vehicles, tools, NTRIP caster and fields in
it. Tick what you want and press Import; the list after it says what came in. On an Android tablet, or with AgOpenGPS on
another computer, make a `.zip` of its `AgOpenGPS` folder, copy it to the device and choose it there: one AgOpenGPS folder
in a `.zip`, not two. Nothing you have in AgOpenWeb is written over: a name it already has comes in beside it as
"name (AOG)", only if you tick it. Then choose the vehicle and the tool in Vehicle & Tool and check their measures, the
side the antenna is on above all, before you steer. It is not read while AutoSteer is on.

The first time AgOpenWeb is opened, with no field and no vehicle or tool of yours in it yet, and `Documents/AgOpenGPS` on
that computer, this list opens by itself, once, as soon as no other panel is open, the tractor stands still and AutoSteer
is off. Nothing comes in until you press Import; closed, it stays in the File / Application Menu.

Either way, the units (metric or imperial), the language, the screen's look, hotkeys and tram lines drawn do not come
over: set the units in App Settings. Run only one of the two programs at a time, as both talk to the modules on the same
network ports.

**By hand**, copying the folders:

1. Close AgOpenWeb.
2. Copy these folders from `Documents/AgOpenGPS` into AgOpenWeb's data folder (`Documents/AgOpenWeb`,
   or `/home/agopenweb/AgOpenWeb/` for the Linux daemon): `Fields`, and from AgOpenGPS 6.8.2 on
   `VehicleProfiles`, `ToolProfiles`, `Environment` and `AgIO`.
3. Start AgOpenWeb. Each tractor becomes a vehicle profile (with its steer, roll and GPS settings),
   each implement a tool profile (with its sections, switches, relay pins and hydraulic lift, and
   the U-turn and tram settings), and AgIO's NTRIP caster an NTRIP profile with its login. A field
   is converted the first time it is opened.
4. Check the pair in use (Vehicle and Tool). AgOpenWeb takes the tractor and the implement whose
   files were saved last. AgOpenGPS keeps its own choice in the Windows registry, which a copy
   does not bring, and a copy that does not keep the files' dates can make another pair the
   newest.

The copied files are deleted from AgOpenWeb's folder once converted, so a profile you delete later
does not come back. A profile AgOpenWeb already has by the same name is left as it is.

The NTRIP profile is the default, and connects by itself, only if NTRIP was switched on in AgIO.
The caster AgIO starts with (`NTRIP.itsware.net`, mount `SCSC`, never set up) is not imported.

---

## Troubleshooting

**The screen doesn't open on Windows.** Make sure the **WebView2 Runtime** is installed (it ships
with Windows 11). Download the free Evergreen runtime from Microsoft if needed.

**The window won't start on Linux.** You're most likely missing a prerequisite. Re-run the
`apt-get install` line in the Linux section — `libicu-dev` in particular is required for the host
to start at all.

**A tablet can't reach `http://<host-ip>:5174`.** Confirm both devices are on the same network,
double-check the IP address, and make sure the host PC's firewall allows inbound connections on
port **5174**. (The Windows Service installer opens this automatically; the desktop window mode may
prompt you to allow it on first run.)

**Android blocks the install.** Sideloading requires you to allow "install unknown apps" for
whatever app you opened the APK from (your browser or file manager). Grant it, then re-open the
APK.
