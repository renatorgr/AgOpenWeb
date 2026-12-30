// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.State;
using AgOpenWeb.Models.Track;
using AgOpenWeb.RemoteServer;
using AgOpenWeb.RemoteWiring;
using AgOpenWeb.Services;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Track;
using AgOpenWeb.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NUnit.Framework;
using TrackModel = AgOpenWeb.Models.Track.Track;

namespace AgOpenWeb.ViewModels.Tests;

/// <summary>
/// The swap buttons' list (js/swap-list.js) as a screen sends it, through the command handler the wiring registers on the
/// web server, on the backend the heads build: a line goes off for the field in use, the swap button passes it by, and the
/// line in use is refused with a message.
/// </summary>
[TestFixture]
[NonParallelizable] // the data folder (AOW_DATA) and the ConfigurationStore are the process's
public class SwapListCommandTests
{
    private string _dataRoot = "";
    private string? _dataRootBefore;
    private ServiceProvider _sp = null!;
    private IUiDispatcher _host = null!;
    private MainViewModel _vm = null!;
    private Action<string, string> _handler = null!;
    private readonly List<string> _told = new();

    [SetUp]
    public void SetUp()
    {
        _dataRootBefore = Environment.GetEnvironmentVariable(AppDataRoot.EnvVar);
        _dataRoot = Path.Combine(Path.GetTempPath(), "aow-swaplist-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dataRoot);
        Environment.SetEnvironmentVariable(AppDataRoot.EnvVar, _dataRoot); // not the developer's own settings

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddBackendServices();
        // What each head registers of its own.
        services.AddSingleton<ILocalNetworkInfoProvider, SystemLocalNetworkInfoProvider>();
        services.AddSingleton<AgOpenWeb.Services.Network.INetworkWatcher, AgOpenWeb.Services.Network.NetworkWatcher>();
        services.AddSingleton<IBatteryService, AgOpenWeb.Services.Battery.NullBatteryService>();
        _sp = services.BuildServiceProvider();
        _sp.GetRequiredService<ISettingsService>().Load();
        _sp.GetRequiredService<IConfigurationService>().LoadAppSettings();
        _sp.GetRequiredService<IPersistentStateService>().Load();
        WebBackend.WireCrossServices(_sp);

        _host = _sp.GetRequiredService<IUiDispatcher>();
        var server = new RemoteServerHost();
        OnHost(() =>
        {
            _vm = _sp.GetRequiredService<MainViewModel>();
            RemoteServerWiring.Wire(server, _vm, _sp, _sp.GetRequiredService<IConfigurationService>(),
                Substitute.For<IBoundaryImageryCapture>());
            _told.Clear();
            _vm.FailureReported += _told.Add;
            foreach (var (name, e) in new[] { ("North", 0.0), ("East", 20.0), ("South", 40.0) })
                _vm.SavedTracks.Add(new TrackModel
                {
                    Name = name, Type = TrackType.ABLine, IsVisible = true,
                    Points = new List<Vec3> { new(e, 0, 0), new(e, 100, 0) },
                });
            _vm.ActivateTrackAt(0);
        });
        // What the hub is given at the server's start, read here as the server is not started (its port stays shut).
        _handler = (Action<string, string>)typeof(RemoteServerHost)
            .GetField("_commandHandler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(server)!;
    }

    [TearDown]
    public void TearDown()
    {
        BugReportRemote.Stop();
        AgShareRemote.Ui = null;
        _sp.Dispose();
        Environment.SetEnvironmentVariable(AppDataRoot.EnvVar, _dataRootBefore);
        try { Directory.Delete(_dataRoot, true); } catch { }
        ConfigurationStore.SetInstance(new ConfigurationStore());
    }

    private void OnHost(Action a) => Assert.That(_host.InvokeAsync(a).Wait(TimeSpan.FromSeconds(10)), Is.True, "the host loop answers");

    private void Send(string cmd, string arg = "")
    {
        _handler(cmd, arg);
        OnHost(() => { });
    }

    private string Off() => string.Join(" ", _vm.SavedTracks.Where(t => t.LeftOut).Select(t => t.Name));

    [Test]
    public void A_line_put_off_by_a_screen_is_passed_by_and_the_line_in_use_is_refused_with_a_message()
    {
        Send("track.inSwap", "1,0");
        Assert.That(Off(), Is.EqualTo("East"));
        Assert.That(_told, Is.Empty);

        Send("track.inSwap", "0,0");
        Assert.That(Off(), Is.EqualTo("East"));
        Assert.That(_told, Is.EqualTo(new[] { "'North' is in use: swap to another line first" }));

        Send("track.cycle");
        Assert.That(_vm.SelectedTrack?.Name, Is.EqualTo("South"));

        Send("track.inSwap", "all");
        Assert.That(Off(), Is.Empty);
        Send("track.cycleBack");
        Assert.That(_vm.SelectedTrack?.Name, Is.EqualTo("East"));
    }
}
