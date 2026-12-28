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
/// The light sensor and the screen's brightness on Windows (fork only; Screen &amp; Alerts › Screen Brightness,
/// <c>ScreenBrightnessService</c>). Nothing on macOS and Linux: no sensor, nothing set.
/// <list type="bullet">
/// <item>The light: Windows' own sensor class (<c>Windows.Devices.Sensors.LightSensor</c>, its default sensor), reached
/// through its activation factory (<c>RoGetActivationFactory</c>) as AgOpenWeb is a plain .NET program, its reading asked
/// every <see cref="ReadMs"/>. A tablet with none (most desktops) has no sensor.</item>
/// <item>The brightness: WMI's <c>WmiMonitorBrightness</c> / <c>WmiSetBrightness</c> in <c>root\wmi</c>, as AgOpenGPS's
/// <c>CWindowsSettingsBrightnessController</c>: the built-in screen of a tablet or laptop; an external monitor does not
/// answer, and the brightness can't be set.</item>
/// <item>Windows' own automatic brightness ("change brightness automatically when lighting changes"): the power plan's
/// adaptive brightness, read for the battery or the charger as in use now; only read, never changed.</item>
/// </list>
/// <para><b>Thread.</b> All of it runs on a thread of its own (its WinRT objects are made and used there), which reads the
/// light, sets what was asked last and reads the rest again every <see cref="CheckMs"/>. What it found is in volatile
/// fields any thread may read; <see cref="SetBrightness"/> only puts the percent down and wakes it.</para>
/// </summary>
public sealed class DesktopScreenLight : IScreenLight, IDisposable
{
    /// <summary>The time between two readings of the light, ms (2 Hz).</summary>
    public const int ReadMs = 500;
    /// <summary>How often the brightness and Windows' own automatic brightness are read again, ms.</summary>
    public const int CheckMs = 10_000;
    /// <summary>A reading older than this is none, ms.</summary>
    public const int StaleMs = 5_000;

    private readonly ILogger<DesktopScreenLight>? _logger;
    private readonly AutoResetEvent _wake = new(false);
    private Thread? _thread;
    private volatile bool _stop;
    private volatile bool _hasSensor, _canSet;
    private volatile int _brightness = -1;
    private int _asked = -1; // Interlocked: the percent asked last, -1 none
    private volatile int _auto = -1; // -1 not known, 0 off, 1 on
    private double _lux = double.NaN;
    private long _luxAt;

    public DesktopScreenLight(ILogger<DesktopScreenLight>? logger = null) => _logger = logger;

    public bool HasSensor => _hasSensor;

