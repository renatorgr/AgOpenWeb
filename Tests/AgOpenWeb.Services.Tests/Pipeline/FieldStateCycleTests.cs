// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Linq;
using System.Reflection;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Pipeline;
using NSubstitute;

namespace AgOpenWeb.Services.Tests.Pipeline;

/// <summary>
/// End-of-Phase-E locks for the <c>FieldState</c> / <c>LocalPlane</c>
/// read/write boundary. Mirrors the reflection-based guards added for
/// YouTurn (Phase C C9) and Guidance (Phase D D10).
///
/// The cycle worker converts against the UI's committed <see cref="LocalPlane"/>,
/// which the ViewModel pushes through <c>SetLocalPlane</c> whenever
/// <c>State.Field.LocalPlane</c> changes (the pipeline reads no
/// <c>ApplicationState</c>). That is the one way a plane enters the cycle;
/// auto-create flows from the cycle to the UI via
/// <c>GpsCycleResult.FirstFixLocalPlane</c> and comes back through the same push.
/// </summary>
[TestFixture]
public class FieldStateCycleTests
{
    [Test]
    public void IGpsPipelineService_takes_a_LocalPlane_only_through_SetLocalPlane()
    {
        var takingAPlane = typeof(IGpsPipelineService).GetMethods()
            .Where(m => m.GetParameters().Any(p =>
                p.ParameterType == typeof(LocalPlane)
                || p.ParameterType == typeof(LocalPlane).MakeByRefType()))
            .Select(m => m.Name)
            .ToList();

        Assert.That(takingAPlane, Is.EquivalentTo(new[] { nameof(IGpsPipelineService.SetLocalPlane) }),
            "SetLocalPlane is the committed plane coming back from State.Field.LocalPlane. "
            + "No other entry point hands the cycle a plane: auto-create flows cycle → UI via "
            + "GpsCycleResult.FirstFixLocalPlane and returns through that one push. Found: "
            + string.Join(", ", takingAPlane));
    }

    [Test]
    public void GpsCycleResult_FirstFixLocalPlane_defaults_null()
    {
        var result = new Models.State.GpsCycleResult();
        Assert.That(result.FirstFixLocalPlane, Is.Null,
            "FirstFixLocalPlane is non-null only from the cycle a plane is "
            + "auto-created until it is committed — any null initializer regression would make every "
            + "result look like a first-fix signal and flood the UI commit point.");
    }

    [Test]
    public void The_plane_of_the_first_fix_is_given_until_the_screens_side_has_it()
    {
        // Given in the one cycle that made it, a cycle that threw after that left the app with no plane until a field
        // was opened: nothing exported, no place converted (CodeRabbit on fork #914).
        var pose = new PoseStep(new ConfigurationStore(), Substitute.For<IGpsHeadingFusionService>());
        LocalPlane? Fix(LocalPlane? committed)
        {
            var pos = new Position { Latitude = 43.7128, Longitude = -74.006 };
            pose.Locate(new GpsData { CurrentPosition = pos, FixQuality = 4, IsValid = true }, ref pos, committed, false, 0, 0,
                out var first, out _, out _, out _, out _, out _, out _, out _, out _, out _, out _);
            return first;
        }

        var made = Fix(null);
        Assert.That(made, Is.Not.Null);
        Assert.That(Fix(null), Is.SameAs(made), "not taken yet: the same one again");
        Assert.That(Fix(made), Is.Null, "taken");
        Assert.That(Fix(made), Is.Null);
    }
}
