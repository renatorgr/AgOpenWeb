// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using NSubstitute;

namespace AgOpenWeb.ViewModels.Tests;

/// <summary>
/// #169: when the service reports guidance lost, AutoSteer must come off in the app too
/// (the operator re-engages deliberately) and the operator must be told why.
/// </summary>
[TestFixture, NonParallelizable]
public class GuidanceLostTests
{
    [Test]
    public void GuidanceLost_turns_AutoSteer_off_and_reports_why()
    {
        var b = new MainViewModelBuilder();
        var vm = b.Build();
        vm.IsAutoSteerAvailable = true;
        vm.ToggleAutoSteerCommand!.Execute(null);
        Assume.That(vm.IsAutoSteerEngaged, Is.True);
        string? msg = null; vm.FailureReported += m => msg = m;

        b.AutoSteerService.GuidanceLost += Raise.Event<EventHandler>(b.AutoSteerService, EventArgs.Empty);

        Assert.That(vm.IsAutoSteerEngaged, Is.False);
        Assert.That(msg, Does.StartWith("AutoSteer off: no GPS/guidance update"));
        b.AutoSteerService.Received().Disengage();
    }

    [Test]
    public void GuidanceLost_when_already_off_only_reports()
    {
        var b = new MainViewModelBuilder();
        var vm = b.Build();
        string? msg = null; vm.FailureReported += m => msg = m;

        b.AutoSteerService.GuidanceLost += Raise.Event<EventHandler>(b.AutoSteerService, EventArgs.Empty);

        Assert.That(vm.IsAutoSteerEngaged, Is.False, "must not toggle AutoSteer ON");
        Assert.That(msg, Is.Not.Null);
    }

    /// <summary>With contour on and nothing worked near the tractor there is no line, and nothing wrong with the GPS: the
    /// message sent the operator to look at the receiver (the random careless user, 1 January 2027).</summary>
    [Test]
    public void In_contour_with_no_line_near_the_reason_is_the_line_not_the_GPS()
    {
        var b = new MainViewModelBuilder();
        var vm = b.Build();
        string? msg = null;
        vm.FailureReported += m => msg = m;
        vm.IsContourModeOn = true;
        vm.IsAutoSteerEngaged = true;

        b.AutoSteerService.GuidanceLost += Raise.Event<EventHandler>(b.AutoSteerService, EventArgs.Empty);
        Assert.That(msg, Is.EqualTo("AutoSteer off: no contour line near the tractor to steer by"));

        // the receiver silent: that is the reason, contour or not (the last position counts as a little newer than the
        // guidance made from it, so it is not yet a second old)
        b.GpsService.PositionAge.Returns(TimeSpan.FromSeconds(0.98));
        b.AutoSteerService.GuidanceLost += Raise.Event<EventHandler>(b.AutoSteerService, EventArgs.Empty);
        Assert.That(msg, Does.StartWith("AutoSteer off: no GPS/guidance update"));
    }
}
