// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;

using Microsoft.Extensions.Logging;

using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Services.Interfaces;

namespace AgOpenWeb.Services.Audio;

/// <summary>
/// Audio service for the web-UI architecture. The host backend never plays sound
/// locally — a headless server box has no speaker, and on Linux the old native
/// path shelled out to <c>aplay</c>, which floods the journal with ALSA errors
/// when there's no sound card. Instead this applies the per-sound config gating
/// and raises <see cref="EffectTriggered"/>; <c>RemoteServerHost</c> forwards the
/// effect to connected web clients, which play the matching .wav. The client
/// (a browser, or the embedded WebView in a launcher) is where the operator —
/// and the speaker — actually is, so alerts sound in every deployment.
/// </summary>
public sealed class WebClientAudioService : IAudioService
{
    private readonly ConfigurationStore _configStore;
    private readonly ILogger<WebClientAudioService>? _logger;

    public WebClientAudioService(ConfigurationStore configStore, ILogger<WebClientAudioService>? logger = null)
    {
        _configStore = configStore;
        _logger = logger;
    }

    /// <inheritdoc/>
    public bool IsEnabled { get; set; } = true;

    /// <summary>
    /// Raised on the caller's thread when a sound effect passes the global enable
    /// flag and its per-sound config toggle. The RemoteServer subscribes and
    /// broadcasts the effect to clients.
    /// </summary>
    public event Action<SoundEffect>? EffectTriggered;

    /// <inheritdoc/>
    public void Play(SoundEffect sound)
    {
        if (!IsEnabled) return;

        // Per-sound config toggles — identical gating to the old native players,
        // kept here so the host decides what's audible and the client just plays
        // whatever it's told (one source of truth for the toggles).
        var display = _configStore.Display;
        switch (sound)
        {
            case SoundEffect.AutoSteerOn:
            case SoundEffect.AutoSteerOff:
                if (!display.AutoSteerSound) return;
                break;
            case SoundEffect.UTurnTooClose:
            case SoundEffect.YouTurnApproach:
                if (!display.UTurnSound) return;
                break;
            case SoundEffect.HydraulicLiftUp:
            case SoundEffect.HydraulicLiftDown:
                if (!display.HydraulicSound) return;
                break;
            case SoundEffect.SectionOn:
            case SoundEffect.SectionOff:
                if (!display.SectionsSound) return;
                break;
        }

        // Best-effort: most alarms are played on the GPS cycle's thread, as AutoSteer goes off. A listener that threw
        // ended the cycle there, before the stop was in force and told (Sourcery on fork #686 and #800).
        if (EffectTriggered is not { } listeners) return;
        foreach (var listener in listeners.GetInvocationList())
        {
            try { ((Action<SoundEffect>)listener)(sound); }
            catch (Exception ex) { _logger?.LogWarning(ex, "[Audio] {Sound} could not be sent to the screens", sound); }
        }
    }
}
