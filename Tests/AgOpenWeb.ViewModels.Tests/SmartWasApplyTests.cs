// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using AgOpenWeb.Models.Calibration;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.ViewModels;
using NSubstitute;

namespace AgOpenWeb.ViewModels.Tests;

/// <summary>
/// Smart WAS's Apply (fork): the record keeps what the samples were taken in (the implement, the share working, the
/// speed, the samples left out on bends), and the service starts again with no samples, so Apply is not offered
/// again at once on the samples taken with the zero before (a tester pressed it four times in 17 s, 7 Dec 2026).
/// </summary>
[TestFixture]
public class SmartWasApplyTests
{
    private ConfigurationStore _store = null!;
    private ISmartWasCalibrationService _smartWas = null!;
    private IConfigurationService _config = null!;
    private IUdpCommunicationService _udp = null!;
    private SmartWasViewModel _vm = null!;

    [SetUp]
    public void SetUp()
    {
        _store = new ConfigurationStore();
        _store.AutoSteer.CountsPerDegree = 138;
        _store.AutoSteer.WasOffset = 3;
        _store.ActiveVehicleProfileName = "Maxxum 135";
        _store.ActiveToolProfileName = "Gaspardo Diretta";

        _config = Substitute.For<IConfigurationService>();
        _config.Store.Returns(_store);
        _udp = Substitute.For<IUdpCommunicationService>();
        _smartWas = Substitute.For<ISmartWasCalibrationService>();
        var dispatcher = Substitute.For<IUiDispatcher>();
        dispatcher.CheckAccess().Returns(true);

        _smartWas.GetSnapshot().Returns(new SmartWasSnapshot
        {
            IsCollecting = true,
            SampleCount = 1200,
            Mean = -1.42,
            Median = -1.45,
            StdDev = 0.3,
            RecommendedOffset = 1.45,
            Confidence = 85,
            HasValidCalibration = true,
            NotStraight = 340,
            SectionOnShare = 0.92,
            MeanSpeedMps = 6.7 / 3.6,
        });
        _vm = new SmartWasViewModel(_smartWas, _config, _udp, Substitute.For<IAutoSteerService>(), dispatcher);
    }

    [Test]
    public void Apply_keeps_what_the_samples_were_taken_in_and_starts_again_with_no_samples()
    {
        Assert.That(_vm.ApplyCommand.CanExecute(null), Is.True);
        _vm.ApplyCommand.Execute(null);

        Assert.That(_store.AutoSteer.WasOffset, Is.EqualTo(3 + (int)Math.Round(1.45 * 138)));
        _smartWas.Received(1).StartAgainAfterApply();
        _udp.Received(1).SendToModules(Arg.Any<byte[]>());
        _config.Received(1).SaveProfiles("Maxxum 135", "Gaspardo Diretta");

        var rec = _store.Calibrations.Latest(CalibrationKinds.SmartWas);
        Assert.That(rec, Is.Not.Null);
        Assert.That(rec!.Outcome, Is.EqualTo(CalibrationOutcomes.Set));
        Assert.That(rec.Values["sectionOnShare"], Is.EqualTo(0.92).Within(1e-9));
        Assert.That(rec.Values["meanSpeedKmh"], Is.EqualTo(6.7).Within(1e-3));
        Assert.That(rec.Values["leftOutNotStraight"], Is.EqualTo(340));
        Assert.That(rec.Values["wasOffsetBefore"], Is.EqualTo(3));
        Assert.That(rec.Notes, Does.Contain("Tool profile: Gaspardo Diretta"));
        Assert.That(rec.Summary, Is.EqualTo(
            "Applied 1.45° from 1200 samples (92 % with a section on, 6.7 km/h, 340 left out where the path was not " +
            "straight): WAS offset 3 -> 203."));
    }

    [Test]
    public void With_no_section_control_the_share_is_left_out_of_the_record()
    {
        _smartWas.GetSnapshot().Returns(new SmartWasSnapshot
        {
            IsCollecting = true, SampleCount = 300, Median = 0.2, RecommendedOffset = -0.2, Confidence = 60,
            HasValidCalibration = true, NotStraight = 0, SectionOnShare = double.NaN, MeanSpeedMps = 2.0,
        });
        _vm.ApplyCommand.Execute(null);

        var rec = _store.Calibrations.Latest(CalibrationKinds.SmartWas)!;
        Assert.That(rec.Values.ContainsKey("sectionOnShare"), Is.False);
        Assert.That(rec.Summary, Does.StartWith("Applied -0.20° from 300 samples (7.2 km/h, 0 left out"));
    }
}
