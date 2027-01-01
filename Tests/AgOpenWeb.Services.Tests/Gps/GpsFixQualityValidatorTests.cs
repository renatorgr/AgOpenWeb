// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Services.Gps;

namespace AgOpenWeb.Services.Tests.Gps;

[TestFixture]
[NonParallelizable] // ConfigurationStore is a singleton
public class GpsFixQualityValidatorTests
{
    [SetUp]
    public void SetUp()
    {
        var c = ConfigurationStore.Instance.Connections;
        c.MinFixQuality = 2;   // require DGPS or better
        c.MaxHdop = 2.0;
        c.MaxDifferentialAge = 5.0;
    }

    [Test]
    public void Accepts_a_good_fix()
    {
        bool ok = GpsFixQualityValidator.IsAcceptable(
            fixQuality: 4, hdop: 0.8, differentialAge: 1.0, out var reason,
            ConfigurationStore.Instance);

        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.True);
            Assert.That(reason, Is.Null);
        });
    }

    [Test]
    public void Rejects_fix_quality_below_minimum()
    {
        bool ok = GpsFixQualityValidator.IsAcceptable(
            fixQuality: 1, hdop: 0.8, differentialAge: 1.0, out var reason,
            ConfigurationStore.Instance);

        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.False);
            Assert.That(reason, Does.Contain("Fix quality"));
            Assert.That(reason, Does.Contain("below minimum"));
        });
    }

    [Test]
    public void Rejects_hdop_above_maximum()
    {
        bool ok = GpsFixQualityValidator.IsAcceptable(
            fixQuality: 4, hdop: 3.0, differentialAge: 1.0, out var reason,
            ConfigurationStore.Instance);

        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.False);
            Assert.That(reason, Does.Contain("HDOP"));
            Assert.That(reason, Does.Contain("exceeds"));
        });
    }

    [Test]
    public void Rejects_differential_age_above_maximum()
    {
        bool ok = GpsFixQualityValidator.IsAcceptable(
            fixQuality: 4, hdop: 0.8, differentialAge: 10.0, out var reason,
            ConfigurationStore.Instance);

        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.False);
            Assert.That(reason, Does.Contain("Differential age"));
        });
    }

    [Test]
    public void Zero_differential_age_is_allowed()
    {
        // differentialAge=0 means "no differential fix", not "age expired".
        bool ok = GpsFixQualityValidator.IsAcceptable(
            fixQuality: 4, hdop: 0.8, differentialAge: 0.0, out var reason,
            ConfigurationStore.Instance);

        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.True);
            Assert.That(reason, Is.Null);
        });
    }

    /// <summary>A fix turned down for its corrections' age alone is still steered by, so Smart WAS and the implement's GPS
    /// measure by it: any other fault, alone or with it, and they do not.</summary>
    [TestCase(4, 12, 0.8, 10.0, true)]
    [TestCase(2, 4, 2.0, 5.1, true)]
    [TestCase(4, 12, double.NaN, 10.0, true)]    // (no HDOP in the sentence is not a bad one)
    [TestCase(4, 12, 0.8, 5.0, false)]           // not too old
    [TestCase(4, 12, 0.8, 0.0, false)]           // no corrections, no age
    [TestCase(1, 12, 0.8, 10.0, false)]          // the fix below the least asked for
    [TestCase(0, 12, 0.8, 10.0, false)]
    [TestCase(4, 3, 0.8, 10.0, false)]
    [TestCase(4, 12, 2.1, 10.0, false)]
    public void Turned_down_only_for_the_age_of_its_corrections(int quality, int satellites, double hdop, double age, bool only) =>
        Assert.That(GpsFixQualityValidator.TurnedDownOnlyForCorrectionsAge(quality, satellites, hdop, age, ConfigurationStore.Instance), Is.EqualTo(only));
}
