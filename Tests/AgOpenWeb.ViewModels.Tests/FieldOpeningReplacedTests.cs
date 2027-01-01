// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Job;
using AgOpenWeb.Services;
using AgOpenWeb.Services.GeoJson;
using AgOpenWeb.Services.Threading;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace AgOpenWeb.ViewModels.Tests;

/// <summary>
/// A field's opening waits in places (its contours are read off the host loop). Closed or replaced by another field
/// meanwhile, it went on: its job and its coverage were put in the field open then. And an opening whose job the disk
/// refused stopped there, the field open with the steps after it left out (no autosave of the work done in it).
/// </summary>
[TestFixture]
[NonParallelizable] // ConfigurationStore.Instance
public class FieldOpeningReplacedTests
{
    private string _root = null!;

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "aow-opening-" + Guid.NewGuid().ToString("N"));
        foreach (var name in new[] { "North", "South" })
            GeoJsonFieldService.Save(new Field
            {
                Name = name, DirectoryPath = Directory.CreateDirectory(Path.Combine(_root, name)).FullName,
                Origin = new Position { Latitude = 52, Longitude = 5 },
            }, tracks: null);
    }

    [TearDown]
    public void TearDown() { try { Directory.Delete(_root, true); } catch { } }

    private string Dir(string name) => Path.Combine(_root, name);

    private static MainViewModelBuilder Builder(HostLoopDispatcher loop)
    {
        var b = new MainViewModelBuilder { FieldService = new FieldService(), Dispatcher = loop };
        Job? active = null;
        b.JobService.ActiveJob.Returns(_ => active);
        b.JobService.GetOrCreateDefaultJob(Arg.Any<string>())
            .Returns(c => active = new Job { FieldName = c.ArgAt<string>(0), TaskName = "last of " + c.ArgAt<string>(0) });
        b.JobService.CreateJob(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string?>())
            .Returns(c => active = new Job { FieldName = c.ArgAt<string>(0), TaskName = "new" });
        b.JobService.When(j => j.SuspendCurrentJob(Arg.Any<double?>())).Do(_ => active = null);
        return b;
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task A_field_closed_while_it_opens_puts_nothing_of_its_own_in_the_next(bool anotherOpened)
    {
        if (OperatingSystem.IsWindows()) Assert.Ignore("named pipes in the file system (mkfifo) are Unix only");
        // The contours' file is a pipe: reading it lasts until something is written to it.
        GeoJsonFieldService.AppendContours(Dir("North"), new List<List<Vec3>> { new() { new(0, 0, 0), new(0, 10, 0) } });
        string contours = Path.Combine(Dir("North"), GeoJsonFieldService.ContoursFileName);
        string text = File.ReadAllText(contours);
        File.Delete(contours);
        using (var made = Process.Start(new ProcessStartInfo("mkfifo") { ArgumentList = { contours } })!) made.WaitForExit();

        using var loop = new HostLoopDispatcher();
        var b = Builder(loop);
        MainViewModel vm = null!;
        Task north = null!;
        await loop.InvokeAsync(() =>
        {
            vm = b.Build();
            north = vm.OpenFieldStartingNewJobAsync(Dir("North"), "North", "Spraying", "");
        });
        Assert.That(() => vm.ActiveField?.Name, Is.EqualTo("North").After(5000, 20), "opening, its contours being read");

        Task next = null!;
        await loop.InvokeAsync(() => { next = anotherOpened ? vm.OpenFieldAsync(Dir("South"), "South") : vm.CloseFieldAsync(); });
        // (the read holds the field files' lock, which the close needs to save the field)
        await Task.Run(() => { using var end = new FileStream(contours, FileMode.Open, FileAccess.Write); end.Write(System.Text.Encoding.UTF8.GetBytes(text)); })
            .WaitAsync(TimeSpan.FromSeconds(10)); // read to its end
        await Task.WhenAll(next, north).WaitAsync(TimeSpan.FromSeconds(10));

        b.JobService.DidNotReceive().CreateJob(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string?>());
        Assert.That(vm.ActiveField?.Name, Is.EqualTo(anotherOpened ? "South" : null));
        Assert.That(b.JobService.ActiveJob?.FieldName, Is.EqualTo(anotherOpened ? "South" : null));
        b.CoverageMapService.DidNotReceive().LoadFromFile(Dir("North"), Arg.Any<string>());
        Assert.That(vm.State.UI.IsBusy, Is.False);

        // The new job asked for with North is not left for the field opened after it.
        if (!anotherOpened)
        {
            await loop.InvokeAsync(() => { next = vm.OpenFieldAsync(Dir("South"), "South"); });
            await next.WaitAsync(TimeSpan.FromSeconds(10));
            b.JobService.DidNotReceive().CreateJob(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string?>());
            Assert.That(b.JobService.ActiveJob?.FieldName, Is.EqualTo("South"));
        }
    }

    /// <summary>Closed from another screen before the field is read, the opening stops, and left "Loading field" on every
    /// screen until the next field (a reviewer, 1 January 2027).</summary>
    [Test]
    public async Task A_field_closed_before_it_is_read_leaves_no_Loading_on_the_screens()
    {
        using var loop = new HostLoopDispatcher();
        var b = Builder(loop);
        MainViewModel vm = null!;
        Task open = null!, close = null!;
        await loop.InvokeAsync(() =>
        {
            vm = b.Build();
            open = vm.OpenFieldAsync(Dir("North"), "North");
            Assume.That(vm.State.UI.IsBusy && vm.ActiveField == null, Is.True, "being opened, not read yet");
            close = vm.CloseFieldAsync();
        });
        await Task.WhenAll(open, close).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.That(vm.ActiveField, Is.Null);
        Assert.That(vm.State.UI.IsBusy, Is.False);
    }

    [Test]
    public async Task A_field_whose_job_the_disk_refuses_opens_whole_with_no_job()
    {
        using var loop = new HostLoopDispatcher();
        var b = Builder(loop);
        b.JobService.CreateJob(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string?>())
            .Throws(new IOException("disk full"));
        MainViewModel vm = null!;
        var told = new List<string>();
        bool loaded = false;
        Task open = null!;
        await loop.InvokeAsync(() =>
        {
            vm = b.Build();
            vm.FailureReported += told.Add;
            vm.FieldFullyLoaded += _ => loaded = true;
            open = vm.OpenFieldStartingNewJobAsync(Dir("North"), "North", "Spraying", "");
        });
        await open.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.That(loaded, Is.True, "every step done, the autosave among them");
        Assert.That(vm.ActiveField?.Name, Is.EqualTo("North"));
        Assert.That(told, Has.Some.Contains("disk full").And.Some.Contains("open with no job"));
        b.CoverageMapService.Received().ClearAll();
    }
}
