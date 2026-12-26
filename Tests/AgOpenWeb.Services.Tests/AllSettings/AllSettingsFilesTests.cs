// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Text;
using AgOpenWeb.Services.AllSettings;

namespace AgOpenWeb.Services.Tests.AllSettings;

/// <summary>
/// View All Settings saved as a picture or as text (fork only): only a PNG or a text file, by a name with no path in
/// it, never over a file already there, and read back by that name alone.
/// </summary>
[TestFixture]
public class AllSettingsFilesTests
{
    private string _root = null!;

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "aow-allsettings-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private static readonly byte[] Png = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3 };

    [TestCase("AllSettings_Puma 180_Gaspardo Diretta_2026-12-26_1837.png",
        ExpectedResult = "AllSettings_Puma 180_Gaspardo Diretta_2026-12-26_1837.png")]
    [TestCase("Barra pulverizador (8 m).TXT", ExpectedResult = "Barra pulverizador (8 m).txt")]
    [TestCase("Pulverização.txt", ExpectedResult = "Pulverização.txt")]
    [TestCase("../../appsettings.png", ExpectedResult = "_.._appsettings.png")]
    [TestCase("..\\..\\x.txt", ExpectedResult = "_.._x.txt")]
    [TestCase("/etc/passwd.txt", ExpectedResult = "_etc_passwd.txt")]
    [TestCase("a:b*c?.png", ExpectedResult = "a_b_c_.png")]
    [TestCase(".hidden.txt", ExpectedResult = "hidden.txt")]
    [TestCase("CON.txt", ExpectedResult = "_CON.txt")]
    [TestCase("com1.png", ExpectedResult = "_com1.png")]
    [TestCase("settings.json", ExpectedResult = null)]
    [TestCase("settings.png.exe", ExpectedResult = null)]
    [TestCase("noextension", ExpectedResult = null)]
    [TestCase(".png", ExpectedResult = null)]
    [TestCase("///.txt", ExpectedResult = null)]
    [TestCase("", ExpectedResult = null)]
    [TestCase(null, ExpectedResult = null)]
    public string? A_name_is_kept_with_no_path_and_only_as_a_picture_or_text(string? name) => AllSettingsFiles.SafeName(name);

    [Test]
    public void A_long_name_is_cut_and_keeps_its_extension()
    {
        string safe = AllSettingsFiles.SafeName(new string('a', 300) + ".txt")!;
        Assert.That(safe, Has.Length.EqualTo(AllSettingsFiles.MaxNameChars + 4));
        Assert.That(safe, Does.EndWith(".txt"));
    }

    [Test]
    public void A_file_is_saved_in_the_AllSettings_folder_and_never_over_one_already_there()
    {
        byte[] text = Encoding.UTF8.GetBytes("[Vehicle]\r\nWheelbase: 2.7 m\r\n");
        var first = AllSettingsFiles.Save(_root, "AllSettings.txt", text);
        var second = AllSettingsFiles.Save(_root, "AllSettings.txt", Encoding.UTF8.GetBytes("second"));
        var third = AllSettingsFiles.Save(_root, "AllSettings.txt", Encoding.UTF8.GetBytes("third"));
        Assert.Multiple(() =>
        {
            Assert.That(first, Is.EqualTo((AllSettingsFiles.Refusal.None, "AllSettings.txt")));
            Assert.That(second, Is.EqualTo((AllSettingsFiles.Refusal.None, "AllSettings_2.txt")));
            Assert.That(third, Is.EqualTo((AllSettingsFiles.Refusal.None, "AllSettings_3.txt")));
            Assert.That(File.ReadAllBytes(Path.Combine(_root, AllSettingsFiles.Folder, "AllSettings.txt")), Is.EqualTo(text));
            Assert.That(File.ReadAllText(Path.Combine(_root, AllSettingsFiles.Folder, "AllSettings_2.txt")), Is.EqualTo("second"));
        });
    }

    [Test]
    public void A_picture_must_be_a_png_and_nothing_empty_too_large_or_badly_named_is_saved()
    {
        Assert.Multiple(() =>
        {
            Assert.That(AllSettingsFiles.Save(_root, "a.png", Png).Refusal, Is.EqualTo(AllSettingsFiles.Refusal.None));
            Assert.That(AllSettingsFiles.Save(_root, "b.png", Encoding.UTF8.GetBytes("<html>")),
                Is.EqualTo((AllSettingsFiles.Refusal.NotPng, (string?)null)));
            Assert.That(AllSettingsFiles.Save(_root, "c.txt", Array.Empty<byte>()),
                Is.EqualTo((AllSettingsFiles.Refusal.Empty, (string?)null)));
            Assert.That(AllSettingsFiles.Save(_root, "d.txt", new byte[AllSettingsFiles.MaxBytes + 1]),
                Is.EqualTo((AllSettingsFiles.Refusal.TooLarge, (string?)null)));
            Assert.That(AllSettingsFiles.Save(_root, "e.html", Png), Is.EqualTo((AllSettingsFiles.Refusal.Name, (string?)null)));
            Assert.That(Directory.GetFiles(Path.Combine(_root, AllSettingsFiles.Folder)), Has.Length.EqualTo(1));
        });
    }

    [Test]
    public void A_file_is_read_back_by_its_own_name_only()
    {
        AllSettingsFiles.Save(_root, "AllSettings.png", Png);
        File.WriteAllText(Path.Combine(_root, "appsettings.json"), "{}");
        File.WriteAllText(Path.Combine(_root, AllSettingsFiles.Folder, "notes.json"), "{}");
        Assert.Multiple(() =>
        {
            Assert.That(AllSettingsFiles.PathOf(_root, "AllSettings.png"),
                Is.EqualTo(Path.Combine(_root, AllSettingsFiles.Folder, "AllSettings.png")));
            Assert.That(AllSettingsFiles.PathOf(_root, "Missing.png"), Is.Null);
            Assert.That(AllSettingsFiles.PathOf(_root, "../appsettings.json"), Is.Null);
            Assert.That(AllSettingsFiles.PathOf(_root, "..\\appsettings.json"), Is.Null);
            Assert.That(AllSettingsFiles.PathOf(_root, "notes.json"), Is.Null, "a file the page never saves");
            Assert.That(AllSettingsFiles.PathOf(_root, null), Is.Null);
        });
    }
}
