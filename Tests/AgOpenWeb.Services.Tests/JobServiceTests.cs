// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models.Job;
using AgOpenWeb.Services;
using AgOpenWeb.Services.Fields;

namespace AgOpenWeb.Services.Tests;

[TestFixture]
public class JobServiceTests
{
    private string _root = null!;
    private JobService _svc = null!;

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), $"agvalonia_jobsvc_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_root);
        _svc = new JobService(() => _root);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private string SeedField(string name)
    {
        var dir = Path.Combine(_root, name);
        Directory.CreateDirectory(dir);
        return dir;
    }

    // #1244: coverage worked with no job is autosaved to jobs/_unsaved; one left by a power cut or a
    // crash is found at the next open and kept as a job.
    private static string SeedUnsavedCoverage(string fieldDir)
    {
        var cov = Path.Combine(fieldDir, "jobs", JobJsonService.UnsavedTaskName, "coverage", "d");
        Directory.CreateDirectory(cov);
        File.WriteAllBytes(Path.Combine(cov, "0_0.tile"), new byte[] { 1, 2, 3 });
        return Path.Combine(fieldDir, "jobs", JobJsonService.UnsavedTaskName);
    }

    [Test]
    public void KeepUnsavedCoverage_MakesAJobOfIt_WithItsTiles_NotActive()
    {
        var dir = SeedField("north40");
        var unsaved = SeedUnsavedCoverage(dir);

        var name = _svc.KeepUnsavedCoverage("north40");

        Assert.That(name, Is.Not.Null.And.Not.EqualTo(JobJsonService.UnsavedTaskName));
        Assert.That(Directory.Exists(unsaved), Is.False);
        Assert.That(File.Exists(Path.Combine(dir, "jobs", name!, "coverage", "d", "0_0.tile")), Is.True, "the tiles moved with it");
        var job = _svc.ListJobs("north40").Single();
        Assert.That(job.TaskName, Is.EqualTo(name));
        Assert.That(job.Status, Is.EqualTo(JobStatus.InProgress));
        Assert.That(_svc.ActiveJob, Is.Null, "the open decides which job is active");
    }

    [Test]
    public void KeepUnsavedCoverage_NextToAJobOfTheSameDay_TakesAnotherName()
    {
        var dir = SeedField("north40");
        var first = _svc.CreateJob("north40", "", "");
        SeedUnsavedCoverage(dir);
        Directory.SetLastWriteTime(Path.Combine(dir, "jobs", JobJsonService.UnsavedTaskName, "coverage"), first.StartedAt);

        var name = _svc.KeepUnsavedCoverage("north40");

        Assert.That(name, Is.Not.EqualTo(first.TaskName));
        Assert.That(_svc.ListJobs("north40"), Has.Count.EqualTo(2));
    }

    [Test]
    public void KeepUnsavedCoverage_NoneOrEmpty_KeepsNothing()
    {
        var dir = SeedField("north40");
        Assert.That(_svc.KeepUnsavedCoverage("north40"), Is.Null);

        var empty = Path.Combine(dir, "jobs", JobJsonService.UnsavedTaskName);
        Directory.CreateDirectory(empty);
        Assert.That(_svc.KeepUnsavedCoverage("north40"), Is.Null);
        Assert.That(Directory.Exists(empty), Is.False, "nothing painted: removed");
        Assert.That(_svc.ListJobs("north40"), Is.Empty);
    }

    // Its job.json refused (a full disk), or the app stopped before it was written: the folder was moved first, and with no
    // job.json no list showed the painted area, nor did the next open look for it.
    [Test]
    public void KeepUnsavedCoverage_WithItsJobFileRefused_IsKeptAtTheNextOpen()
    {
        var dir = SeedField("north40");
        var unsaved = SeedUnsavedCoverage(dir);
        var inTheWay = Path.Combine(unsaved, "job.json.tmp"); // (the file it is written aside to)
        Directory.CreateDirectory(Path.Combine(inTheWay, "x"));

        Assert.That(_svc.KeepUnsavedCoverage("north40"), Is.Null, "refused");
        Assert.That(_svc.ListJobs("north40"), Is.Empty);

        foreach (var left in Directory.GetDirectories(dir, "job.json.tmp", SearchOption.AllDirectories)) Directory.Delete(left, true);
        var name = _svc.KeepUnsavedCoverage("north40");

        Assert.That(name, Is.Not.Null);
        Assert.That(File.Exists(Path.Combine(dir, "jobs", name!, "coverage", "d", "0_0.tile")), Is.True);
        Assert.That(_svc.ListJobs("north40").Single().TaskName, Is.EqualTo(name));
    }

    // Stopped between its job.json and its name: not a job of that name in the list, and kept at the next open.
    [Test]
    public void KeepUnsavedCoverage_StoppedBeforeItsNameWasGiven_IsKeptAtTheNextOpen()
    {
        var dir = SeedField("north40");
        SeedUnsavedCoverage(dir);
        JobJsonService.SaveUnsavedAs(new Job { FieldName = "north40", TaskName = "2026-12-31" }, dir);

        Assert.That(_svc.ListJobs("north40"), Is.Empty, "not a job yet");
        var name = _svc.KeepUnsavedCoverage("north40");

        Assert.That(name, Is.Not.Null.And.Not.EqualTo(JobJsonService.UnsavedTaskName));
        Assert.That(_svc.ListJobs("north40").Single().TaskName, Is.EqualTo(name));
    }

    // A field copied with its work has the first field's name in its jobs: they were listed as that field's, opened there,
    // and the copy's close wrote its totals into the first field's job.
    [Test]
    public void A_copied_fields_job_is_the_copys_and_never_written_to_the_first_field()
    {
        var from = SeedField("north40");
        var task = _svc.CreateJob("north40", "Spraying", "").TaskName;
        _svc.SuspendCurrentJob(10_000);
        var to = SeedField("north40 copy");
        Directory.CreateDirectory(Path.Combine(to, "jobs", task));
        File.Copy(JobJsonService.JobFilePath(from, task), JobJsonService.JobFilePath(to, task));
        var first = File.ReadAllText(JobJsonService.JobFilePath(from, task));

        Assert.That(_svc.ListJobs("north40 copy").Single().FieldName, Is.EqualTo("north40 copy"));
        Assert.That(_svc.ListAllJobs().Select(j => j.FieldName), Is.EquivalentTo(new[] { "north40", "north40 copy" }));

        _svc.ResumeJob("north40 copy", task);
        Assert.That(_svc.ActiveJob!.FieldName, Is.EqualTo("north40 copy"));
        _svc.SuspendCurrentJob(70_000);

        Assert.That(File.ReadAllText(JobJsonService.JobFilePath(from, task)), Is.EqualTo(first), "the first field's job as it was");
        Assert.That(_svc.GetJob("north40 copy", task)!.AreaWorkedHectares, Is.EqualTo(7));
        Assert.That(_svc.GetJob("north40", task)!.AreaWorkedHectares, Is.EqualTo(1));
    }

    [Test]
    public void DiscardUnsavedCoverage_RemovesIt()
    {
        var dir = SeedField("north40");
        var unsaved = SeedUnsavedCoverage(dir);

        _svc.DiscardUnsavedCoverage("north40");

        Assert.That(Directory.Exists(unsaved), Is.False);
    }

    [Test]
    public void CreateJob_NamedLikeTheUnsavedFolder_TakesAnotherName()
    {
        SeedField("north40");

        var job = _svc.CreateJob("north40", "", "", "_unsaved");

        Assert.That(job.TaskName, Is.Not.EqualTo(JobJsonService.UnsavedTaskName).IgnoreCase);
    }

    [Test]
    public void CreateJob_PersistsAndActivates()
    {
        SeedField("north40");

        var job = _svc.CreateJob("north40", "spraying", "first pass");

        Assert.That(_svc.ActiveJob, Is.Not.Null);
        Assert.That(_svc.ActiveJob!.TaskName, Is.EqualTo(job.TaskName));
        Assert.That(JobJsonService.Exists(Path.Combine(_root, "north40"), job.TaskName), Is.True);
        Assert.That(job.Status, Is.EqualTo(JobStatus.InProgress));
        Assert.That(job.EndedAt, Is.Null);
    }

    // A typed name is the job's folder: one a folder can't have on Windows was never saved there.
    [TestCase("Spraying 15:51", "Spraying 15-51")]
    [TestCase("north/south", "north-south")]
    [TestCase("a\\b*c?d\"e<f>g|h", "a-b-c-d-e-f-g-h")]
    [TestCase("  trailing dots... ", "trailing dots")]
    [TestCase("con", "_con")]
    [TestCase("LPT1.job", "_LPT1.job")]
    [TestCase("console", "console")]
    [TestCase("COM\u00B9", "_COM\u00B9")]
    [TestCase("conout$.log", "_conout$.log")]
    [TestCase("COM0", "_COM0")]
    public void CreateJob_TypedNameIsASafeFolderName(string typed, string expected)
    {
        var fieldDir = SeedField("north40");

        var job = _svc.CreateJob("north40", "spraying", notes: "", taskName: typed);

        Assert.That(job.TaskName, Is.EqualTo(expected));
        Assert.That(JobJsonService.Exists(fieldDir, expected), Is.True);
        Assert.That(Directory.GetDirectories(JobJsonService.JobsRoot(fieldDir)), Has.Length.EqualTo(1),
            "one folder, not a folder inside a folder");
    }

    [Test]
    public void CreateJob_TypedNameOfOnlyUnsafeCharacters_TakesTheDefaultName()
    {
        SeedField("north40");

        var before = DateTime.Now;
        var job = _svc.CreateJob("north40", "spraying", notes: "", taskName: "...");
        var after = DateTime.Now; // the default name takes the date of the moment it is made: midnight may pass

        Assert.That(job.TaskName, Does.StartWith($"{before:yyyy-MM-dd}_spraying").Or.StartWith($"{after:yyyy-MM-dd}_spraying"));
    }

    [Test]
    public void CreateJob_TypedNameTooLongForAFolder_IsCut()
    {
        var fieldDir = SeedField("north40");

        var job = _svc.CreateJob("north40", "spraying", notes: "", taskName: new string('a', 99) + "  b" + new string('c', 300));

        Assert.That(job.TaskName, Is.EqualTo(new string('a', 99)), "cut at 100, then the space at the end dropped");
        Assert.That(JobJsonService.Exists(fieldDir, job.TaskName), Is.True);
    }

    [Test]
    public void CreateJob_TypedNameCleaned_StillUnique()
    {
        SeedField("north40");

        var first = _svc.CreateJob("north40", "spraying", notes: "", taskName: "Spraying 15:51");
        var second = _svc.CreateJob("north40", "spraying", notes: "", taskName: "Spraying 15:51");

        Assert.That(first.TaskName, Is.EqualTo("Spraying 15-51"));
        Assert.That(second.TaskName, Is.EqualTo("Spraying 15-51_2"));
    }

    [Test]
    public void CreateJob_DefaultNameUsesDateAndWorkType()
    {
        SeedField("north40");

        var job = _svc.CreateJob("north40", "spraying", notes: "");

        Assert.That(job.TaskName, Does.StartWith($"{DateTime.Now:yyyy-MM-dd}_spraying"));
    }

    [Test]
    public void CreateJob_DefaultName_WhitespaceWorkType_FallsBackToDateOnly()
    {
        SeedField("north40");

        var job = _svc.CreateJob("north40", workType: "  ", notes: "");

        Assert.That(job.TaskName, Is.EqualTo($"{DateTime.Now:yyyy-MM-dd}"));
    }

    [Test]
    public void CreateJob_NormalizesWorkTypeWithSpacesAndPunctuation()
    {
        SeedField("north40");

        var job = _svc.CreateJob("north40", "Side-Dress N at V6", notes: "");

        Assert.That(job.TaskName, Does.EndWith("_side-dress_n_at_v6"));
    }

    [Test]
    public void CreateJob_DuplicateDefaultName_BumpsSuffix()
    {
        SeedField("north40");

        var first = _svc.CreateJob("north40", "spraying", "");
        var second = _svc.CreateJob("north40", "spraying", "");

        Assert.That(second.TaskName, Is.Not.EqualTo(first.TaskName));
        Assert.That(second.TaskName, Does.EndWith("_2"));
    }

    [Test]
    public void CreateJob_FreeTextWorkTypeRoundTrips()
    {
        SeedField("north40");

        var job = _svc.CreateJob("north40", "harvesting (corn)", "");

        var loaded = _svc.GetJob("north40", job.TaskName);
        Assert.That(loaded!.WorkType, Is.EqualTo("harvesting (corn)"));
    }

    [Test]
    public void CreateJob_MissingFieldDirectory_Throws()
    {
        Assert.Throws<InvalidOperationException>(() =>
            _svc.CreateJob("nonexistent", "spraying", ""));
    }

    [Test]
    public void ListJobs_OrdersByLastOpenedAtDesc()
    {
        SeedField("f");

        var older = _svc.CreateJob("f", "spraying", "");
        Thread.Sleep(15);
        var newer = _svc.CreateJob("f", "seeding", "");

        var summaries = _svc.ListJobs("f");
        Assert.That(summaries[0].TaskName, Is.EqualTo(newer.TaskName));
        Assert.That(summaries[1].TaskName, Is.EqualTo(older.TaskName));
    }

    [Test]
    public void ListJobs_UnknownField_ReturnsEmpty()
    {
        Assert.That(_svc.ListJobs("ghost"), Is.Empty);
    }

    [Test]
    public void ListAllJobs_AcrossFields_OrderedByLastOpenedAtDesc()
    {
        SeedField("a");
        SeedField("b");

        _svc.CreateJob("a", "spraying", "");
        Thread.Sleep(15);
        var bJob = _svc.CreateJob("b", "spraying", "");
        Thread.Sleep(15);
        var aJob2 = _svc.CreateJob("a", "seeding", "");

        var all = _svc.ListAllJobs();
        Assert.That(all, Has.Count.EqualTo(3));
        Assert.That(all[0].TaskName, Is.EqualTo(aJob2.TaskName));
        Assert.That(all[1].TaskName, Is.EqualTo(bJob.TaskName));
    }

    [Test]
    public void ResumeJob_ClearsEndedAtAndFlipsStatusBack()
    {
        SeedField("f");
        var job = _svc.CreateJob("f", "spraying", "");
        _svc.CloseCurrentJob();

        // sanity: closed job persisted with EndedAt
        var afterClose = _svc.GetJob("f", job.TaskName)!;
        Assert.That(afterClose.Status, Is.EqualTo(JobStatus.Done));
        Assert.That(afterClose.EndedAt, Is.Not.Null);

        _svc.ResumeJob("f", job.TaskName);

        Assert.That(_svc.ActiveJob, Is.Not.Null);
        Assert.That(_svc.ActiveJob!.TaskName, Is.EqualTo(job.TaskName));
        Assert.That(_svc.ActiveJob.Status, Is.EqualTo(JobStatus.InProgress));
        Assert.That(_svc.ActiveJob.EndedAt, Is.Null);

        var persisted = _svc.GetJob("f", job.TaskName)!;
        Assert.That(persisted.Status, Is.EqualTo(JobStatus.InProgress));
        Assert.That(persisted.EndedAt, Is.Null);
    }

    [Test]
    public void ResumeJob_UnknownTask_Throws()
    {
        SeedField("f");
        Assert.Throws<InvalidOperationException>(() => _svc.ResumeJob("f", "ghost"));
    }

    [Test]
    public void CloseCurrentJob_StampsEndedAtAndPersists()
    {
        SeedField("f");
        var job = _svc.CreateJob("f", "spraying", "");

        _svc.CloseCurrentJob();

        Assert.That(_svc.ActiveJob, Is.Null);
        var persisted = _svc.GetJob("f", job.TaskName)!;
        Assert.That(persisted.Status, Is.EqualTo(JobStatus.Done));
        Assert.That(persisted.EndedAt, Is.Not.Null);
    }

    [Test]
    public void CloseCurrentJob_NoActiveJob_NoOp()
    {
        Assert.DoesNotThrow(() => _svc.CloseCurrentJob());
        Assert.That(_svc.ActiveJob, Is.Null);
    }

    [Test]
    public void SuspendCurrentJob_KeepsStatusInProgress_NextOpenResumesSameJob()
    {
        SeedField("f");
        var first = _svc.CreateJob("f", "spraying", "");

        _svc.SuspendCurrentJob();

        Assert.That(_svc.ActiveJob, Is.Null);
        var persisted = _svc.GetJob("f", first.TaskName)!;
        Assert.That(persisted.Status, Is.EqualTo(JobStatus.InProgress));
        Assert.That(persisted.EndedAt, Is.Null);

        // The silent-path "open same field" should resume rather than create.
        var resumed = _svc.GetOrCreateDefaultJob("f");
        Assert.That(resumed.TaskName, Is.EqualTo(first.TaskName));
        Assert.That(_svc.ActiveJob!.TaskName, Is.EqualTo(first.TaskName));
    }

    [Test]
    public void SuspendCurrentJob_NoActiveJob_NoOp()
    {
        Assert.DoesNotThrow(() => _svc.SuspendCurrentJob());
        Assert.That(_svc.ActiveJob, Is.Null);
    }

    [Test]
    public void DeleteJob_RemovesJobDirectoryAndFiles()
    {
        SeedField("f");
        var job = _svc.CreateJob("f", "spraying", "");
        _svc.SuspendCurrentJob();   // so DeleteJob doesn't refuse

        var jobDir = JobJsonService.JobDirectory(Path.Combine(_root, "f"), job.TaskName);
        Assert.That(Directory.Exists(jobDir), Is.True);

        var deleted = _svc.DeleteJob("f", job.TaskName);

        Assert.That(deleted, Is.True);
        Assert.That(Directory.Exists(jobDir), Is.False);
        Assert.That(_svc.ListJobs("f"), Is.Empty);
    }

    [Test]
    public void DeleteJob_ActiveJob_Throws()
    {
        SeedField("f");
        var job = _svc.CreateJob("f", "spraying", "");
        // Job is still active here.

        Assert.Throws<InvalidOperationException>(() => _svc.DeleteJob("f", job.TaskName));
        // Files must remain intact after refusal.
        Assert.That(JobJsonService.Exists(Path.Combine(_root, "f"), job.TaskName), Is.True);
    }

    [Test]
    public void DeleteJob_UnknownField_ReturnsFalse()
    {
        Assert.That(_svc.DeleteJob("ghost", "task"), Is.False);
    }

    [Test]
    public void DeleteJob_UnknownTask_ReturnsFalse()
    {
        SeedField("f");
        Assert.That(_svc.DeleteJob("f", "no-such-task"), Is.False);
    }

    [Test]
    public void GetOrCreateDefaultJob_ResumesExistingInProgress()
    {
        SeedField("f");
        var first = _svc.CreateJob("f", "spraying", "");

        // Simulate the user closing the dialog without closing the job, then
        // reopening the field. The silent path should pick up the same job.
        _svc.CloseCurrentJob(JobStatus.InProgress);   // mimic: still in progress

        var resumed = _svc.GetOrCreateDefaultJob("f");
        Assert.That(resumed.TaskName, Is.EqualTo(first.TaskName));
    }

    [Test]
    public void GetOrCreateDefaultJob_NoInProgressJob_CreatesNew()
    {
        SeedField("f");
        var first = _svc.CreateJob("f", "spraying", "");
        _svc.CloseCurrentJob();   // marks Done

        var created = _svc.GetOrCreateDefaultJob("f");

        Assert.That(created.TaskName, Is.Not.EqualTo(first.TaskName));
        Assert.That(created.Status, Is.EqualTo(JobStatus.InProgress));
    }

    [Test]
    public void SuggestWorkTypes_SeedFirst_PriorLabelsByRecency_NoDupes()
    {
        SeedField("f");

        // Seed a known label early, then a custom label, then the same custom
        // label again on a different field/timestamp.
        _svc.CreateJob("f", "spraying", "");
        Thread.Sleep(15);
        _svc.CreateJob("f", "side-dress N", "");
        Thread.Sleep(15);
        SeedField("g");
        _svc.CreateJob("g", "side-dress N", "");

        var suggestions = _svc.SuggestWorkTypes();

        // Seed list comes first.
        for (int i = 0; i < JobWorkTypeSuggestions.Seed.Count; i++)
            Assert.That(suggestions[i], Is.EqualTo(JobWorkTypeSuggestions.Seed[i]));

        // Custom label appears once (case-insensitive de-dup).
        var customs = suggestions
            .Where(s => !JobWorkTypeSuggestions.Seed.Contains(s, StringComparer.OrdinalIgnoreCase))
            .ToList();
        Assert.That(customs, Has.Count.EqualTo(1));
        Assert.That(customs[0], Is.EqualTo("side-dress N"));
    }

    [Test]
    public void ActiveJobChanged_FiresOnCreateAndClose()
    {
        SeedField("f");
        var events = new List<Job?>();
        _svc.ActiveJobChanged += (_, j) => events.Add(j);

        _svc.CreateJob("f", "spraying", "");
        _svc.CloseCurrentJob();

        Assert.That(events, Has.Count.EqualTo(2));
        Assert.That(events[0], Is.Not.Null);
        Assert.That(events[1], Is.Null);
    }

    // ---- The work type of a job already started (fork): a job started with none, or the wrong one, could not get
    // another (a tester, 16 Dec 2026). Fields and Jobs' Set on Job gives it one (JobService.SetWorkType).

    [Test]
    public void SetWorkType_GivesAJobStartedWithoutOneItsWorkType_AndKeepsItsNameFolderAndDates()
    {
        var dir = SeedField("Tapada");
        var job = _svc.CreateJob("Tapada", "", "", "2026-12-16");
        _svc.SuspendCurrentJob();
        var before = JobJsonService.Load(dir, "2026-12-16")!;

        Assert.That(_svc.SetWorkType("Tapada", "2026-12-16", "  seeding "), Is.True);

        var after = JobJsonService.Load(dir, "2026-12-16")!;
        Assert.Multiple(() =>
        {
            Assert.That(after.WorkType, Is.EqualTo("seeding"), "trimmed, as a new job's");
            Assert.That(after.TaskName, Is.EqualTo(job.TaskName), "the name stays");
            Assert.That(after.Id, Is.EqualTo(before.Id));
            Assert.That(after.LastOpenedAt, Is.EqualTo(before.LastOpenedAt), "not an opening");
            Assert.That(after.Status, Is.EqualTo(before.Status));
            Assert.That(Directory.GetDirectories(Path.Combine(dir, "jobs")).Select(Path.GetFileName),
                Is.EqualTo(new[] { "2026-12-16" }), "the job's folder stays: no other is made");
            Assert.That(_svc.ListJobs("Tapada").Single().WorkType, Is.EqualTo("seeding"), "the jobs list reads it");
        });
    }

    [Test]
    public void SetWorkType_ChangesAWrongWorkType()
    {
        var dir = SeedField("Couto");
        _svc.CreateJob("Couto", "spraying", "", "2026-12-16");
        _svc.CloseCurrentJob();

        Assert.That(_svc.SetWorkType("Couto", "2026-12-16", "seeding"), Is.True);
        Assert.That(JobJsonService.Load(dir, "2026-12-16")!.WorkType, Is.EqualTo("seeding"));
    }

    // The open job is the one in memory: its next save writes it whole, so a type put only in the file would be
    // written over.
    [Test]
    public void SetWorkType_OnTheOpenJob_IsOnTheJobInMemory_AndItsNextSaveKeepsIt()
    {
        var dir = SeedField("Tapada");
        _svc.CreateJob("Tapada", "", "", "2026-12-16");

        Assert.That(_svc.SetWorkType("Tapada", "2026-12-16", "seeding"), Is.True);
        Assert.That(_svc.ActiveJob!.WorkType, Is.EqualTo("seeding"), "the open job's");
        Assert.That(JobJsonService.Load(dir, "2026-12-16")!.WorkType, Is.EqualTo("seeding"), "saved now");

        _svc.SuspendCurrentJob(); // the open job saved whole, as at a field's close
        Assert.That(JobJsonService.Load(dir, "2026-12-16")!.WorkType, Is.EqualTo("seeding"), "kept by its next save");
    }

    [Test]
    public void SetWorkType_WithAnotherJobOpen_ChangesOnlyTheJobAsked()
    {
        var dir = SeedField("Tapada");
        _svc.CreateJob("Tapada", "", "", "2026-12-15");
        _svc.SuspendCurrentJob();
        _svc.CreateJob("Tapada", "", "", "2026-12-16");

        Assert.That(_svc.SetWorkType("Tapada", "2026-12-15", "seeding"), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(JobJsonService.Load(dir, "2026-12-15")!.WorkType, Is.EqualTo("seeding"));
            Assert.That(_svc.ActiveJob!.WorkType, Is.Empty, "the open job is another");
            Assert.That(JobJsonService.Load(dir, "2026-12-16")!.WorkType, Is.Empty);
        });
    }

    [TestCase("Tapada", "2026-12-16", "", TestName = "SetWorkType_RefusesAnEmptyWorkType")]
    [TestCase("Tapada", "2026-12-16", "   ", TestName = "SetWorkType_RefusesAWorkTypeOfSpaces")]
    [TestCase("Tapada", "2026-12-01", "seeding", TestName = "SetWorkType_RefusesAJobNotThere")]
    [TestCase("Couto", "2026-12-16", "seeding", TestName = "SetWorkType_RefusesAFieldNotThere")]
    [TestCase("Tapada", "", "seeding", TestName = "SetWorkType_RefusesNoJob")]
    public void SetWorkType_Refuses_AndWritesNothing(string field, string task, string type)
    {
        var dir = SeedField("Tapada");
        _svc.CreateJob("Tapada", "spraying", "", "2026-12-16");
        _svc.CloseCurrentJob();
        var file = Path.Combine(dir, "jobs", "2026-12-16", "job.json");
        var before = File.ReadAllText(file);

        Assert.That(_svc.SetWorkType(field, task, type), Is.False);
        Assert.That(File.ReadAllText(file), Is.EqualTo(before));
        Assert.That(Directory.GetDirectories(Path.Combine(dir, "jobs")), Has.Length.EqualTo(1), "no job made");
    }

    // A newer build's job is read, never written (FIELD_FILE_FORMATS.md): its type is not changed either.
    [Test]
    public void SetWorkType_RefusesANewerBuildsJob_AndLeavesItsFile()
    {
        var dir = SeedField("Tapada");
        _svc.CreateJob("Tapada", "", "", "2026-12-16");
        _svc.CloseCurrentJob();
        var file = Path.Combine(dir, "jobs", "2026-12-16", "job.json");
        var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file))!.AsObject();
        node["schemaVersion"] = JobJsonService.CurrentSchemaVersion + 1;
        File.WriteAllText(file, node.ToJsonString());
        var before = File.ReadAllText(file);

        Assert.That(_svc.SetWorkType("Tapada", "2026-12-16", "seeding"), Is.False);
        Assert.That(File.ReadAllText(file), Is.EqualTo(before));
    }

    // A field or job name is one folder's name, as the jobs list sends it: a path (absolute, "..", a separator) could
    // reach another field's job.json, so it is refused and nothing is written (Sourcery on fork #687).
    [Test]
    public void SetWorkType_RefusesANameThatIsAPath_AndLeavesOtherFieldsJobs()
    {
        SeedField("Tapada");
        var other = SeedField("Other");
        _svc.CreateJob("Other", "spraying", "", "2026-12-16");
        _svc.CloseCurrentJob();
        var file = Path.Combine(other, "jobs", "2026-12-16", "job.json");
        var before = File.ReadAllText(file);

        Assert.Multiple(() =>
        {
            Assert.That(_svc.SetWorkType("Tapada", Path.Combine("..", "..", "Other", "jobs", "2026-12-16"), "seeding"), Is.False, "job name with ..");
            Assert.That(_svc.SetWorkType(other, "2026-12-16", "seeding"), Is.False, "absolute field path");
            Assert.That(_svc.SetWorkType(Path.Combine("Tapada", "..", "Other"), "2026-12-16", "seeding"), Is.False, "field name with ..");
            Assert.That(_svc.SetWorkType("Tapada/../Other", "2026-12-16", "seeding"), Is.False, "a / in the name");
            Assert.That(_svc.SetWorkType("Tapada\\..\\Other", "2026-12-16", "seeding"), Is.False, "a \\ in the name");
            Assert.That(_svc.SetWorkType("..", "2026-12-16", "seeding"), Is.False, "..");
            Assert.That(File.ReadAllText(file), Is.EqualTo(before), "the other field's job untouched");
        });
    }

    // Saved first, given to the open job after: a save that fails leaves the open job as it was, so its next save (the
    // coverage autosave, a close) does not write a type the screen was told was not set (Sourcery on fork #687).
    [Test]
    public void SetWorkType_OnTheOpenJob_WhenTheSaveFails_LeavesItAsItWas()
    {
        var dir = SeedField("Tapada");
        _svc.CreateJob("Tapada", "spraying", "", "2026-12-16");
        var file = Path.Combine(dir, "jobs", "2026-12-16", "job.json");
        File.Delete(file);
        Directory.CreateDirectory(file); // a job.json that cannot be written, even as root

        Assert.Catch<Exception>(() => _svc.SetWorkType("Tapada", "2026-12-16", "seeding"));
        Assert.That(_svc.ActiveJob!.WorkType, Is.EqualTo("spraying"));
    }

    // The save Set on Job uses writes the new type without touching the job object, and says when it wrote nothing
    // (a newer build's job.json, which may have become one after SetWorkType's check).
    [Test]
    public void TrySaveWithWorkType_WritesTheTypeAlone_AndSaysWhenANewerBuildsFileIsLeft()
    {
        var dir = SeedField("Tapada");
        var job = _svc.CreateJob("Tapada", "spraying", "", "2026-12-16");

        Assert.That(JobJsonService.TrySaveWithWorkType(job, dir, "seeding"), Is.True);
        Assert.That(JobJsonService.Load(dir, "2026-12-16")!.WorkType, Is.EqualTo("seeding"));
        Assert.That(job.WorkType, Is.EqualTo("spraying"), "the job object is the caller's to change");

        var file = Path.Combine(dir, "jobs", "2026-12-16", "job.json");
        var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file))!.AsObject();
        node["schemaVersion"] = JobJsonService.CurrentSchemaVersion + 1;
        File.WriteAllText(file, node.ToJsonString());
        var before = File.ReadAllText(file);

        Assert.That(JobJsonService.TrySaveWithWorkType(job, dir, "mowing"), Is.False);
        Assert.That(File.ReadAllText(file), Is.EqualTo(before));
    }

    // ---- The job's totals (#1195): counted while it is open, written on every save --------------

    [Test]
    public void Totals_are_counted_into_the_active_job_and_written_on_suspend()
    {
        SeedField("f");
        var job = _svc.CreateJob("f", "spraying", "");

        _svc.CountDriven(12.5);
        _svc.CountDriven(37.5);
        _svc.CountUTurn();
        _svc.CountUTurn();
        _svc.SuspendCurrentJob(workedAreaSquareMetres: 15_400);

        var saved = _svc.GetJob("f", job.TaskName)!;
        Assert.Multiple(() =>
        {
            Assert.That(saved.DistanceTraveledMeters, Is.EqualTo(50).Within(1e-9));
            Assert.That(saved.UTurnCount, Is.EqualTo(2));
            Assert.That(saved.AreaWorkedHectares, Is.EqualTo(1.54).Within(1e-9));
        });
    }

    [Test]
    public void Nothing_is_counted_without_an_active_job()
    {
        SeedField("f");
        Assert.DoesNotThrow(() => { _svc.CountDriven(10); _svc.CountUTurn(); _svc.SaveActiveJob(1000); });

        var job = _svc.CreateJob("f", "spraying", "");

        Assert.Multiple(() =>
        {
            Assert.That(job.DistanceTraveledMeters, Is.Zero);
            Assert.That(job.UTurnCount, Is.Zero);
            Assert.That(job.AreaWorkedHectares, Is.Zero);
        });
    }

    [TestCase(double.NaN)]
    [TestCase(double.PositiveInfinity)]
    [TestCase(-3.0)]
    public void A_step_that_is_not_a_distance_is_not_counted(double step)
    {
        SeedField("f");
        var job = _svc.CreateJob("f", "spraying", "");

        _svc.CountDriven(5);
        _svc.CountDriven(step);

        Assert.That(job.DistanceTraveledMeters, Is.EqualTo(5));
    }

    [Test]
    public void A_resumed_job_goes_on_from_its_totals()
    {
        SeedField("f");
        var job = _svc.CreateJob("f", "spraying", "");
        _svc.CountDriven(100);
        _svc.CountUTurn();
        _svc.SuspendCurrentJob(workedAreaSquareMetres: 5_000);

        _svc.ResumeJob("f", job.TaskName);
        var onResume = _svc.GetJob("f", job.TaskName)!; // resume saves too: the totals stay
        _svc.CountDriven(50);
        _svc.CountUTurn();
        _svc.CountUTurn();
        _svc.SuspendCurrentJob(workedAreaSquareMetres: 8_000); // the job's coverage holds both days

        var saved = _svc.GetJob("f", job.TaskName)!;
        Assert.Multiple(() =>
        {
            Assert.That(onResume.DistanceTraveledMeters, Is.EqualTo(100));
            Assert.That(onResume.UTurnCount, Is.EqualTo(1));
            Assert.That(onResume.AreaWorkedHectares, Is.EqualTo(0.5).Within(1e-9));
            Assert.That(saved.DistanceTraveledMeters, Is.EqualTo(150));
            Assert.That(saved.UTurnCount, Is.EqualTo(3));
            Assert.That(saved.AreaWorkedHectares, Is.EqualTo(0.8).Within(1e-9));
        });
    }

    [Test]
    public void SaveActiveJob_writes_the_totals_and_keeps_the_job_open()
    {
        SeedField("f");
        var job = _svc.CreateJob("f", "spraying", "");
        _svc.CountDriven(250);
        _svc.CountUTurn();

        _svc.SaveActiveJob(workedAreaSquareMetres: 2_500);

        var saved = _svc.GetJob("f", job.TaskName)!;
        Assert.Multiple(() =>
        {
            Assert.That(_svc.ActiveJob, Is.SameAs(job), "the field is still open");
            Assert.That(saved.Status, Is.EqualTo(JobStatus.InProgress));
            Assert.That(saved.DistanceTraveledMeters, Is.EqualTo(250));
            Assert.That(saved.UTurnCount, Is.EqualTo(1));
            Assert.That(saved.AreaWorkedHectares, Is.EqualTo(0.25).Within(1e-9));
        });
    }

    [Test]
    public void A_save_without_an_area_keeps_the_area_the_job_has()
    {
        SeedField("f");
        var job = _svc.CreateJob("f", "spraying", "");
        _svc.SaveActiveJob(workedAreaSquareMetres: 30_000);

        _svc.SuspendCurrentJob();

        Assert.That(_svc.GetJob("f", job.TaskName)!.AreaWorkedHectares, Is.EqualTo(3).Within(1e-9));
    }

    [Test]
    public void CloseCurrentJob_writes_the_totals_counted()
    {
        SeedField("f");
        var job = _svc.CreateJob("f", "spraying", "");
        _svc.CountDriven(75);
        _svc.CountUTurn();

        _svc.CloseCurrentJob();

        var saved = _svc.GetJob("f", job.TaskName)!;
        Assert.That(saved.DistanceTraveledMeters, Is.EqualTo(75));
        Assert.That(saved.UTurnCount, Is.EqualTo(1));
    }
}
