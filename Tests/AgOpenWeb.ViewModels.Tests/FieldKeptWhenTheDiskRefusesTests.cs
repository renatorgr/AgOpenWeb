// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.Job;
using AgOpenWeb.Models.Track;
using AgOpenWeb.Services;
using AgOpenWeb.Services.GeoJson;
using AgOpenWeb.Services.Tram;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace AgOpenWeb.ViewModels.Tests;

/// <summary>
/// A disk that refuses one save (a card pulled for a moment, a file another program holds) never costs the field's
/// other work, nor the change itself once it takes writes again. Found by CodeRabbit on fork #920.
/// </summary>
[TestFixture]
[NonParallelizable] // ConfigurationStore is a singleton
public class FieldKeptWhenTheDiskRefusesTests
{
    private string _dir = null!;

    [SetUp]
    public void SetUp()
    {
        ConfigurationStore.SetInstance(new ConfigurationStore());
        _dir = Path.Combine(Path.GetTempPath(), "aow-refused-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        GeoJsonFieldService.Save(new Field
        {
            Name = "F", DirectoryPath = _dir, Origin = new Position { Latitude = 52, Longitude = 5 },
        }, new[]
        {
            new Track { Name = "AB1", Type = TrackType.ABLine, IsVisible = true, Points = new() { new Vec3(0, -100, 0), new Vec3(0, 100, 0) } },
        });
    }

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(_dir, true); } catch { }
        ConfigurationStore.SetInstance(new ConfigurationStore());
    }

    private FileStream Hold() => new(Path.Combine(_dir, "field.geojson"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);

    private static void WaitFor(Func<bool> what, string why) => Assert.That(() => what(), Is.True.After(10_000, 20), why);

    [Test]
    public async Task A_flag_the_disk_refused_is_saved_as_the_field_closes()
    {
        var fields = new FieldService();
        var vm = new MainViewModelBuilder { FieldService = fields }.Build();
        await vm.OpenFieldAsync(_dir, "F");
        string? told = null;
        fields.NotSaved += m => told = m;

        vm.PlaceFlagAtWorldPosition(2, 2);
        WaitFor(() => GeoJsonFieldService.LoadFlags(_dir).Count == 1, "the first is saved");
        using (Hold())
        {
            vm.PlaceFlagAtWorldPosition(5, 5);
            WaitFor(() => told != null, "the disk refused the flag");
        }
        await vm.CloseFieldAsync();

        Assert.That(GeoJsonFieldService.LoadFlags(_dir).Select(f => Math.Round(f.Easting)), Is.EqualTo(new[] { 2.0, 5.0 }));
    }

    /// <summary>A save refused in a field, written when another one was closed, went over what had been written in the
    /// first since: tracks copied in, a headland line (found in a review, 2 Jan 2027).</summary>
    [Test]
    public void A_refused_save_is_forgotten_once_its_field_is_closed()
    {
        var fields = new FieldService();
        var written = new List<string>();
        bool refuse = true;
        fields.SetActiveField(new Field { Name = "F", DirectoryPath = _dir });

        fields.WriteInBackground(new GeoJsonFieldService.FieldWrite(Path.Combine(_dir, "field.geojson") + "#track",
            () => { if (refuse) throw new IOException("held"); written.Add("of the closed field"); }), _ => { });
        fields.FlushWrites(TimeSpan.FromSeconds(10));
        fields.SetActiveField(null);
        refuse = false;
        fields.FlushWrites(TimeSpan.FromSeconds(10));
        Assert.That(written, Is.Empty);
    }

    [Test]
    public void A_refused_save_is_kept_until_its_role_is_written_and_goes_with_its_field()
    {
        var fields = new FieldService();
        var written = new List<string>();
        bool refuse = true;
        GeoJsonFieldService.FieldWrite Write(string what) =>
            new(Path.Combine(_dir, "field.geojson") + "#flag", () => { if (refuse) throw new IOException("held"); written.Add(what); });
        int failed = 0;

        fields.WriteInBackground(Write("first"), _ => failed++);
        fields.FlushWrites(TimeSpan.FromSeconds(10));
        Assert.That(() => fields.SaveField(fields.LoadField(_dir)), Throws.InstanceOf<IOException>(), "the whole save says one of its parts is still refused");

        refuse = false;
        fields.WriteInBackground(Write("second"), _ => failed++);
        fields.FlushWrites(TimeSpan.FromSeconds(10));
        fields.FlushWrites(TimeSpan.FromSeconds(10));
        Assert.That(written, Is.EqualTo(new[] { "second" }), "the newest only, once: the older one never comes back over it");

        refuse = true;
        fields.WriteInBackground(Write("third"), _ => failed++);
        fields.FlushWrites(TimeSpan.FromSeconds(10));
        fields.DeleteField(_dir);
        refuse = false;
        fields.FlushWrites(TimeSpan.FromSeconds(10));
        Assert.That(written, Has.Count.EqualTo(1), "nothing is written for a field that was deleted");
    }

    /// <summary>The recorded path is in a file of its own, and a write that can never be right again (the field's origin
    /// changed) is not tried for ever (found by CodeRabbit on fork #923).</summary>
    [Test]
    public void Every_file_of_a_field_is_looked_at_and_a_save_that_can_no_longer_be_made_is_let_go()
    {
        var fields = new FieldService();
        var written = new List<string>();
        Exception? refusal = new IOException("held");
        void Queue(string key) => fields.WriteInBackground(new GeoJsonFieldService.FieldWrite(Path.Combine(_dir, key),
            () => { if (refusal != null) throw refusal; written.Add(key); }), _ => { });

        Queue("recorded-paths.geojson#current");
        Assert.That(() => fields.SaveField(fields.LoadField(_dir)), Throws.InstanceOf<IOException>());
        refusal = null;
        fields.SaveField(fields.LoadField(_dir));
        Assert.That(written, Is.EqualTo(new[] { "recorded-paths.geojson#current" }));

        refusal = new IOException("held");
        Queue("field.geojson#flag");
        fields.FlushWrites(TimeSpan.FromSeconds(10));
        refusal = new InvalidDataException("the field was moved");
        fields.FlushWrites(TimeSpan.FromSeconds(10));
        Assert.That(() => fields.SaveField(fields.LoadField(_dir)), Throws.Nothing);

        refusal = new IOException("held");
        Queue("recorded-paths.geojson#current");
        fields.FlushWrites(TimeSpan.FromSeconds(10));
        fields.DeleteField(_dir);
        Directory.CreateDirectory(_dir);
        refusal = null;
        fields.FlushWrites(TimeSpan.FromSeconds(10));
        Assert.That(written, Has.Count.EqualTo(1), "not into a field made with the same name");
    }

    [Test]
    public void At_exit_the_rest_is_saved_with_the_coverage_refused()
    {
        var b = new MainViewModelBuilder();
        b.JobService.ActiveJob.Returns(new Job { FieldName = "F", TaskName = "Spraying" });
        var vm = b.Build();
        vm.ActiveField = new Field { Name = "F", DirectoryPath = _dir };
        vm.IsFieldOpen = true;
        b.CoverageMapService.When(c => c.SaveToFile(_dir, "Spraying")).Do(_ => throw new IOException("the disk is full"));

        Assert.That(vm.SaveOpenFieldForExit(TimeSpan.FromSeconds(5)), Is.False, "said so");

        b.FieldService.Received().SaveField(Arg.Is<Field>(f => f.Name == "F"));
        b.JobService.Received().SaveActiveJob(null); // its area as last saved with its coverage
        b.JobService.DidNotReceive().DiscardUnsavedCoverage(Arg.Any<string>());
    }

    [Test]
    public async Task At_a_close_the_unsaved_coverage_stays_with_the_job_s_refused()
    {
        var b = new MainViewModelBuilder();
        b.JobService.ActiveJob.Returns(new Job { FieldName = "F", TaskName = "Spraying" });
        var vm = b.Build();
        vm.ActiveField = new Field { Name = "F", DirectoryPath = _dir };
        vm.IsFieldOpen = true;
        b.CoverageMapService.When(c => c.SaveToFile(_dir, "Spraying")).Do(_ => throw new IOException("the disk is full"));

        await vm.CloseFieldAsync();

        b.JobService.Received().SuspendCurrentJob(null); // its area as last saved with its coverage
        b.JobService.DidNotReceive().DiscardUnsavedCoverage(Arg.Any<string>());
    }

    [Test]
    public async Task A_field_closed_before_its_tram_settings_were_read_keeps_its_own()
    {
        ConfigurationStore.Instance.Tram.Alpha = 0.35;
        TramConfigFileService.Save(_dir, ConfigurationStore.Instance.Tram); // this field's
        ConfigurationStore.Instance.Tram.Alpha = 0.9;                       // the last field's, in use
        var fields = new FieldService();
        var vm = new MainViewModelBuilder { FieldService = fields }.Build();
        Task? closed = null;
        fields.ActiveFieldChanged += (_, f) => { if (f != null) closed ??= vm.CloseFieldAsync(); };

        await vm.OpenFieldAsync(_dir, "F");
        await closed!;

        TramConfigFileService.Load(_dir, ConfigurationStore.Instance.Tram);
        Assert.That(ConfigurationStore.Instance.Tram.Alpha, Is.EqualTo(0.35));
    }

    [Test]
    public void The_elevation_rows_go_to_the_disk_while_the_field_is_open()
    {
        var b = new MainViewModelBuilder();
        var vm = b.Build();
        vm.ActiveField = new Field { Name = "F", DirectoryPath = _dir };
        vm.IsFieldOpen = true;
        bool written = false;
        b.ElevationLogService.TakeToWrite(_dir).Returns(() => written = true);

        vm.OnCoverageAutosaveTick(null, EventArgs.Empty);

        Assert.That(written, Is.True);
    }

    [Test]
    public async Task Ground_painted_while_the_field_saves_is_not_in_the_job_s_total_either()
    {
        var b = new MainViewModelBuilder();
        b.JobService.ActiveJob.Returns(new Job { FieldName = "F", TaskName = "Spraying" });
        var vm = b.Build();
        vm.ActiveField = new Field { Name = "F", DirectoryPath = _dir };
        vm.IsFieldOpen = true;
        double painted = 1000;
        b.CoverageMapService.TotalWorkedArea.Returns(_ => painted);
        b.CoverageMapService.When(c => c.SaveToFile(_dir, "Spraying")).Do(_ => painted = 1040);

        await vm.CloseFieldAsync();

        b.JobService.Received().SuspendCurrentJob(1000);
    }
}
