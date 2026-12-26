// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.State;
using AgOpenWeb.RemoteServer;
using AgOpenWeb.RemoteWiring;
using AgOpenWeb.Services;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Simulation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NSubstitute;

namespace AgOpenWeb.ViewModels.Tests;

/// <summary>
/// The sim bar's <i>Wheel</i> from a screen (fork only): <c>sim.realWheels</c> through the command handler the wiring
/// registers on the web server, on the backend the heads build, reaches <see cref="RealWheelsService"/>, whose answer is a
/// toast; with Fork Extras › Steering tests off it is not taken.
/// </summary>
[TestFixture, NonParallelizable] // the backend's state lease sets the statics (ConfigurationStore.Instance)
public class RealWheelsCommandTests
{
    private string _dataRoot = null!;
    private string? _dataRootBefore;
    private ServiceProvider _sp = null!;
    private IUiDispatcher _host = null!;
    private Action<string, string> _handler = null!;
    private readonly List<string> _lines = new();

    [SetUp]
    public void SetUp()
    {
        _lines.Clear(); // one instance runs every test of the class
        _dataRootBefore = Environment.GetEnvironmentVariable(AppDataRoot.EnvVar);
        _dataRoot = Path.Combine(Path.GetTempPath(), "aow-realwheels-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dataRoot);
        Environment.SetEnvironmentVariable(AppDataRoot.EnvVar, _dataRoot); // not the developer's own settings

        var services = new ServiceCollection();
        services.AddLogging(b => b.AddProvider(new ListProvider(_lines)).SetMinimumLevel(LogLevel.Information));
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
            var vm = _sp.GetRequiredService<MainViewModel>();
            RemoteServerWiring.Wire(server, vm, _sp, _sp.GetRequiredService<IConfigurationService>(),
                Substitute.For<IBoundaryImageryCapture>());
        });
        // What the hub is given at the server's start (RemoteServerHost.StartAsync: _ws.CommandHandler = _commandHandler),
        // read here as the server is not started (its port stays shut).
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

    // A command as a screen's: handed to the wiring's handler (the hub's thread), which posts it to the host loop; then
    // the host loop's next turn, so what the command did is done.
    private void Send(string cmd, string arg = "")
    {
        _handler(cmd, arg);
        OnHost(() => { });
    }

    private string[] Toasts() { lock (_lines) return _lines.Where(l => l.Contains("Toast: ")).ToArray(); }

    [Test]
    public void The_Wheel_button_reaches_the_service_and_its_answer_is_a_toast()
    {
        var simulator = _sp.GetRequiredService<ApplicationState>().Simulator; // the view model's mirror
        OnHost(() => simulator.IsEnabled = false);
        Send("sim.realWheels", "1");
        Assert.That(Toasts(), Has.Exactly(1).Contains("Turn the simulator on first"));

        OnHost(() => simulator.IsEnabled = true);
        Send("sim.realWheels", "1");
        Assert.That(Toasts(), Has.Exactly(1).Contains("No steer module is answering"));

        Send("sim.realWheels", "0");
        Assert.That(Toasts(), Has.Length.EqualTo(2), "off is always taken, and says nothing");
    }

    [Test]
    public void With_the_steering_tests_off_it_is_not_taken()
    {
        OnHost(() =>
        {
            _sp.GetRequiredService<ApplicationState>().Simulator.IsEnabled = true;
            _sp.GetRequiredService<ConfigurationStore>().ForkExtras.Off = AgOpenWeb.Models.ForkExtra.SteerTests;
        });
        Send("sim.realWheels", "1");
        Assert.That(Toasts(), Has.None.Contains("No steer module"), "the service was not asked");
    }

    private sealed class ListProvider(List<string> into) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new ListLogger(categoryName, into);
        public void Dispose() { }
    }

    private sealed class ListLogger(string category, List<string> into) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            lock (into) into.Add(category + ": " + formatter(state, exception));
        }
    }
}
