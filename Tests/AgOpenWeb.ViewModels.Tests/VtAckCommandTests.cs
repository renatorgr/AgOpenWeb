// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models.Configuration;
using AgOpenWeb.RemoteServer;
using AgOpenWeb.RemoteWiring;
using AgOpenWeb.Services;
using AgOpenWeb.Services.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace AgOpenWeb.ViewModels.Tests;

/// <summary>
/// The VT card's keys through the command handler the wiring registers on the web server: the terminal's own ACK key for
/// an alarm (<c>vt.key|0,a,0,p</c>) beside the implement's soft keys and buttons. Nothing is started. Fork only.
/// </summary>
[TestFixture, NonParallelizable] // the backend's state lease sets the statics (ConfigurationStore.Instance)
public class VtAckCommandTests
{
    [Test]
    public void The_ACK_key_of_the_card_reaches_the_terminal_and_the_other_keys_go_as_before()
    {
        string? rootBefore = Environment.GetEnvironmentVariable(AppDataRoot.EnvVar);
        string root = Directory.CreateTempSubdirectory("aow-vtack-").FullName;
        Environment.SetEnvironmentVariable(AppDataRoot.EnvVar, root); // not the developer's own settings
        var vt = Substitute.For<IVirtualTerminalService>();
        try
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddBackendServices();
            services.AddSingleton<ILocalNetworkInfoProvider, SystemLocalNetworkInfoProvider>();
            services.AddSingleton<AgOpenWeb.Services.Network.INetworkWatcher, AgOpenWeb.Services.Network.NetworkWatcher>();
            services.AddSingleton<IBatteryService, AgOpenWeb.Services.Battery.NullBatteryService>();
            services.AddSingleton(vt);
            using var sp = services.BuildServiceProvider();
            sp.GetRequiredService<ISettingsService>().Load();
            sp.GetRequiredService<IConfigurationService>().LoadAppSettings();
            WebBackend.WireCrossServices(sp);
            var host = sp.GetRequiredService<IUiDispatcher>();
            void OnHost(Action a) => Assert.That(host.InvokeAsync(a).Wait(TimeSpan.FromSeconds(10)), Is.True, "the host loop answers");
            var server = new RemoteServerHost();
            OnHost(() => RemoteServerWiring.Wire(server, sp.GetRequiredService<MainViewModel>(), sp,
                sp.GetRequiredService<IConfigurationService>(), Substitute.For<IBoundaryImageryCapture>()));
            var handler = (Action<string, string>)typeof(RemoteServerHost)
                .GetField("_commandHandler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .GetValue(server)!;
            void Send(string arg) { handler("vt.key", arg); OnHost(() => { }); }

            Send("0,a,0,p");
            Send("0,a,0,r");
            Send("1,a,0,a");
            Send("0,s,5000,p");
            Send("0,b,6000,r");

            Received.InOrder(() =>
            {
                vt.AcknowledgeAlarm(0, VtKeyAction.Press);
                vt.AcknowledgeAlarm(0, VtKeyAction.Release);
                vt.AcknowledgeAlarm(1, VtKeyAction.Abort);
                vt.Key(0, false, 5000, VtKeyAction.Press);
                vt.Key(0, true, 6000, VtKeyAction.Release);
            });
        }
        finally
        {
            BugReportRemote.Stop();
            AgShareRemote.Ui = null;
            Environment.SetEnvironmentVariable(AppDataRoot.EnvVar, rootBefore);
            try { Directory.Delete(root, true); } catch { }
            ConfigurationStore.SetInstance(new ConfigurationStore());
        }
    }
}
