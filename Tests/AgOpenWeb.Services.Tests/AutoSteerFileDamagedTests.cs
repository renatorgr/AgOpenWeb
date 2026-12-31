// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.IO;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Services;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Profile;
using AgOpenWeb.Services.Storage;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace AgOpenWeb.Services.Tests;

/// <summary>
/// The AutoSteer settings (gains, PWM limits, the WAS zero and counts) were written over in place: a power cut while
/// they were saved left half a file, which was read as none with nothing said, so the tractor steered with the
/// defaults, or with the last vehicle's settings when the profile was changed.
/// </summary>
[TestFixture]
public class AutoSteerFileDamagedTests
{
    private string _root = null!;
    private string _vehicles = null!;
    private ConfigurationStore _store = null!;
    private ConfigurationService _config = null!;

    private string FileOf(string vehicle) => Path.Combine(_vehicles, vehicle + ".AutoSteer.json");

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "AgOpenWeb-AutoSteerDamaged-" + Guid.NewGuid().ToString("N"));
        _vehicles = Path.Combine(_root, "Vehicles");
        var tools = Path.Combine(_root, "Tools");
        Directory.CreateDirectory(_vehicles);
        Directory.CreateDirectory(tools);
        var settings = Substitute.For<ISettingsService>();
        settings.Settings.Returns(new AppSettings());
        _store = new ConfigurationStore();
        _config = new ConfigurationService(new TestVehicleProfileService(_vehicles), new TestToolProfileService(tools), settings, _store)
        {
            HeldAtStartWait = TimeSpan.Zero, // each load here may be the first
        };
    }

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    private void Save(string vehicle, int gain, int wasOffset)
    {
        _store.ActiveVehicleProfileName = vehicle;
        _store.AutoSteer.ProportionalGain = gain;
        _store.AutoSteer.WasOffset = wasOffset;
        _config.SaveProfiles(vehicle, "Tool");
    }

    private void CutShort(string vehicle)
    {
        var text = File.ReadAllText(FileOf(vehicle));
        File.WriteAllText(FileOf(vehicle), text[..(text.Length / 2)]);
    }

    private (int Gain, int WasOffset) InUse => (_store.AutoSteer.ProportionalGain, _store.AutoSteer.WasOffset);

    [Test]
    public void A_file_cut_short_by_a_power_cut_is_read_from_its_last_good_copy_and_told()
    {
        Save("Puma", 14, 120);
        Save("Puma", 15, 121);
        CutShort("Puma");
        _store.AutoSteer.ResetToDefaults();   // the next start

        Assert.That(_config.LoadProfiles("Puma", "Tool"), Is.True);

        Assert.That(InUse, Is.EqualTo((14, 120)));
        Assert.That(_config.LastRecovery!.Damaged.Select(f => (f.Label, f.Outcome)),
            Is.EqualTo(new[] { ("AutoSteer settings of the vehicle 'Puma'", LoadOutcome.RecoveredFromBackup) }));

        // a whole file again, so the next start is not told of it a second time
        _store.AutoSteer.ResetToDefaults();
        Assert.That(_config.LoadProfiles("Puma", "Tool"), Is.True);
        Assert.That(InUse, Is.EqualTo((14, 120)));
        Assert.That(_config.LastRecovery, Is.Null);
    }

    [Test]
    public void A_damaged_file_with_no_copy_is_told_and_never_leaves_the_last_vehicles_settings()
    {
        Save("Maxxum", 14, 120);
        Save("Puma", 40, 900);
        CutShort("Maxxum");
        var defaults = new ConfigurationStore().AutoSteer;

        Assert.That(_config.LoadProfiles("Maxxum", "Tool"), Is.True);

        Assert.That(InUse, Is.EqualTo((defaults.ProportionalGain, defaults.WasOffset)));
        Assert.That(_config.LastRecovery!.Damaged.Select(f => f.Outcome), Is.EqualTo(new[] { LoadOutcome.CorruptNoBackup }));
    }

    [Test]
    public void A_display_setting_saved_over_a_damaged_file_keeps_the_steering_of_its_last_good_copy()
    {
        Save("Puma", 14, 120);
        Save("Puma", 15, 121);
        CutShort("Puma");
        _store.AutoSteer.ProportionalGain = 99;   // changed on the page, not sent

        _store.AutoSteer.LineWidth = 5;
        _config.SaveAutoSteerDisplaySettings();

        _store.AutoSteer.ResetToDefaults();
        Assert.That(_config.LoadProfiles("Puma", "Tool"), Is.True);
        Assert.That(InUse, Is.EqualTo((14, 120)));
        Assert.That(_store.AutoSteer.LineWidth, Is.EqualTo(5));
        CutShort("Puma"); // the damaged file did not take the place of the last good copy
        Assert.That(_config.LoadProfiles("Puma", "Tool"), Is.True);
        Assert.That(InUse, Is.EqualTo((14, 120)));
    }

    [Test]
    public void A_display_setting_with_the_file_damaged_and_no_copy_saves_no_steering_not_sent()
    {
        Save("Puma", 14, 120);
        CutShort("Puma");
        string damaged = File.ReadAllText(FileOf("Puma"));
        _store.AutoSteer.ProportionalGain = 99;   // changed on the page, not sent

        _store.AutoSteer.LineWidth = 5;
        _config.SaveAutoSteerDisplaySettings();

        Assert.That(File.ReadAllText(FileOf("Puma")), Is.EqualTo(damaged));
    }

    [Test]
    public void A_tool_not_read_stays_so_when_another_tool_asked_for_does_not_load()
    {
        string tools = Path.Combine(_root, "Tools");
        foreach (double offset in new[] { 0.5, 0.9 })
        {
            _store.Tool.Offset = offset;
            Save("Puma", 14, 120);
        }
        StartWithHeld(Path.Combine(tools, "Tool.json"));
        File.WriteAllText(Path.Combine(tools, "Plough.json"), "{ \"tool\"");

        Assert.That(_config.LoadProfiles("Puma", "Plough"), Is.True);
        Assert.That((_store.ActiveToolProfileName, _store.Tool.Offset), Is.EqualTo(("Tool", 0.5)), "the one before, from its older copy");
        _config.SaveProfiles("Puma", "Tool");

        Assert.That(_config.LoadProfiles("Puma", "Tool"), Is.True);
        Assert.That(_store.Tool.Offset, Is.EqualTo(0.9), "the file as it was");
    }

    [Test]
    public void A_recovered_steering_file_does_not_write_the_tool_in_use_as_one_that_did_not_load()
    {
        Save("Puma", 14, 120);
        Save("Puma", 15, 121);
        CutShort("Puma");
        string plough = Path.Combine(_root, "Tools", "Plough.json");
        File.WriteAllText(plough, "{ \"tool\"");

        Assert.That(_config.LoadProfiles("Puma", "Plough"), Is.True);

        Assert.That(_config.LastRecovery!.AnyRecovered, Is.True);
        Assert.That(File.Exists(plough), Is.False, "the damaged one stays beside, and none is made from another tool's settings");
    }

    [Test]
    public void What_the_load_found_is_told_not_the_look_before_it()
    {
        // Whole, or held, as it was looked at, and damaged as it was read.
        var tools = Substitute.For<IToolProfileService>();
        tools.ToolsDirectory.Returns(Path.Combine(_root, "Tools"));
        tools.Load("Tool", _store).Returns(true);
        var saved = new DateTime(2026, 12, 30, 18, 0, 0);
        tools.LastLoad.Returns(new ProfileFileRead(LoadOutcome.RecoveredFromBackup, saved, false));
        var settings = Substitute.For<ISettingsService>();
        settings.Settings.Returns(new AppSettings());
        Save("Puma", 14, 120);
        var config = new ConfigurationService(new TestVehicleProfileService(_vehicles), tools, settings, _store) { HeldAtStartWait = TimeSpan.Zero };

        Assert.That(config.LoadProfiles("Puma", "Tool"), Is.True);

        var tool = config.LastRecovery!.Damaged.Single();
        Assert.That((tool.Kind, tool.BackupTimestamp), Is.EqualTo((ProfileKind.Tool, (DateTime?)saved)));
    }

    [Test]
    public void A_vehicle_put_back_to_its_defaults_leaves_the_tool_in_use()
    {
        _store.Vehicle.Wheelbase = 2.88;
        _store.Tool.Offset = 0.4;
        _store.Tool.Width = 8;
        _store.NumSections = 3;
        Save("Puma", 14, 120);
        Assert.That(_config.LoadProfiles("Puma", "Tool"), Is.True);

        _config.CreateProfile("Default", vehicle: true, tool: false);
        _config.SaveProfiles("Default", "Tool");

        Assert.That(_store.Vehicle.Wheelbase, Is.Not.EqualTo(2.88));
        Assert.That(_config.LoadProfiles("Puma", "Tool"), Is.True);
        Assert.That((_store.Tool.Offset, _store.Tool.Width, _store.NumSections), Is.EqualTo((0.4, 8.0, 3)));
    }

    [Test]
    public void A_renamed_vehicle_takes_the_last_good_copy_with_it()
    {
        Save("Tractor", 14, 120);
        Save("Tractor", 15, 121);

        Assert.That(_config.RenameVehicleProfile("Tractor", "Puma"), Is.True);

        Assert.That(File.Exists(FileOf("Tractor") + AtomicJsonFile.BackupSuffix), Is.False,
            "a new vehicle of the old name would be read from it");
        CutShort("Puma");
        Assert.That(_config.LoadProfiles("Puma", "Tool"), Is.True);
        Assert.That(InUse, Is.EqualTo((14, 120)));
    }

    /// <summary>A cloud drive or an antivirus holds a file for a moment: it was taken for a damaged one.</summary>
    [Test]
    public void A_file_held_for_a_moment_is_read_not_its_older_copy()
    {
        Save("Puma", 14, 120);
        Save("Puma", 15, 121);
        _store.AutoSteer.ResetToDefaults();
        var held = new FileStream(FileOf("Puma"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var letGo = new Thread(() => { Thread.Sleep(60); held.Dispose(); }) { IsBackground = true };
        letGo.Start();

        var loaded = _config.LoadProfiles("Puma", "Tool");

        letGo.Join();
        Assert.That(loaded, Is.True);
        Assert.That(InUse, Is.EqualTo((15, 121)));
        Assert.That(_config.LastRecovery, Is.Null);
    }

    /// <summary>The next start of the app, another program holding the vehicle's file all along.</summary>
    private void StartWithHeld(string file)
    {
        using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.That(_config.LoadProfiles("Puma", "Tool"), Is.True);
    }

    [Test]
    public void A_file_held_longer_is_neither_set_aside_nor_written_over_and_is_read_when_let_go()
    {
        Save("Puma", 14, 120);
        Save("Puma", 15, 121);
        StartWithHeld(FileOf("Puma"));
        Assert.That(InUse, Is.EqualTo((14, 120)), "its older copy meanwhile");
        Assert.That(_config.LastRecovery!.Damaged.Select(f => f.Held), Is.EqualTo(new[] { true }));

        _config.SaveProfiles("Puma", "Tool");   // the picker saves the pair in use before it loads one
        Assert.That(_config.LoadProfiles("Puma", "Tool"), Is.True);

        Assert.That(InUse, Is.EqualTo((15, 121)));
        Assert.That(Directory.GetFiles(_vehicles, "*.corrupt.*"), Is.Empty);
    }

    [Test]
    public void A_change_made_on_the_older_copy_is_told_as_not_saved_and_the_file_stays()
    {
        Save("Puma", 14, 120);
        Save("Puma", 15, 121);
        StartWithHeld(FileOf("Puma"));

        _store.AutoSteer.NudgeDistance = 7;   // nothing to do with the steering
        _config.SaveAutoSteerDisplaySettings();
        _store.AutoSteer.WasOffset = 300;
        Assert.That(() => _config.SaveProfiles("Puma", "Tool"), Throws.InstanceOf<ProfileNotReadException>());
        Assert.That(_config.RenameVehicleProfile("Puma", "Puma 180"), Is.True);
        Assert.That(() => _config.SaveProfiles("Puma 180", "Tool"), Throws.InstanceOf<ProfileNotReadException>(), "renamed too");

        Assert.That(_config.LoadProfiles("Puma 180", "Tool"), Is.True);
        Assert.That(InUse, Is.EqualTo((15, 121)));
        Assert.That(_config.LastRecovery, Is.Null);
        _store.AutoSteer.WasOffset = 300;
        _config.SaveProfiles("Puma 180", "Tool");   // read, it is saved as any other
    }

    [Test]
    public void A_vehicle_or_tool_file_held_is_not_written_over_either()
    {
        foreach (double at in new[] { 2.5, 2.9 })
        {
            _store.Vehicle.Wheelbase = at;
            _store.Tool.Offset = at == 2.9 ? 0.9 : 0.5;
            Save("Puma", 14, 120);
        }
        foreach (var file in new[] { Path.Combine(_vehicles, "Puma.json"), Path.Combine(_root, "Tools", "Tool.json") })
        {
            StartWithHeld(file);
            _config.SaveProfiles("Puma", "Tool");
            bool vehicle = file.EndsWith("Puma.json");
            if (vehicle) _store.Vehicle.Wheelbase = 1.1; else _store.Tool.Offset = 1.1;
            Assert.That(() => _config.SaveProfiles("Puma", "Tool"), Throws.InstanceOf<ProfileNotReadException>(), file);

            Assert.That(_config.LoadProfiles("Puma", "Tool"), Is.True);
            Assert.That((_store.Vehicle.Wheelbase, _store.Tool.Offset), Is.EqualTo((2.9, 0.9)).Within(1e-9), file);
        }
    }

    [Test]
    public void A_start_waits_for_a_file_let_go_after_a_second()
    {
        Save("Puma", 14, 120);
        Save("Puma", 15, 121);
        _config.HeldAtStartWait = TimeSpan.FromSeconds(20);
        var held = new FileStream(FileOf("Puma"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var letGo = new Thread(() => { Thread.Sleep(1200); held.Dispose(); }) { IsBackground = true };
        letGo.Start();

        var loaded = _config.LoadProfiles("Puma", "Tool");

        letGo.Join();
        Assert.That((loaded, InUse, _config.LastRecovery), Is.EqualTo((true, (15, 121), (ProfileLoadProbe?)null)));
    }

    [Test]
    public void New_from_defaults_leaves_a_file_that_was_only_held()
    {
        _store.Vehicle.Wheelbase = 2.88;
        Save("Puma", 14, 120);
        Save("Puma", 15, 121);
        StartWithHeld(FileOf("Puma"));
        Assert.That(_config.LastRecovery!.HeldText, Does.Contain("AutoSteer settings of the vehicle 'Puma' (in use: an older copy, saved "));

        _config.ResetDamagedToDefaults(_config.LastRecovery!);

        Assert.That(_config.LoadProfiles("Puma", "Tool"), Is.True);
        Assert.That((InUse, _store.Vehicle.Wheelbase), Is.EqualTo(((15, 121), 2.88)));
    }

    [Test]
    public void A_recovered_file_that_cannot_be_written_again_yet_does_not_stop_the_load()
    {
        Save("Puma", 14, 120);
        Save("Puma", 15, 121);
        CutShort("Puma");
        Directory.CreateDirectory(FileOf("Puma") + AtomicJsonFile.TempSuffix);
        int loaded = 0;
        _config.ProfileLoaded += (_, _) => loaded++;

        Assert.That(_config.LoadProfiles("Puma", "Tool"), Is.True);

        Assert.That((InUse, loaded, _store.HasUnsavedChanges), Is.EqualTo(((14, 120), 1, true)));
    }

    [Test]
    public void New_from_defaults_with_only_the_AutoSteer_file_damaged_leaves_the_vehicle_and_the_tool()
    {
        _store.Vehicle.Wheelbase = 2.88;
        _store.Tool.Offset = 0.4;
        Save("Puma", 14, 120);
        Save("Puma", 15, 121);
        CutShort("Puma");
        Assert.That(_config.LoadProfiles("Puma", "Tool"), Is.True);

        _config.ResetDamagedToDefaults(_config.LastRecovery!);
        Assert.That(File.Exists(FileOf("Puma")), Is.True, "saved, not only in use");

        var defaults = new ConfigurationStore().AutoSteer;
        Assert.That(_config.LoadProfiles("Puma", "Tool"), Is.True);
        Assert.That(InUse, Is.EqualTo((defaults.ProportionalGain, defaults.WasOffset)));
        Assert.That((_store.Vehicle.Wheelbase, _store.Tool.Offset), Is.EqualTo((2.88, 0.4)));
    }

    [Test]
    public void A_rename_the_disk_refuses_half_way_leaves_the_file_and_its_copy_under_the_old_name()
    {
        Save("Tractor", 14, 120);
        Save("Tractor", 15, 121);
        Directory.CreateDirectory(Path.Combine(FileOf("Puma"), "in the way")); // the file can't go there, its copy can

        Assert.That(() => _config.RenameVehicleProfile("Tractor", "Puma"), Throws.InstanceOf<IOException>());

        Assert.That(File.Exists(FileOf("Tractor")) && File.Exists(FileOf("Tractor") + AtomicJsonFile.BackupSuffix), Is.True);
        Assert.That(_config.LoadProfiles("Tractor", "Tool"), Is.True);
        Assert.That(InUse, Is.EqualTo((15, 121)));
        Assert.That(_config.LastRecovery, Is.Null);
    }

    [Test]
    public void A_rename_whose_copy_the_disk_refuses_puts_the_file_back()
    {
        Save("Tractor", 14, 120);
        Save("Tractor", 15, 121);
        Directory.CreateDirectory(Path.Combine(FileOf("Puma") + AtomicJsonFile.BackupSuffix, "in the way"));

        Assert.That(() => _config.RenameVehicleProfile("Tractor", "Puma"), Throws.InstanceOf<IOException>());

        Assert.That(File.Exists(FileOf("Puma")), Is.False);
        Assert.That(_config.LoadProfiles("Tractor", "Tool"), Is.True);
        Assert.That(InUse, Is.EqualTo((15, 121)));
    }

    [Test]
    public void A_deleted_vehicles_settings_are_not_the_last_good_copy_of_a_new_one_with_its_name()
    {
        Save("Puma", 14, 120);
        Save("Puma", 15, 121);
        Save("Maxxum", 40, 900);

        Assert.That(_config.DeleteVehicleProfile("Puma"), Is.True);

        Assert.That(Directory.GetFiles(_vehicles, "Puma.AutoSteer*"), Is.Empty);
    }

    [Test]
    public void Settings_the_disk_refuses_are_not_told_as_saved()
    {
        Directory.CreateDirectory(Path.Combine(FileOf("Puma"), "in the way"));

        var outcome = new ProfilesSaveOutcome();
        Assert.That(() => _config.SaveProfiles("Puma", "Tool", outcome), Throws.InstanceOf<IOException>().Or.InstanceOf<UnauthorizedAccessException>());
        Assert.That(outcome.ProfilesWritten, Is.False);
    }

    private sealed class TestVehicleProfileService(string dir) : VehicleProfileService(NullLogger<VehicleProfileService>.Instance, dir);

    private sealed class TestToolProfileService(string dir) : ToolProfileService(NullLogger<ToolProfileService>.Instance, dir);
}
