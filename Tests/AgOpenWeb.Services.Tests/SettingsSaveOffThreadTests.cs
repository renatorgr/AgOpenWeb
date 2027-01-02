// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;

namespace AgOpenWeb.Services.Tests;

/// <summary>
/// The settings file is written off the caller's thread (#1245). The page's setting commands save on the
/// host loop, and on an SD card the write and its fsync can take a second while the card erases: the loop
/// did nothing else meanwhile, the AutoSteer off button included. Here the scratch file is a named pipe,
/// so the write lasts until the test reads it.
/// </summary>
[TestFixture]
public class SettingsSaveOffThreadTests
{
    private string _dir = null!;

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), "aow-settings-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    [TearDown]
    public void TearDown() { try { Directory.Delete(_dir, true); } catch { } }

    [Test]
    public async Task Save_returns_while_the_file_is_still_being_written()
    {
        if (OperatingSystem.IsWindows()) Assert.Ignore("named pipes in the file system (mkfifo) are Unix only");
        string scratch = Path.Combine(_dir, "appsettings.json.tmp");
        using (var made = Process.Start(new ProcessStartInfo("mkfifo") { ArgumentList = { scratch } })!) made.WaitForExit();

        var settings = new SettingsService(_dir);
        settings.Settings.FieldsDirectory = "/fields/written-off-the-loop";
        var save = Task.Run(settings.Save);
        bool returned = save.Wait(TimeSpan.FromSeconds(2));

        // The write ends here, whatever the result above. Read by cat: a FileStream of this process takes the
        // file's lock, and the save holds it once it has the pipe open, so the read failed whenever the save
        // opened the pipe first (a Linux runner, now and then).
        using (var cat = Process.Start(new ProcessStartInfo("cat") { ArgumentList = { scratch }, RedirectStandardOutput = true })!)
        {
            await cat.StandardOutput.ReadToEndAsync();
            await cat.WaitForExitAsync();
        }
        // (What reaches the pipe differs: on Linux the scratch file's lock or fsync fails on a pipe once it is
        // open. A_load_after_a_save_reads_what_was_saved checks the content.)

        Assert.Multiple(() =>
        {
            Assert.That(returned, Is.True, "Save waited for the settings file to be written");
            Assert.That(((AgOpenWeb.Services.Interfaces.ISettingsService)settings).FlushWrites(TimeSpan.FromSeconds(5)), Is.True,
                "and the write it handed off ends");
        });
    }

    // Reset All Settings saves the defaults and loads them: with the disk held up, the file was the one before.
    [Test]
    public async Task A_load_while_the_last_save_is_still_being_written_keeps_what_is_in_use()
    {
        if (OperatingSystem.IsWindows()) Assert.Ignore("named pipes in the file system (mkfifo) are Unix only");
        var settings = new SettingsService(_dir) { PendingWriteWait = TimeSpan.FromMilliseconds(200) };
        settings.Settings.LastUsedVehicleProfile = "Case Puma";
        Assume.That(((AgOpenWeb.Services.Interfaces.ISettingsService)settings).SaveNow(TimeSpan.FromSeconds(5)), Is.True);
        string scratch = Path.Combine(_dir, "appsettings.json.tmp");
        File.Delete(scratch);
        using (var made = Process.Start(new ProcessStartInfo("mkfifo") { ArgumentList = { scratch } })!) made.WaitForExit();
        settings.ResetToDefaults();
        settings.Save();

        settings.Load();

        string? used = settings.Settings.LastUsedVehicleProfile;
        using (var cat = Process.Start(new ProcessStartInfo("cat") { ArgumentList = { scratch }, RedirectStandardOutput = true })!)
        {
            await cat.StandardOutput.ReadToEndAsync();
            await cat.WaitForExitAsync();
        }
        Assert.That(used, Is.Not.EqualTo("Case Puma"), "the settings reset, not the ones on the disk before");
    }

    [Test]
    public void A_load_after_a_save_reads_what_was_saved()
    {
        var settings = new SettingsService(_dir);
        Directory.CreateDirectory(Path.Combine(_dir, "Fields"));
        settings.Settings.FieldsDirectory = Path.Combine(_dir, "Fields");
        settings.Settings.LastUsedVehicleProfile = "Fendt 312";
        Assert.That(settings.Save(), Is.True);

        var again = new SettingsService(_dir);
        Assert.That(((AgOpenWeb.Services.Interfaces.ISettingsService)settings).FlushWrites(TimeSpan.FromSeconds(5)), Is.True);
        Assert.That(again.Load(), Is.True);
        Assert.That(again.Settings.LastUsedVehicleProfile, Is.EqualTo("Fendt 312"));

        settings.Settings.LastUsedVehicleProfile = "Case Puma";
        settings.Save();
        settings.Load(); // waits for its own save
        Assert.That(settings.Settings.LastUsedVehicleProfile, Is.EqualTo("Case Puma"));
    }

    /// <summary>Its older copy was used at once, and the next save wrote it over the newer file.</summary>
    [Test]
    public void A_load_waits_for_a_file_another_program_holds_for_a_moment()
    {
        var settings = new SettingsService(_dir);
        foreach (var vehicle in new[] { "Case Puma", "Maxxum" })
        {
            settings.Settings.LastUsedVehicleProfile = vehicle;
            Assert.That(settings.SaveNow(TimeSpan.FromSeconds(5)), Is.True);
        }
        var held = new FileStream(Path.Combine(_dir, "appsettings.json"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var letGo = Task.Delay(1500).ContinueWith(_ => held.Dispose());

        var again = new SettingsService(_dir);
        Assert.That(again.Load(), Is.True);

        letGo.Wait();
        Assert.That(again.Settings.LastUsedVehicleProfile, Is.EqualTo("Maxxum"));
    }

    [Test]
    public void SaveNow_says_whether_the_disk_took_the_file()
    {
        // Fork only: a caller that tells the operator when a value will be lost at the next start. Save only hands the
        // write on, and says true whatever the disk does with it.
        var settings = new SettingsService(_dir);
        Assert.That(settings.SaveNow(TimeSpan.FromSeconds(5)), Is.True);

        string scratch = Path.Combine(_dir, "appsettings.json.tmp");
        Directory.CreateDirectory(scratch); // the file written aside can't be
        Assert.That(settings.Save(), Is.True);
        Assert.That(settings.SaveNow(TimeSpan.FromSeconds(5)), Is.False);

        Directory.Delete(scratch);
        Assert.That(settings.SaveNow(TimeSpan.FromSeconds(5)), Is.True, "and again once it can");
    }

    [Test]
    public void A_save_the_disk_refuses_is_told_once_until_one_is_taken_again()
    {
        // Every setting of this computer looked saved with the disk full: only save_error.txt had it (CodeRabbit on fork #913).
        var settings = new SettingsService(_dir);
        var told = new List<string>();
        settings.NotSaved += text => { lock (told) told.Add(text); };
        void Save() { settings.Save(); settings.FlushWrites(TimeSpan.FromSeconds(5)); }

        string scratch = Path.Combine(_dir, "appsettings.json.tmp");
        Directory.CreateDirectory(scratch); // the file written aside can't be
        Save();
        Save();
        Assert.That(told, Has.Count.EqualTo(1));
        Assert.That(told[0], Does.Contain("could not be saved").And.Not.Contain(_dir), "the folder is not named on a screen");

        Directory.Delete(scratch);
        Save();
        Directory.CreateDirectory(scratch);
        Save();
        Assert.That(told, Has.Count.EqualTo(2), "refused again after one that was taken");
    }

    [Test]
    public void A_save_refused_before_anyone_listens_is_told_to_the_first_who_does()
    {
        // The profiles load, and save, before the screen's messages are joined: refused then, nothing was told all day.
        var settings = new SettingsService(_dir);
        string scratch = Path.Combine(_dir, "appsettings.json.tmp");
        Directory.CreateDirectory(scratch); // the file written aside can't be
        Assume.That(settings.SaveNow(TimeSpan.FromSeconds(5)), Is.False);
        var told = new List<string>();

        settings.NotSaved += told.Add;
        settings.SaveNow(TimeSpan.FromSeconds(5));
        Assert.That(told, Has.Count.EqualTo(1), "told once");

        Directory.Delete(scratch);
        Assume.That(settings.SaveNow(TimeSpan.FromSeconds(5)), Is.True);
        Directory.CreateDirectory(scratch);
        settings.SaveNow(TimeSpan.FromSeconds(5));
        Assert.That(told, Has.Count.EqualTo(2), "and again after one was taken");
    }

    [Test]
    public void A_save_refused_and_then_taken_before_anyone_listens_is_not_told()
    {
        var settings = new SettingsService(_dir);
        string scratch = Path.Combine(_dir, "appsettings.json.tmp");
        Directory.CreateDirectory(scratch);
        Assume.That(settings.SaveNow(TimeSpan.FromSeconds(5)), Is.False);
        Directory.Delete(scratch);
        Assume.That(settings.SaveNow(TimeSpan.FromSeconds(5)), Is.True);
        var told = new List<string>();

        settings.NotSaved += told.Add;

        Assert.That(told, Is.Empty);
    }
}
