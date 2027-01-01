// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models;
using AgOpenWeb.RemoteWiring;
using AgOpenWeb.Services;
using AgOpenWeb.Services.FromAgOpenGps;
using AgOpenWeb.Services.Interfaces;
using NSubstitute;

namespace AgOpenWeb.ViewModels.Tests;

/// <summary>File › Import from AgOpenGPS (fork only): its commands as the page sends them, given to the service.</summary>
[TestFixture]
public class AgOpenGpsImportCommandTests
{
    private string _base = null!;
    private readonly List<string> _told = new();
    private AgOpenGpsImportService _import = null!;

    [SetUp]
    public void SetUp()
    {
        _base = Path.Combine(Path.GetTempPath(), "aow-aogcmd-" + Guid.NewGuid().ToString("N"));
        foreach (var field in new[] { "Olival", "Vinha" })
        {
            string dir = Path.Combine(_base, "AgOpenGPS", "Fields", field);
            Directory.CreateDirectory(dir);
            File.WriteAllLines(Path.Combine(dir, "Field.txt"), new[]
            {
                "2026-04-02 10:30:00", "$FieldDir", field, "$Offsets", "0,0", "Convergence", "0", "StartFix", "38.5,-8.1",
            });
        }
        _settings = Substitute.For<ISettingsService>();
        _settings.Settings.Returns(new AppSettings { FieldsDirectory = Path.Combine(_base, "AgOpenWeb", "Fields") });
        _told.Clear();
        _import = Import(_base + "-nowhere");
    }

    private ISettingsService _settings = null!;

    private AgOpenGpsImportService Import(string place)
    {
        var vehicles = Substitute.For<IVehicleProfileService>();
        vehicles.GetAvailableProfiles().Returns(new List<string>());
        var tools = Substitute.For<IToolProfileService>();
        tools.GetAvailableProfiles().Returns(new List<string>());
        return new AgOpenGpsImportService(new AgOpenWeb.Services.Threading.InlineUiDispatcher(), Substitute.For<IConfigurationService>(), vehicles, tools,
            new FieldService(), _settings, dataRoot: Path.Combine(_base, "AgOpenWeb"), places: new[] { place }, worker: job => job());
    }

    [TearDown]
    public void TearDown() { try { Directory.Delete(_base, true); } catch { } }

    private void Send(string cmd, string arg = "", bool autoSteerOn = false) =>
        RemoteServerWiring.AgOpenGpsImportCommand(_import, _told.Add, cmd, arg, autoSteerOn);

    private string List => System.Text.Json.JsonDocument.Parse(_import.Snapshot.Json).RootElement.GetProperty("list").GetRawText();

    private string[] Fields => Directory.Exists(Path.Combine(_base, "AgOpenWeb", "Fields"))
        ? Directory.GetDirectories(Path.Combine(_base, "AgOpenWeb", "Fields")).Select(d => Path.GetFileName(d)!).ToArray() : Array.Empty<string>();

    [Test]
    public void A_folder_looked_at_and_one_field_ticked_comes_in()
    {
        Send("aogimport.open");
        Assert.That(_import.Snapshot.Json, Does.Contain("\"stage\":\"none\""));
        Send("aogimport.look", _base);
        Assert.That(_import.Snapshot.Json, Does.Contain("\"stage\":\"listed\"").And.Contain("Olival").And.Contain("Vinha"));
        Send("aogimport.run", List + ";1");
        Assert.That(Fields, Is.EqualTo(new[] { "Vinha" }));
        Assert.That(_told, Is.Empty);
        Send("aogimport.close");
        Assert.That(_import.Snapshot.Json, Does.Contain("\"stage\":\"none\""));
    }

    private bool Offer => System.Text.Json.JsonDocument.Parse(_import.Snapshot.Json).RootElement.GetProperty("offer").GetBoolean();

    [Test]
    public void A_screen_takes_the_offer_of_a_first_start_and_the_folder_is_read_for_it()
    {
        _import = Import(_base);
        _import.Start();
        Assert.That(Offer, Is.True);
        Send("aogimport.offer");
        Assert.That(_import.Snapshot.Json, Does.Contain("\"stage\":\"listed\"").And.Contain("\"byItself\":true").And.Contain("\"offer\":false"));
        Assert.That(_told, Is.Empty);
    }

    [Test]
    public void Opened_by_the_operator_with_AutoSteer_on_it_is_refused_and_not_offered_again()
    {
        _import = Import(_base);
        _import.Start();
        Send("aogimport.open", autoSteerOn: true);
        Assert.That(_told, Is.EqualTo(new[] { "Turn AutoSteer off before importing." }));
        Assert.That(Offer, Is.False);
        Assert.That(_settings.Settings.AgOpenGpsImportOffered, Is.True);
    }

    [Test]
    public void With_AutoSteer_on_or_a_choice_that_does_not_read_nothing_comes_in()
    {
        Send("aogimport.look", _base);
        Send("aogimport.run", List + ";0", autoSteerOn: true);
        Assert.That(_told.Single(), Does.Contain("AutoSteer"));
        foreach (var bad in new[] { "", List, "x;0", List + ";a,-3,99", List + ";0;1", "7;0" }) Send("aogimport.run", bad);
        Assert.That(Fields, Is.Empty);
    }

    [Test]
    public void With_AutoSteer_on_no_folder_is_read_and_closing_still_lets_the_list_go()
    {
        Send("aogimport.look", _base, autoSteerOn: true);
        Send("aogimport.open", autoSteerOn: true);
        Assert.That(_import.Snapshot.Json, Does.Contain("\"stage\":\"none\""));
        Assert.That(_told, Is.EqualTo(new[] { "Turn AutoSteer off before importing.", "Turn AutoSteer off before importing." }));
        Send("aogimport.look", _base);
        Send("aogimport.close", autoSteerOn: true);
        Assert.That(_import.Snapshot.Json, Does.Contain("\"stage\":\"none\""));
    }
}
