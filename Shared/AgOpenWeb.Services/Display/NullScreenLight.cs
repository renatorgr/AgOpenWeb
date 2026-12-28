// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Services.Interfaces;

namespace AgOpenWeb.Services.Display;

/// <summary>
/// No light sensor and no brightness that can be set (fork only): the heads that bring none of their own (Android, iOS,
/// macOS, Linux, a headless box) and the tests. Screen &amp; Alerts says so, and nothing is changed.
/// </summary>
public sealed class NullScreenLight : IScreenLight
{
    public bool HasSensor => false;
    public double Lux => double.NaN;
    public bool CanSetBrightness => false;
    public int Brightness => -1;
    public bool? SystemAutomatic => null;
    public void SetBrightness(int percent) { }
    public void Start() { }
    public void Stop() { }
}
