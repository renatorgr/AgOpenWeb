// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Services;
using AgOpenWeb.Services.GeoJson;
using AgOpenWeb.Services.YouTurn;

namespace AgOpenWeb.ViewModels.Tests;

/// <summary>
/// A field whose field.geojson is damaged (a power cut) opened as an empty field at the last field's place with nothing
/// said, and its close saved that: with a copy of the save before it opens from it and says so, with none it does not open.
/// </summary>
[TestFixture]
[NonParallelizable] // ConfigurationStore is a singleton
public class DamagedFieldTests
{
    private string _dir = null!;
    private readonly List<string> _told = new();
    private MainViewModel _vm = null!;
    private string FieldFile => Path.Combine(_dir, "field.geojson");

    [SetUp]
    public void SetUp()
    {
        ConfigurationStore.SetInstance(new ConfigurationStore());
        _dir = Path.Combine(Path.GetTempPath(), "aow-damaged-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        GeoJsonFieldService.Save(new Field { Name = "F", DirectoryPath = _dir, Origin = new Position { Latitude = 52, Longitude = 5 } }, null);
        _told.Clear();
        _vm = new MainViewModelBuilder { FieldService = new FieldService() }.Build();
        _vm.FailureReported += _told.Add;
    }

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(_dir, true); } catch { }
        ConfigurationStore.SetInstance(new ConfigurationStore());
    }

    [Test]
    public async Task With_a_copy_of_the_save_before_the_field_opens_from_it_and_says_so()
    {
        GeoJsonFieldService.SaveFlags(_dir, Array.Empty<Flag>()); // a second save: the first is the copy
        File.WriteAllText(FieldFile, "");

        await _vm.OpenFieldAsync(_dir, "F");

        Assert.That(_vm.IsFieldOpen, Is.True);
        Assert.That(_vm.State.Field.OriginLatitude, Is.EqualTo(52).Within(1e-9));
        Assert.That(_told, Has.Some.Contains("damaged"));
    }

    [Test]
    public async Task With_no_copy_the_field_is_not_opened_nor_saved_anew()
    {
        File.WriteAllText(FieldFile, "{ \"type\": \"Fea");

        await _vm.OpenFieldAsync(_dir, "F");
        await _vm.OpenFieldAsync(_dir, "F"); // nor the second time, with no origin to make it at

        Assert.Multiple(() =>
        {
            Assert.That(_vm.IsFieldOpen, Is.False);
            Assert.That(_told, Has.Some.Contains("damaged"));
            Assert.That(File.Exists(FieldFile), Is.False, "no empty field in its place");
            Assert.That(File.ReadAllText(Directory.GetFiles(_dir, "field.geojson.corrupt.*").Single()), Is.EqualTo("{ \"type\": \"Fea"));
        });
    }

    /// <summary>The field list reads each field's origin and area: it set the damaged file aside with nothing said, and the
    /// field then opened as one with no file, empty, at the origin it was made with.</summary>
    [Test]
    public async Task Looked_at_by_the_field_list_first_the_damage_is_still_told()
    {
        File.WriteAllText(Path.Combine(_dir, "field.origin"), "52.0,5.0");
        File.WriteAllText(FieldFile, "{ \"type\": \"Fea");
        Assert.That(() => new FieldService().PeekField(_dir), Throws.InstanceOf<InvalidDataException>());
        Assert.That(File.Exists(FieldFile), Is.True, "a look changes nothing");

        await _vm.OpenFieldAsync(_dir, "F");

        Assert.That(_vm.IsFieldOpen, Is.False);
        Assert.That(_told, Has.Some.Contains("damaged"));

        await _vm.OpenFieldAsync(_dir, "F"); // told: a new field now, where it was made
        Assert.That((_vm.IsFieldOpen, _vm.State.Field.OriginLatitude, _vm.State.Field.OriginLongitude), Is.EqualTo((true, 52.0, 5.0)));
    }

    [Test]
    public async Task A_small_file_held_as_the_field_opens_is_told_and_the_close_does_not_say_it_again()
    {
        string skip = Path.Combine(_dir, UTurnSkipFileService.FileName);
        UTurnSkipFileService.Save(_dir, new UTurnSkipFileService.Choice(1, 2));
        using (new FileStream(skip, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            await _vm.OpenFieldAsync(_dir, "F");
        Assert.That(_told, Has.Some.Contains(UTurnSkipFileService.FileName));
        _told.Clear();

        await _vm.CloseFieldAsync();

        Assert.That(_told, Is.Empty);
        Assert.That(UTurnSkipFileService.Load(_dir), Is.EqualTo(new UTurnSkipFileService.Choice(1, 2)));
    }

    /// <summary>One file refused threw past the job's end: still in use, it was saved into the next field opened.</summary>
    [TestCase("TramConfig.json")]
    [TestCase("jobs/Sowing/job.json")]
    public async Task A_job_ends_with_its_field_whatever_the_disk_refuses(string refused)
    {
        var jobs = new JobService(() => Path.GetDirectoryName(_dir)!);
        _vm = new MainViewModelBuilder { FieldService = new FieldService(), JobService = jobs }.Build();
        _vm.FailureReported += _told.Add;
        await _vm.OpenFieldAsync(_dir, Path.GetFileName(_dir));
        jobs.CreateJob(Path.GetFileName(_dir), "", "", "Sowing");
        Assert.That(jobs.ActiveJob, Is.Not.Null);
        Directory.CreateDirectory(Path.Combine(_dir, refused + ".tmp")); // a folder in the way of the file written aside

        await _vm.CloseFieldAsync();

        Assert.That(jobs.ActiveJob, Is.Null);
        Assert.That(_told, Has.Some.Contains("was not saved whole as it closed"));
    }

    [Test]
    public async Task A_field_that_can_not_be_saved_as_it_closes_is_told()
    {
        await _vm.OpenFieldAsync(_dir, "F");
        Directory.CreateDirectory(FieldFile + ".tmp"); // a folder in the way of the file written aside

        await _vm.CloseFieldAsync();

        Assert.That(_vm.IsFieldOpen, Is.False);
        Assert.That(_told, Has.Some.Contains("was not saved whole as it closed"));
    }
}
