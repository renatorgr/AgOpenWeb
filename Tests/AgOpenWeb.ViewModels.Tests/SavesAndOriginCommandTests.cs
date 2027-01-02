// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.IO;
using AgOpenWeb.Models.Ntrip;
using AgOpenWeb.Models.State;
using AgOpenWeb.RemoteWiring;
using AgOpenWeb.Services;
using AgOpenWeb.Services.Interfaces;
using NSubstitute;

namespace AgOpenWeb.ViewModels.Tests;

/// <summary>
/// Two commands of a screen (CodeRabbit on fork #913): an NTRIP profile the disk refuses is told and leaves the
/// connection as it is in the file, and a new field takes the GPS position when one of its two numbers is exactly 0.
/// </summary>
[TestFixture]
[NonParallelizable] // ConfigurationStore.Instance
public class SavesAndOriginCommandTests
{
    private string _dir = null!;
    private MainViewModelBuilder _b = null!;
    private MainViewModel _vm = null!;
    private INtripProfileService _profiles = null!;
    private readonly List<string> _told = new();

    private sealed class Inline : IUiDispatcher
    {
        public bool CheckAccess() => true;
        public void Post(Action action, UiDispatcherPriority priority = UiDispatcherPriority.Default) => action();
        public Task InvokeAsync(Action action, UiDispatcherPriority priority = UiDispatcherPriority.Default)
        {
            action();
            return Task.CompletedTask;
        }
    }

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), "aow-origin-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _b = new MainViewModelBuilder();
        _b.SettingsService.Settings.FieldsDirectory = _dir;
        _vm = _b.Build();
        _told.Clear();
        _vm.FailureReported += _told.Add;
        _profiles = _b.NtripProfileService;
    }

    [TearDown]
    public void TearDown() { try { Directory.Delete(_dir, true); } catch { } }

    private void Send(string cmd, string arg) =>
        RemoteServerWiring.ApplyNtripCommand(_profiles, new ApplicationState(), new Inline(), cmd, arg, _vm);

    [TestCase("ntrip.delete", "a")]
    [TestCase("ntrip.setDefault", "a")]
    [TestCase("ntrip.save", "a\tRTK\tnew.example\t2101\tM1\tme\tpw\t1\t0\t")]
    public void A_profile_the_disk_refuses_is_told_and_not_connected_with(string cmd, string arg)
    {
        var profile = new NtripProfile { Id = "a", Name = "RTK", CasterHost = "old.example", CasterPort = 2101, MountPoint = "M1" };
        _profiles.Profiles.Returns(new[] { profile });
        _profiles.SaveProfileAsync(Arg.Any<NtripProfile>()).Returns(Task.FromException(new IOException("/home/me/AgOpenWeb/x.json")));
        _profiles.DeleteProfileAsync(Arg.Any<string>()).Returns(Task.FromException(new IOException("/home/me/AgOpenWeb/x.json")));
        _profiles.SetDefaultProfileAsync(Arg.Any<string>()).Returns(Task.FromException(new IOException("/home/me/AgOpenWeb/x.json")));
        _b.NtripService.IsActive.Returns(true);
        _vm.NtripCasterAddress = "old.example";
        _vm.NtripCasterPort = 2101;
        _vm.NtripMountPoint = "M1";

        Send(cmd, arg);

        Assert.That(_told, Is.EqualTo(new[] { "Not saved: the disk refused it" }));
        Assert.That(_vm.NtripCasterAddress, Is.EqualTo("old.example"), "the corrections stay on the caster in the file");
    }

    [TestCase(51.0, 0.0)]
    [TestCase(0.0, 30.0)]
    public void A_new_field_at_exactly_0_degrees_one_way_is_where_the_tractor_is(double lat, double lon)
    {
        _vm.Latitude = lat;
        _vm.Longitude = lon;

        RemoteServerWiring.ApplyFieldCommand(_vm, "field.new", "Greenwich");

        Assert.That((_vm.NewFieldLatitude, _vm.NewFieldLongitude), Is.EqualTo((lat, lon)));
        var origin = Services.GeoJson.GeoJsonFieldService.Load(Path.Combine(_dir, "Greenwich")).field.Origin;
        Assert.That((origin.Latitude, origin.Longitude), Is.EqualTo((lat, lon)), "and in the field made");
    }
}
