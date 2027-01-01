// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.State;
using AgOpenWeb.RemoteServer;
using AgOpenWeb.RemoteWiring;
using AgOpenWeb.Services;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Track;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace AgOpenWeb.ViewModels.Tests;

/// <summary>
/// <c>track.preview</c> from a screen (fork only), through the handler the wiring registers on the web server and on the
/// backend the heads build: the passes shown while a line's points are placed are of the application's own field, reach the
/// web server, and are the passes of the line Finish then makes; nothing of the field is touched by them.
/// </summary>
[TestFixture, NonParallelizable] // the backend's state lease sets the statics (ConfigurationStore.Instance)
public class LinePreviewCommandTests
{
    private string _dataRoot = null!;
    private string? _dataRootBefore;
    private ServiceProvider _sp = null!;
    private IUiDispatcher _host = null!;
    private RemoteServerHost _server = null!;
    private Action<string, string> _handler = null!;

    [SetUp]
    public void SetUp()
    {
        _dataRootBefore = Environment.GetEnvironmentVariable(AppDataRoot.EnvVar);
        _dataRoot = Path.Combine(Path.GetTempPath(), "aow-linepreview-" + Guid.NewGuid().ToString("N"));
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
        _server = new RemoteServerHost();
        OnHost(() => RemoteServerWiring.Wire(_server, _sp.GetRequiredService<MainViewModel>(), _sp,
            _sp.GetRequiredService<IConfigurationService>(), Substitute.For<IBoundaryImageryCapture>()));
        _handler = (Action<string, string>)typeof(RemoteServerHost)
            .GetField("_commandHandler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(_server)!;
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

    // A curve through three points, and a straight line between two points on two sides of the fence: a curve between those
    // follows the fence.
    [TestCase("points")]
    [TestCase("straight")]
    public void The_passes_asked_for_by_a_screen_reach_the_web_server_and_are_those_of_the_line_finished(string kind)
    {
        var vm = _sp.GetRequiredService<MainViewModel>();
        var state = _sp.GetRequiredService<ApplicationState>();
        var store = _sp.GetRequiredService<ConfigurationStore>();
        bool straight = kind == "straight";
        var taps = straight ? new[] { new Vec2(-100, -50), new Vec2(30, 100) }
            : new[] { new Vec2(-60, -50), new Vec2(0, 20), new Vec2(70, 10) };
        OnHost(() =>
        {
            store.NumSections = 1;
            store.Tool.SetSectionWidth(0, 600);
            store.Tool.Overlap = 0;
            var outer = new BoundaryPolygon { Points = new() { new(-100, -100, 0), new(100, -100, 0), new(100, 100, 0), new(-100, 100, 0) } };
            outer.UpdateBounds();
            vm.State.Field.CurrentBoundary = new Boundary { OuterBoundary = outer };
        });
        Assert.That(_server.LinePreviewProvider!(), Is.Null);

        _handler("track.preview", $"5|{kind}|" + (straight ? "-100.000,-50.000;30.000,100.000" : "-60.000,-50.000;0.000,20.000;70.000,10.000"));
        OnHost(() => { });
        LinePreviewService.Preview? shown = null;
        Assert.That(() => shown = _server.LinePreviewProvider!(), Is.Not.Null.After(10_000, 20));
        Assert.That((shown!.Request, shown.PassWidth), Is.EqualTo((5, 6.0)));
        Assert.That(state.Field.Tracks, Is.Empty, "nothing made before Finish");

        LinePasses.Result finished = null!;
        OnHost(() =>
        {
            (straight ? vm.StartDrawABModeCommand : vm.StartDrawCurveModeCommand)!.Execute(null);
            foreach (var t in taps) vm.SetABPointCommand!.Execute(new Position { Easting = t.Easting, Northing = t.Northing });
            if (!straight) vm.FinishDrawCurveCommand!.Execute(null); // a straight line is made at its second point
            finished = LinePasses.Of(vm.SelectedTrack!, 6, AgOpenWeb.Models.Guidance.DrawnLine.Fence(state.Field.CurrentBoundary!.OuterBoundary), default);
        });
        Assert.That(finished.Pieces, Has.Count.GreaterThan(20));
        Assert.That(shown.Pieces.Select(p => (p.Pass, p.Points.Count)), Is.EqualTo(finished.Pieces.Select(p => (p.Pass, p.Points.Count))));
        Assert.That(shown.Pieces.Zip(finished.Pieces).Max(z => z.First.Points.Zip(z.Second.Points)
            .Max(p => Math.Max(Math.Abs(p.First.Easting - p.Second.Easting), Math.Abs(p.First.Northing - p.Second.Northing)))), Is.LessThan(0.005));

        _handler("track.preview", "off");
        OnHost(() => { });
        Assert.That(_server.LinePreviewProvider!()!.Pieces, Is.Empty);
    }
}
