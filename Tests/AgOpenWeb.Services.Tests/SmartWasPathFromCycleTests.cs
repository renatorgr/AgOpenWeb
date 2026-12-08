// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Services.AutoSteer;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Track;
using NSubstitute;

namespace AgOpenWeb.Services.Tests;

/// <summary>
/// Smart WAS judges each sample by the pivot's path 10 m before and after it (fork): every fix the GPS cycle hands to
/// AutoSteerService gives Smart WAS its place in the field's plane.
/// </summary>
[TestFixture]
[NonParallelizable]
public class SmartWasPathFromCycleTests
{
    [Test]
    public void Every_fix_of_the_cycle_gives_Smart_WAS_the_pivots_place()
    {
        var config = new ConfigurationStore();
        ConfigurationStore.SetInstance(config);
        var gps = new GpsService();
        var svc = new AutoSteerService(new TrackGuidanceService(), Substitute.For<IUdpCommunicationService>(), gps, config);
        var smartWas = Substitute.For<ISmartWasCalibrationService>();
        svc.SetSmartWasService(smartWas);
        svc.Start();
        try
        {
            svc.ProcessSimulatedPosition(39.5, -8.1, 100, 67, 1.9, 4, 20, 0.6, easting: 123.4, northing: -56.7);
            svc.ProcessSimulatedPosition(39.5, -8.1, 100, 67, 1.9, 4, 20, 0.6, easting: 123.6, northing: -56.6);

            Received.InOrder(() =>
            {
                smartWas.AddPosition(123.4, -56.7);
                smartWas.AddPosition(123.6, -56.6);
            });
        }
        finally
        {
            svc.Stop();
            gps.Stop();
        }
    }
}
