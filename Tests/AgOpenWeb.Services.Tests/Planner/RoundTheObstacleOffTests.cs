// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Tool;
using AgOpenWeb.Services.YouTurn.Planner;

namespace AgOpenWeb.Services.Tests.Planner;

/// <summary>
/// The planner's ways round along an obstacle's outline (official #1309) are off in this fork until the official app puts
/// them right: with them on, farm jobs among several obstacles stopped half way (the night of 31 Dec 2026).
/// </summary>
[TestFixture]
public class RoundTheObstacleOffTests
{
    private static PlannerInputs Field(SearchOptions? search)
    {
        static Vec2[] Ring(params (double E, double N)[] at) => at.Select(p => new Vec2(p.E, p.N)).ToArray();
        return new(
            new PlannerField(Ring((0, 0), (700, 0), (700, 1000), (0, 1000)), false,
                new[] { Ring((300, 700), (420, 560), (320, 470), (250, 250), (180, 520)) }),
            new PlannerTrack(new List<Vec3> { new(20, 50, 0), new(20, 150, 0) }),
            new PlannerRig(new ToolGeometry(ToolMount.Trailing, 16, 0, -1.8, 2.5, 0, 0, 0), PassSpacing: 16),
            new TurnSettings(8, 2, 400, 20), search);
    }

    // The way round the obstacle on pass 13, as the app's planner gives it with these options.
    private static List<Vec3> WayRound(SearchOptions? search)
    {
        var inputs = Field(search);
        var table = PassTable.Build(inputs, AllowedArea.Build(inputs.Field));
        var at = table.Stretches(13);
        var answer = new TurnSearch(table).Find(at[0], Along.WithTrack, null, at[1], Along.WithTrack, null, default);
        Assert.That(answer.Path, Is.Not.Null, answer.Refusal?.Sentence());
        return answer.Path!.ToList();
    }

    [Test]
    public void A_way_round_does_not_run_along_the_outline_by_definition()
    {
        Assert.That(new SearchOptions().RoundTheObstacle, Is.False);
        var asTheApp = WayRound(search: null);
        Assert.That(asTheApp, Is.EqualTo(WayRound(new SearchOptions(RoundTheObstacle: false))));
        Assert.That(asTheApp, Is.Not.EqualTo(WayRound(new SearchOptions(RoundTheObstacle: true))), "the two differ on this field");
    }
}
