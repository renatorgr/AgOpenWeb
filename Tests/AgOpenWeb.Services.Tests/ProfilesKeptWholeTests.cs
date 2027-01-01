// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Profile;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace AgOpenWeb.Services.Tests;

/// <summary>
/// A vehicle's or an implement's profile damaged, refused by the disk, short of a setting or written by a newer build
/// costs that profile at most: never another one that is whole, and nothing of the last one in use is left in it.
/// </summary>
[TestFixture]
public class ProfilesKeptWholeTests
{
    private string _root = null!;
    private string _vehicles = null!;
    private string _tools = null!;
    private AppSettings _settings = null!;
    private ConfigurationStore _store = null!;
    private ConfigurationService _config = null!;

    private string Vehicle(string name) => Path.Combine(_vehicles, name + ".json");
    private string Tool(string name) => Path.Combine(_tools, name + ".json");

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "AgOpenWeb-ProfilesWhole-" + Guid.NewGuid().ToString("N"));
        _vehicles = Path.Combine(_root, "Vehicles");
        _tools = Path.Combine(_root, "Tools");
        Directory.CreateDirectory(_vehicles);
        Directory.CreateDirectory(_tools);
        _settings = new AppSettings();
        var service = Substitute.For<ISettingsService>();
        service.Settings.Returns(_settings);
        _store = new ConfigurationStore();
        _config = new ConfigurationService(new TestVehicles(_vehicles), new TestTools(_tools), service, _store)
        {
            HeldAtStartWait = TimeSpan.Zero,
        };
    }

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    private void Save(string vehicle, string tool, double toolOffset)
    {
        _store.ActiveVehicleProfileName = vehicle;
        _store.ActiveToolProfileName = tool;
        _store.Tool.Offset = toolOffset;
        _config.SaveProfiles(vehicle, tool);
    }

    private static JsonNode Read(string path) => JsonNode.Parse(File.ReadAllText(path))!;

    [Test]
    public void New_from_defaults_resets_the_tool_that_was_damaged_not_the_one_in_use()
    {
        Save("Puma", "Plough", 0.3);
        Save("Puma", "Sprayer", 0.9);
        Save("Puma", "Sprayer", 0.9);
        File.WriteAllText(Tool("Plough"), "{ \"tool\"");
        var sprayer = File.ReadAllText(Tool("Sprayer"));
        Assume.That(_config.LoadProfiles("Puma", "Plough"), Is.True);
        Assume.That(_store.ActiveToolProfileName, Is.EqualTo("Sprayer"), "the one before stays in use");

        _config.ResetDamagedToDefaults(_config.LastRecovery!);

        Assert.Multiple(() =>
        {
            Assert.That(File.ReadAllText(Tool("Sprayer")), Is.EqualTo(sprayer), "a whole profile, left as it is");
            Assert.That((double)Read(Tool("Plough"))["tool"]!["offset"]!, Is.Zero, "the damaged one has the defaults");
            Assert.That((_store.ActiveToolProfileName, _settings.LastUsedToolProfile), Is.EqualTo(("Plough", "Plough")), "and is the one asked for");
        });
    }

    [Test]
    public void A_vehicle_reset_the_disk_refuses_leaves_the_tool_in_use_as_it_was()
    {
        _store.NumSections = 3;
        Save("Puma", "Plough", 0.3);
        Directory.CreateDirectory(Vehicle("Default")); // no file can take its place

        Assert.That(() => _config.CreateProfile("Default", vehicle: true, tool: false), Throws.InstanceOf<Exception>());

        Assert.That((_store.Tool.Offset, _store.NumSections), Is.EqualTo((0.3, 3)), "the next save would write the defaults over it");
    }

    [Test]
    public void A_damaged_older_profile_does_not_stop_the_others_from_being_split_nor_the_start()
    {
        WriteCombined("Maxxum", 0.4);
        File.WriteAllText(Vehicle("Broken"), "{ \"vehicle\"");

        Assert.That(() => _config.MigrateV1ProfilesIfNeeded(), Throws.Nothing);

        Assert.That((double)Read(Tool("Maxxum"))["tool"]!["offset"]!, Is.EqualTo(0.4));
    }

    [Test]
    public void An_older_profile_whose_tool_the_disk_refuses_keeps_it_in_its_own_file()
    {
        WriteCombined("Maxxum", 0.4);
        var combined = File.ReadAllText(Vehicle("Maxxum"));
        Directory.CreateDirectory(Tool("Maxxum"));

        _config.MigrateV1ProfilesIfNeeded();

        Assert.That(File.ReadAllText(Vehicle("Maxxum")), Is.EqualTo(combined));
    }

    private void WriteCombined(string name, double toolOffset)
    {
        var store = new ConfigurationStore();
        store.Tool.Offset = toolOffset;
        ProfileJsonServiceV1.Save(_vehicles, name, store);
    }

    [Test]
    public void A_tool_of_a_newer_build_left_as_it_is_leaves_the_change_unsaved()
    {
        Save("Puma", "Plough", 0.3);
        var newer = Read(Tool("Plough"));
        newer["formatVersion"] = HitchMigration.CurrentFormatVersion + 1;
        File.WriteAllText(Tool("Plough"), newer.ToJsonString());
        _store.Tool.Offset = 0.5;
        _store.MarkChanged();

        _config.SaveProfiles("Puma", "Plough");

        Assert.That((double)Read(Tool("Plough"))["tool"]!["offset"]!, Is.EqualTo(0.3));
        Assert.That(_store.HasUnsavedChanges, Is.True);
    }

    // A newer build may write a setting as something else: this build can't read the file, and it is not a damaged one.
    [TestCase(true)]
    [TestCase(false)]
    public void A_newer_builds_profile_this_build_cannot_read_stays_where_it_is(bool tool)
    {
        Save("Puma", "Plough", 0.3);
        Save("Puma", "Plough", 0.3);
        string path = tool ? Tool("Plough") : Vehicle("Puma");
        var newer = Read(path);
        newer["formatVersion"] = HitchMigration.CurrentFormatVersion + 1;
        newer[tool ? "tool" : "vehicle"] = "another shape";
        var text = newer.ToJsonString();
        File.WriteAllText(path, text);

        _config.LoadProfiles("Puma", "Plough");
        _config.SaveProfiles("Puma", "Plough");

        Assert.That(File.Exists(path) ? File.ReadAllText(path) : "(moved aside)", Is.EqualTo(text));
    }

    // Only its receiver part unreadable here: the reader of the first format, which has none, took the rest for one of its
    // own, and gave the tractor that format's hitch.
    [Test]
    public void A_newer_builds_vehicle_is_not_read_as_one_of_the_first_format()
    {
        Save("Puma", "Plough", 0.3);
        var newer = Read(Vehicle("Puma"));
        newer["formatVersion"] = HitchMigration.CurrentFormatVersion + 1;
        newer["gps"] = "another shape";
        File.WriteAllText(Vehicle("Puma"), newer.ToJsonString());
        File.Delete(Vehicle("Puma") + ".bak");

        Assert.That(new TestVehicles(_vehicles).Load("Puma", new ConfigurationStore()), Is.False);
    }

    [Test]
    public void A_profile_whose_version_is_no_number_is_an_older_one_not_an_error()
    {
        File.WriteAllText(Tool("Plough"), "{ \"formatVersion\": \"3\" }");

        Assert.That(HitchMigration.FormatVersionOf(Tool("Plough")), Is.Zero);
    }

    [Test]
    public void A_tool_file_with_no_zones_or_widths_keeps_none_of_the_last_tools()
    {
        _store.NumSections = 4;
        Save("Puma", "Plough", 0);
        var bare = Read(Tool("Plough"));
        bare["tool"]!.AsObject().Remove("zoneRanges");
        bare["sections"]!.AsObject().Remove("widths");
        bare["sections"]!["positions"] = new JsonArray(0.0);
        File.WriteAllText(Tool("Plough"), bare.ToJsonString());
        _store.Tool.ZoneRanges = new[] { 0, 1, 4, 0, 0, 0, 0, 0, 0 };
        for (int i = 0; i < 4; i++) _store.Tool.SetSectionWidth(i, 275);

        Assert.That(_config.LoadProfiles("Puma", "Plough"), Is.True);

        Assert.Multiple(() =>
        {
            Assert.That(_store.Tool.ZoneRanges, Is.EqualTo(new ToolConfig().ZoneRanges));
            for (int i = 0; i < 4; i++)
                Assert.That(_store.Tool.GetSectionWidth(i), Is.EqualTo(_store.Tool.DefaultSectionWidth), $"section {i + 1}");
        });
    }

    // A setting added to the vehicle profile and not to CreateDefaultProfile fails here.
    [Test]
    public void Nothing_a_vehicle_profile_keeps_is_left_from_the_vehicle_in_use()
    {
        _config.CreateProfile("Default", vehicle: true, tool: false);
        var first = File.ReadAllText(Vehicle("Default"));
        var changed = Read(Vehicle("Default"));
        int changes = ChangeNumbersAndChoices(changed);
        changed["vehicle"]!["frontTyre"] = "540/65R38";
        File.WriteAllText(Vehicle("Puma"), changed.ToJsonString());
        Assume.That(_config.LoadProfiles("Puma", "none"), Is.True);
        Assume.That(_store.Connections.IsDualGps, Is.True);
        Assume.That(changes, Is.GreaterThan(30));

        _config.CreateProfile("Default", vehicle: true, tool: false);

        Assert.That(File.ReadAllText(Vehicle("Default")), Is.EqualTo(first));
    }

    private static int ChangeNumbersAndChoices(JsonNode node)
    {
        int n = 0;
        foreach (var (key, value) in node.AsObject().ToList())
        {
            if (key == "formatVersion") continue;
            if (value is JsonObject inner) { n += ChangeNumbersAndChoices(inner); continue; }
            if (value is not JsonValue v) continue;
            JsonNode? other = v.GetValueKind() switch
            {
                JsonValueKind.True => false,
                JsonValueKind.False => true,
                JsonValueKind.Number => v.TryGetValue(out int whole) ? whole + 1 : v.GetValue<double>() + 0.1,
                _ => null,
            };
            if (other == null) continue;
            node[key] = other;
            n++;
        }
        return n;
    }

    [Test]
    public void AgOpenGPS_vehicles_are_listed_whatever_the_case_of_their_ending_and_not_their_other_files()
    {
        foreach (var name in new[] { "Tractor.xml", "Combine.XML", "Tractor.tool.xml", "Tractor.env.xml" })
            File.WriteAllText(Path.Combine(_vehicles, name), "<x/>");

        Assert.That(new TestVehicles(_vehicles).GetAvailableProfiles(), Is.EqualTo(new[] { "Combine", "Tractor" }));
    }

    [Test]
    public void Settings_reset_know_the_fields_folder_at_once()
    {
        var settings = new SettingsService(_root);

        settings.ResetToDefaults();

        Assert.That(settings.Settings.FieldsDirectory, Is.Not.Empty);
    }

    private sealed class TestVehicles(string dir) : VehicleProfileService(NullLogger<VehicleProfileService>.Instance, dir);

    private sealed class TestTools(string dir) : ToolProfileService(NullLogger<ToolProfileService>.Instance, dir);
}
