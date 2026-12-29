// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading;
using AgOpenWeb.Services.Interfaces;
using Microsoft.Extensions.Logging;

namespace AgOpenWeb.Desktop.Services;

/// <summary>
/// The screen's brightness on Windows (Screen &amp; Alerts › Screen Brightness, <c>ScreenBrightnessService</c>, #731).
/// Nothing on macOS and Linux: nothing set.
/// <list type="bullet">
/// <item>The brightness: WMI's <c>WmiMonitorBrightness</c> / <c>WmiSetBrightness</c> in <c>root\wmi</c>, as AgOpenGPS's
/// <c>CWindowsSettingsBrightnessController</c>: the built-in screen of a tablet or laptop; an external monitor does not
/// answer, and the brightness can't be set.</item>
/// <item>Windows' own automatic brightness ("change brightness automatically when lighting changes"): the power plan's
/// adaptive brightness, read for the battery or the charger as in use now; only read, never changed.</item>
/// </list>
/// <para><b>Thread.</b> All of it runs on a thread of its own, which sets what was asked last and reads the rest again every
/// <see cref="CheckMs"/>. What it found is in volatile fields any thread may read; <see cref="SetBrightness"/> only puts the
/// percent down and wakes it.</para>
/// </summary>
public sealed class DesktopScreenLight : IScreenLight, IDisposable
{
    /// <summary>How often the brightness and Windows' own automatic brightness are read again, ms.</summary>
    public const int CheckMs = 10_000;

    private readonly ILogger<DesktopScreenLight>? _logger;
    private readonly AutoResetEvent _wake = new(false);
    private Thread? _thread;
    private volatile bool _stop;
    private volatile bool _canSet;
    private volatile int _brightness = -1;
    private int _asked = -1; // Interlocked: the percent asked last, -1 none
    private volatile int _auto = -1; // -1 not known, 0 off, 1 on

    public DesktopScreenLight(ILogger<DesktopScreenLight>? logger = null) => _logger = logger;

    public bool CanSetBrightness => _canSet;
    public int Brightness => _brightness;
    public bool? SystemAutomatic => _auto < 0 ? null : _auto == 1;

    public void SetBrightness(int percent)
    {
        if (!_canSet) return;
        Interlocked.Exchange(ref _asked, Math.Clamp(percent, 0, 100));
        _wake.Set();
    }

    public void Start()
    {
        if (_thread != null || !OperatingSystem.IsWindows()) return;
        _thread = new Thread(Run) { IsBackground = true, Name = "Screen brightness" };
        _thread.Start();
    }

    public void Stop()
    {
        var thread = _thread;
        if (thread == null) return;
        _stop = true;
        _wake.Set();
        thread.Join(TimeSpan.FromSeconds(3)); // it sets what was asked last first
        _thread = null;
    }

    public void Dispose() => Stop();

    private void Run()
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            CheckBrightness();
            CheckAutomatic();
            _logger?.LogDebug("[Brightness] WMI brightness {Brightness}", _canSet ? _brightness + " %" : "none");
            long checkedAt = Environment.TickCount64;
            while (true)
            {
                SetAsked();
                if (_stop) break;
                if (Environment.TickCount64 - checkedAt >= CheckMs)
                {
                    checkedAt = Environment.TickCount64;
                    CheckBrightness();
                    CheckAutomatic();
                }
                _wake.WaitOne(CheckMs);
            }
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "[Brightness] The screen's brightness stopped working");
            _canSet = false;
        }
    }

    // What was asked last, set once.
    private void SetAsked()
    {
        int percent = Interlocked.Exchange(ref _asked, -1);
        if (percent < 0 || !_canSet) return;
        if (WmiSet(percent)) _brightness = percent;
    }

    // ── The brightness: WMI, as AgOpenGPS ──

    private void CheckBrightness()
    {
        int now = WmiGet();
        _canSet = now >= 0;
        if (now >= 0) _brightness = now;
    }

    // The built-in screen's brightness, percent; -1 with none that answers (a desktop's monitor).
    private static int WmiGet()
    {
        if (!OperatingSystem.IsWindows()) return -1;
        try
        {
            using var searcher = new ManagementObjectSearcher(new ManagementScope(@"\\.\root\wmi"),
                new SelectQuery("SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE Active=TRUE"));
            using var found = searcher.Get();
            foreach (ManagementBaseObject o in found)
                using (o) return Convert.ToInt32(o["CurrentBrightness"], System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (Exception) { } // no screen with a brightness WMI sets
        return -1;
    }

    private bool WmiSet(int percent)
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            using var methods = new ManagementClass(new ManagementScope(@"\\.\root\wmi"), new ManagementPath("WmiMonitorBrightnessMethods"), null);
            using var instances = methods.GetInstances();
            bool any = false;
            foreach (ManagementObject o in instances)
                using (o)
                {
                    // WmiSetBrightness(uint32 Timeout, uint8 Brightness): the timeout in seconds, the brightness in percent.
                    o.InvokeMethod("WmiSetBrightness", new object[] { (uint)1, (byte)percent });
                    any = true;
                }
            return any;
        }
        catch (Exception ex)
        {
            _logger?.LogDebug(ex, "[Brightness] WmiSetBrightness {Percent} % failed", percent);
            return false;
        }
    }

    // ── Windows' own automatic brightness: the power plan's adaptive brightness, read only ──

    private static readonly Guid VideoSubgroup = new("7516b95f-f776-4464-8c53-06167f40cc99");              // GUID_VIDEO_SUBGROUP
    private static readonly Guid AdaptiveBrightness = new("fbd9aa66-9553-4097-ba44-ed6e9d65eab8");         // GUID_VIDEO_ADAPTIVE_DISPLAY_BRIGHTNESS

    [DllImport("powrprof.dll")] private static extern uint PowerGetActiveScheme(IntPtr userRootPowerKey, out IntPtr activePolicyGuid);
    [DllImport("powrprof.dll")]
    private static extern uint PowerReadACValueIndex(IntPtr rootPowerKey, ref Guid schemeGuid, ref Guid subgroup, ref Guid setting, out uint value);
    [DllImport("powrprof.dll")]
    private static extern uint PowerReadDCValueIndex(IntPtr rootPowerKey, ref Guid schemeGuid, ref Guid subgroup, ref Guid setting, out uint value);
    [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr hMem);

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte ACLineStatus; // 0 battery, 1 charger, 255 not known
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);

    private void CheckAutomatic()
    {
        try
        {
            if (PowerGetActiveScheme(IntPtr.Zero, out IntPtr schemePtr) != 0 || schemePtr == IntPtr.Zero) { _auto = -1; return; }
            Guid scheme;
            try { scheme = Marshal.PtrToStructure<Guid>(schemePtr); }
            finally { LocalFree(schemePtr); }
            Guid sub = VideoSubgroup, setting = AdaptiveBrightness;
            bool onBattery = GetSystemPowerStatus(out var power) && power.ACLineStatus == 0;
            uint value;
            uint err = onBattery ? PowerReadDCValueIndex(IntPtr.Zero, ref scheme, ref sub, ref setting, out value)
                                 : PowerReadACValueIndex(IntPtr.Zero, ref scheme, ref sub, ref setting, out value);
            _auto = err == 0 ? (value != 0 ? 1 : 0) : -1;
        }
        catch (Exception) { _auto = -1; }
    }
}
