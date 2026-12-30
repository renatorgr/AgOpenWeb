// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Services.Audio;
using AgOpenWeb.Services.Interfaces;

namespace AgOpenWeb.Services.Tests;

[TestFixture]
public class WebClientAudioServiceTests
{
    /// <summary>The alarm of an AutoSteer stop is played on the GPS cycle's thread: a listener that threw ended the
    /// cycle there, before the stop was told.</summary>
    [Test]
    public void A_listener_that_throws_stops_neither_the_caller_nor_the_other_listeners()
    {
        var audio = new WebClientAudioService(new ConfigurationStore());
        var heard = new List<SoundEffect>();
        audio.EffectTriggered += _ => throw new InvalidOperationException("no screen");
        audio.EffectTriggered += heard.Add;

        Assert.That(() => audio.Play(SoundEffect.RtkLost), Throws.Nothing);
        Assert.That(heard, Is.EqualTo(new[] { SoundEffect.RtkLost }));
    }
}