    public double Lux
    {
        get
        {
            double lux = Volatile.Read(ref _lux);
            return Environment.TickCount64 - Interlocked.Read(ref _luxAt) <= StaleMs ? lux : double.NaN;
        }
    }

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
        _thread = new Thread(Run) { IsBackground = true, Name = "Screen light" };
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
        bool roInit = RoInitialize(RoInitMultiThreaded) >= 0;
        IntPtr sensor = IntPtr.Zero;
        try
        {
            sensor = DefaultLightSensor();
            if (sensor != IntPtr.Zero) StartReports(sensor, ReadMs / 2);
            _hasSensor = sensor != IntPtr.Zero;
            CheckBrightness();
            CheckAutomatic();
            _logger?.LogDebug("[Brightness] Light sensor {Sensor}, WMI brightness {Brightness}", _hasSensor ? "found" : "none",
                _canSet ? _brightness + " %" : "none");
            long checkedAt = Environment.TickCount64;
            while (true)
            {
                SetAsked();
                if (_stop) break;
                if (sensor != IntPtr.Zero && ReadLux(sensor) is { } lux)
                {
                    Volatile.Write(ref _lux, lux);
                    Interlocked.Exchange(ref _luxAt, Environment.TickCount64);
                }
                if (Environment.TickCount64 - checkedAt >= CheckMs)
                {
                    checkedAt = Environment.TickCount64;
                    CheckBrightness();
                    CheckAutomatic();
                }
                _wake.WaitOne(ReadMs);
            }
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "[Brightness] The light sensor or the screen's brightness stopped working");
            _hasSensor = false;
        }
        finally
        {
            if (sensor != IntPtr.Zero)
            {
                try { StartReports(sensor, 0); } catch (Exception) { } // its own report interval again, which spares power
                Marshal.Release(sensor);
            }
            if (roInit) RoUninitialize();
        }
    }

    // What was asked last, set once.
    private void SetAsked()
    {
        int percent = Interlocked.Exchange(ref _asked, -1);
        if (percent < 0 || !_canSet) return;
        if (WmiSet(percent)) _brightness = percent;
    }

    // ── The light: Windows.Devices.Sensors.LightSensor through its activation factory ──

    private const int RoInitMultiThreaded = 1;
    // IIDs and the order of the methods after IInspectable's six, from Windows.Devices.Sensors.idl (Windows SDK).
    private static readonly Guid IidLightSensorStatics = new("45db8c84-c3a8-471e-9a53-6457fad87c0e"); // GetDefault
    private const int SlotGetDefault = 6;            // ILightSensorStatics.GetDefault(out ILightSensor)
    private const int SlotGetCurrentReading = 6;     // ILightSensor.GetCurrentReading(out ILightSensorReading)
    private const int SlotMinimumReportInterval = 7; // ILightSensor.get_MinimumReportInterval(out uint)
    private const int SlotSetReportInterval = 8;     // ILightSensor.put_ReportInterval(uint), ms; 0 its own again
    private const int SlotIlluminanceInLux = 7;      // ILightSensorReading: get_Timestamp (6), get_IlluminanceInLux (7)

    [DllImport("combase.dll")] private static extern int RoInitialize(int initType);
    [DllImport("combase.dll")] private static extern void RoUninitialize();
    [DllImport("combase.dll", CharSet = CharSet.Unicode)]
    private static extern int WindowsCreateString(string sourceString, int length, out IntPtr hstring);
    [DllImport("combase.dll")] private static extern int WindowsDeleteString(IntPtr hstring);
    [DllImport("combase.dll")] private static extern int RoGetActivationFactory(IntPtr activatableClassId, ref Guid iid, out IntPtr factory);

    // The default light sensor (its ILightSensor, a reference this thread holds), or none.
    private static unsafe IntPtr DefaultLightSensor()
    {
        const string ClassName = "Windows.Devices.Sensors.LightSensor";
        if (WindowsCreateString(ClassName, ClassName.Length, out IntPtr name) < 0) return IntPtr.Zero;
        IntPtr statics = IntPtr.Zero;
        try
        {
            Guid iid = IidLightSensorStatics;
            if (RoGetActivationFactory(name, ref iid, out statics) < 0 || statics == IntPtr.Zero) return IntPtr.Zero;
            IntPtr sensor = IntPtr.Zero;
            var getDefault = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)(*(IntPtr**)statics)[SlotGetDefault];
            return getDefault(statics, &sensor) >= 0 ? sensor : IntPtr.Zero; // none: S_OK with null
        }
        finally
        {
            if (statics != IntPtr.Zero) Marshal.Release(statics);
            WindowsDeleteString(name);
        }
    }

    // The sensor told how often to read, ms (never under its own least), which also starts it; 0 gives it its own interval.
    private static unsafe void StartReports(IntPtr sensor, int ms)
    {
        uint interval = 0;
        if (ms > 0)
        {
            uint least = 0;
            var getLeast = (delegate* unmanaged[Stdcall]<IntPtr, uint*, int>)(*(IntPtr**)sensor)[SlotMinimumReportInterval];
            if (getLeast(sensor, &least) < 0) least = 0;
            interval = Math.Max(least, (uint)ms);
        }
        var setInterval = (delegate* unmanaged[Stdcall]<IntPtr, uint, int>)(*(IntPtr**)sensor)[SlotSetReportInterval];
        setInterval(sensor, interval);
    }

    // The sensor's reading now, lux; null with none (a sensor that has not read yet gives null).
    private static unsafe double? ReadLux(IntPtr sensor)
    {
        IntPtr reading = IntPtr.Zero;
        var getReading = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)(*(IntPtr**)sensor)[SlotGetCurrentReading];
        if (getReading(sensor, &reading) < 0 || reading == IntPtr.Zero) return null;
        try
        {
            float lux = 0;
            var getLux = (delegate* unmanaged[Stdcall]<IntPtr, float*, int>)(*(IntPtr**)reading)[SlotIlluminanceInLux];
            return getLux(reading, &lux) >= 0 && float.IsFinite(lux) && lux >= 0 ? lux : null;
        }
        finally { Marshal.Release(reading); }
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

    private void CheckAutomatic()
    {
        try
        {
            if (PowerGetActiveScheme(IntPtr.Zero, out IntPtr schemePtr) != 0 || schemePtr == IntPtr.Zero) { _auto = -1; return; }
            Guid scheme;
            try { scheme = Marshal.PtrToStructure<Guid>(schemePtr); }
            finally { LocalFree(schemePtr); }
            Guid sub = VideoSubgroup, setting = AdaptiveBrightness;
            bool onBattery = DesktopBatteryService.OnPower() == false;
            uint value;
            uint err = onBattery ? PowerReadDCValueIndex(IntPtr.Zero, ref scheme, ref sub, ref setting, out value)
                                 : PowerReadACValueIndex(IntPtr.Zero, ref scheme, ref sub, ref setting, out value);
            _auto = err == 0 ? (value != 0 ? 1 : 0) : -1;
        }
        catch (Exception) { _auto = -1; }
    }
}
