// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.IO.Compression;
using System.Text.Json;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Services.FromAgOpenGps;
using AgOpenWeb.Services.InstallerLock;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Profile;
using AgOpenWeb.Services.Tool;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace AgOpenWeb.Services.Tests;

/// <summary>
/// The import wizard (File › Import from AgOpenGPS, fork only): a small made-up AgOpenGPS 6.8.6 folder is listed and what is
/// ticked comes in, on the real profile, field and NTRIP services; AgOpenGPS's folder stays byte for byte as it was, and
/// nothing AgOpenWeb has is written over.
/// </summary>
[TestFixture]
[NonParallelizable] // AGOPENWEB_DATA is process-wide
public class AgOpenGpsImportServiceTests
{
    private string _base = null!, _aog = null!, _data = null!;
    private string? _oldEnv;
    private readonly Host _host = new();
    private NtripProfileService _ntrip = null!;
    private ConfigurationStore _store = null!;
    private Vehicles _vehicles = null!;
    private Tools _tools = null!;
    private ISettingsService _settings = null!;
    private InstallerLockService? _lock;

    private sealed class Vehicles(string dir) : VehicleProfileService(NullLogger<VehicleProfileService>.Instance, dir);
    private sealed class Tools(string dir) : ToolProfileService(NullLogger<ToolProfileService>.Instance, dir);

    [SetUp]
    public void SetUp()
    {
        _later = null;
        _steering = false;
        _log = new();
        _base = Path.Combine(Path.GetTempPath(), "aow-aogwizard-" + Guid.NewGuid().ToString("N"));
        _aog = Path.Combine(_base, "AgOpenGPS");
        _data = Path.Combine(_base, "AgOpenWeb");
        Directory.CreateDirectory(Path.Combine(_data, "Vehicles"));
        Directory.CreateDirectory(Path.Combine(_data, "Tools"));
        _oldEnv = Environment.GetEnvironmentVariable(AppDataRoot.EnvVar);
        Environment.SetEnvironmentVariable(AppDataRoot.EnvVar, _base);
        _store = new ConfigurationStore();
        _vehicles = new Vehicles(Path.Combine(_data, "Vehicles"));
        _tools = new Tools(Path.Combine(_data, "Tools"));
        _settings = Substitute.For<ISettingsService>();
        _settings.Settings.Returns(new AppSettings { FieldsDirectory = Path.Combine(_data, "Fields") });
        _ntrip = new NtripProfileService(_settings, NullLogger<NtripProfileService>.Instance);
        _lock = null;
        WriteAgOpenGps();
    }

    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable(AppDataRoot.EnvVar, _oldEnv);
        try { Directory.Delete(_base, true); } catch { }
    }

    private AgOpenGpsImportService Service(params string[] places) => new(_host,
        new ConfigurationService(_vehicles, _tools, _settings, _store), _vehicles, _tools, new FieldService(), _settings, _ntrip,
        _lock, dataRoot: _data, places: places.Length == 0 ? null : places, worker: job => { if (_later is null) job(); else _later.Enqueue(job); },
        logs: _log, steering: () => _steering);

    private bool _steering;
    private Said _log = new();

    private sealed class Said : ILoggerFactory, ILogger
    {
        public List<string> Lines { get; } = new();
        public ILogger CreateLogger(string categoryName) => this;
        public void AddProvider(ILoggerProvider provider) { }
        public void Dispose() { }
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add(formatter(state, exception));
    }

    private Queue<Action>? _later; // set, the worker's jobs wait for RunLater

    private void RunLater()
    {
        _host.RunAll();
        while (_later!.TryDequeue(out var job)) { job(); _host.RunAll(); }
    }

    private JsonElement State(AgOpenGpsImportService s)
    {
        _host.RunAll();
        return JsonDocument.Parse(s.Snapshot.Json).RootElement;
    }

    private static List<(string Kind, string Name, string As, string Why)> Rows(JsonElement state, string list) =>
        state.GetProperty(list).EnumerateArray().Select(r => (r.GetProperty("kind").GetString()!, r.GetProperty("name").GetString()!,
            r.GetProperty("comesInAs").GetString()!, r.GetProperty("why").GetString()!)).ToList();

    private string? Import(AgOpenGpsImportService s, Func<(string Kind, string Name, string As, string Why), bool>? which = null)
    {
        var state = State(s);
        var rows = Rows(state, "items");
        var why = s.Import(state.GetProperty("list").GetInt64(),
            rows.Select((r, i) => (r, i)).Where(x => which?.Invoke(x.r) ?? true).Select(x => x.i).ToList(), autoSteerOn: false);
        _host.RunAll();
        return why;
    }

    [Test]
    public void The_folder_beside_ours_is_found_and_listed_and_all_of_it_comes_in()
    {
        string before = TreeOf(_aog);
        var s = Service();
        s.Open();
        var state = State(s);
        Assert.That(state.GetProperty("stage").GetString(), Is.EqualTo("listed"));
        Assert.That(state.GetProperty("source").GetString(), Is.EqualTo(_aog));
        var rows = Rows(state, "items");
        Assert.Multiple(() =>
        {
            Assert.That(rows.Where(r => r.Kind == "vehicle").Select(r => r.Name), Is.EquivalentTo(new[] { "Case Maxxum 135", "Valtra N134" }));
            Assert.That(rows.Where(r => r.Kind == "tool").Select(r => r.Name), Is.EquivalentTo(new[] { "Pulverizador 8 m", "Semeador 3 m" }));
            Assert.That(rows.Count(r => r.Kind == "caster"), Is.EqualTo(1));
            Assert.That(rows.Count(r => r.Kind == "field"), Is.EqualTo(Directory.GetDirectories(Path.Combine(_aog, "Fields")).Length));
            Assert.That(rows.Any(r => r.Kind == "combined"), Is.False, "a combined file AgOpenGPS converted is not listed beside what it became");
            Assert.That(rows.All(r => r.Why == "" && r.As.Length > 0), Is.True);
            Assert.That(state.GetProperty("items").EnumerateArray().Where(r => r.GetProperty("kind").GetString() == "field")
                .All(r => r.GetProperty("ha").GetDouble() > 0), Is.True, "each field with its area");
        });

        Assert.That(Import(s), Is.Null);
        var report = Rows(State(s), "report");
        Assert.Multiple(() =>
        {
            Assert.That(report.Count, Is.EqualTo(rows.Count));
            Assert.That(report.Where(r => r.Why != ""), Is.Empty);
            Assert.That(_vehicles.GetAvailableProfiles(), Is.EquivalentTo(new[] { "Case Maxxum 135", "Valtra N134" }));
            Assert.That(_tools.GetAvailableProfiles(), Is.EquivalentTo(new[] { "Pulverizador 8 m", "Semeador 3 m" }));
            Assert.That(_ntrip.Profiles, Has.Count.EqualTo(1));
            Assert.That(TreeOf(_aog), Is.EqualTo(before), "AgOpenGPS's folder is only read");
            Assert.That(Directory.Exists(Path.Combine(_data, AgOpenGpsImportService.StagingFolder)), Is.False, "nothing of the import is left");
        });
        Assert.That(Directory.Exists(Path.Combine(_data, "AgIO")), Is.False);
        // Asked for more, the folder is read again, now with what came in told as there already.
        s.Open();
        Assert.That(Rows(State(s), "items").Count(r => r.As != r.Name), Is.EqualTo(rows.Count - 1));
        // The measures of each, as the importer at a start reads them.
        var store = new ConfigurationStore();
        _vehicles.Load("Case Maxxum 135", store);
        Assert.That((store.Vehicle.Wheelbase, store.Vehicle.AntennaOffset), Is.EqualTo((2.7, 0.3)));
        // A field opens as any copied from AgOpenGPS: converted then, in our copy.
        string field = Directory.GetDirectories(Path.Combine(_data, "Fields")).First();
        Assert.That(new FieldService().LoadField(field).Boundary?.AreaHectares, Is.GreaterThan(0));
        Assert.That(TreeOf(_aog), Is.EqualTo(before));
    }

    [Test]
    public void One_implement_alone_keeps_the_hitches_of_the_others_and_nothing_else_comes_in()
    {
        var all = Service();
        all.Open();
        Import(all);
        var whole = new ConfigurationStore();
        _tools.Load("Semeador 3 m", whole);
        var wholeTractor = new ConfigurationStore();
        _vehicles.Load("Case Maxxum 135", wholeTractor);

        foreach (var f in Directory.GetFiles(Path.Combine(_data, "Tools")).Concat(Directory.GetFiles(Path.Combine(_data, "Vehicles")))) File.Delete(f);
        var s = Service();
        s.Open();
        Import(s, r => r.Name is "Semeador 3 m" or "Case Maxxum 135");
        Assert.That(_tools.GetAvailableProfiles(), Is.EqualTo(new[] { "Semeador 3 m" }));
        Assert.That(_vehicles.GetAvailableProfiles(), Is.EqualTo(new[] { "Case Maxxum 135" }));
        var one = new ConfigurationStore();
        _tools.Load("Semeador 3 m", one);
        var tractor = new ConfigurationStore();
        _vehicles.Load("Case Maxxum 135", tractor);
        Assert.Multiple(() =>
        {
            Assert.That(JsonSerializer.Serialize(one.Tool), Is.EqualTo(JsonSerializer.Serialize(whole.Tool)));
            Assert.That(JsonSerializer.Serialize(tractor.Vehicle), Is.EqualTo(JsonSerializer.Serialize(wholeTractor.Vehicle)),
                "the tractor's hitches come from the implements, chosen or not");
        });
    }

    [Test]
    public void What_we_have_is_never_written_over()
    {
        var first = Service();
        first.Open();
        Import(first);
        string ours = TreeOf(_data);

        var s = Service();
        s.Open();
        var rows = Rows(State(s), "items");
        Assert.Multiple(() =>
        {
            Assert.That(rows.Where(r => r.Kind != "caster").All(r => r.As == r.Name + " (AOG)" && r.Why == ""), Is.True, "each offered beside ours");
            Assert.That(rows.Single(r => r.Kind == "caster").Why, Is.EqualTo(AgOpenGpsReason.HaveCaster));
        });
        Assert.That(TreeOf(_data), Is.EqualTo(ours), "looking changes nothing");
        Import(s, r => r.Name == "Valtra N134" || r.Kind == "field");
        Assert.Multiple(() =>
        {
            Assert.That(_vehicles.GetAvailableProfiles(), Is.EquivalentTo(new[] { "Case Maxxum 135", "Valtra N134", "Valtra N134 (AOG)" }));
            Assert.That(Directory.GetDirectories(Path.Combine(_data, "Fields")), Has.Length.EqualTo(2 * rows.Count(r => r.Kind == "field")));
        });
        var again = Service();
        again.Open();
        Assert.That(Rows(State(again), "items").Single(r => r.Name == "Valtra N134").As, Is.EqualTo("Valtra N134 (AOG 2)"));
    }

    // CodeRabbit on fork #904: "Drill", ours too, came in as "Drill (AOG)" and AgOpenGPS's own "Drill (AOG)" went over it,
    // both told as imported.
    [Test]
    public void One_that_comes_in_under_another_name_never_takes_the_name_of_another_of_AgOpenGPSs()
    {
        var day = new DateTime(2026, 5, 2, 8, 0, 0, DateTimeKind.Utc);
        Settings("ToolProfiles/Drill.xml", day, ("setVehicle_toolWidth", "3"));
        Settings("ToolProfiles/Drill (AOG).xml", day, ("setVehicle_toolWidth", "4"));
        Settings("VehicleProfiles/Puma.xml", day, ("setVehicle_wheelbase", "2.9"));
        Settings("VehicleProfiles/Puma (AOG).xml", day, ("setVehicle_wheelbase", "3.1"));
        var ours = new ConfigurationStore();
        ours.Tool.Width = 12;
        _tools.Save("Drill", ours);
        _vehicles.Save("Puma", ours);

        var s = Service();
        s.Open();
        Import(s, r => r.Kind is "tool" or "vehicle");
        var report = Rows(State(s), "report").Where(r => r.Name.StartsWith("Drill") || r.Name.StartsWith("Puma")).ToList();
        double Width(string tool) { var store = new ConfigurationStore(); _tools.Load(tool, store); return store.Tool.Width; }
        double Wheelbase(string vehicle) { var store = new ConfigurationStore(); _vehicles.Load(vehicle, store); return store.Vehicle.Wheelbase; }
        Assert.Multiple(() =>
        {
            Assert.That(report.Select(r => (r.Name, r.As, r.Why)), Is.EquivalentTo(new[]
            {
                ("Drill", "Drill (AOG 2)", ""), ("Drill (AOG)", "Drill (AOG)", ""), ("Puma", "Puma (AOG 2)", ""), ("Puma (AOG)", "Puma (AOG)", ""),
            }));
            Assert.That((Width("Drill"), Width("Drill (AOG)"), Width("Drill (AOG 2)")), Is.EqualTo((12.0, 4.0, 3.0)));
            Assert.That((Wheelbase("Puma (AOG)"), Wheelbase("Puma (AOG 2)")), Is.EqualTo((3.1, 2.9)));
        });
    }

    [Test]
    public void The_panel_closed_lets_the_list_and_the_zips_files_go()
    {
        var s = Service(_base + "-nowhere");
        Assert.That(s.TakeZip(Zip(""), "x.zip"), Is.Null);
        Assert.That(State(s).GetProperty("stage").GetString(), Is.EqualTo("listed"));
        string staging = Path.Combine(_data, AgOpenGpsImportService.StagingFolder);
        Assert.That(Directory.Exists(staging), Is.True);
        s.Close();
        Assert.That(State(s).GetProperty("stage").GetString(), Is.EqualTo("none"));
        Assert.That(Directory.Exists(staging), Is.False);
        Assert.That(s.TakeZip(Zip(""), "x.zip"), Is.Null, "and the next one is taken");
    }

    [TestCase("AgOpenGPS/")]
    [TestCase("")]
    public void A_zip_of_the_folder_or_of_what_is_in_it_reads_the_same_and_keeps_the_newest_implement(string inZip)
    {
        var folder = Service();
        folder.Open();
        var listed = Rows(State(folder), "items");

        var s = Service(_base + "-nowhere");
        s.Open();
        Assert.That(State(s).GetProperty("stage").GetString(), Is.EqualTo("none"), "no folder on this computer");
        Assert.That(s.TakeZip(Zip(inZip), @"C:\Users\me\AgOpenGPS.zip"), Is.Null);
        Assert.That(s.TakeZip(Zip(inZip), "again.zip"), Is.EqualTo("busy"), "one at a time");
        var state = State(s);
        Assert.Multiple(() =>
        {
            Assert.That(state.GetProperty("source").GetString(), Is.EqualTo("AgOpenGPS.zip"));
            Assert.That(Rows(state, "items"), Is.EqualTo(listed), "the newest profiles first, as in the folder");
        });
        Assert.That(Import(s), Is.Null);
        Assert.That(Rows(State(s), "report").Where(r => r.Why != ""), Is.Empty);

        s.Open(); // Import More
        Assert.That(Rows(State(s), "items").Select(r => r.Name), Is.EquivalentTo(listed.Select(r => r.Name)), "the same .zip again, not the folder on this computer");
        Assert.That(Import(s, r => r.Name == "Vinha"), Is.Null);
        s.Close();
        _host.RunAll();
        Assert.That(Directory.Exists(Path.Combine(_data, AgOpenGpsImportService.StagingFolder)), Is.False, "the .zip's files, a login among them, go with the report");
    }

    [Test]
    public void Import_More_reads_the_folder_imported_from_again_and_not_another()
    {
        string other = Path.Combine(_base, "Another farm");
        Directory.Move(_aog, other);
        Settings("VehicleProfiles/Somebody elses.xml", DateTime.UtcNow, ("setVehicle_wheelbase", "9")); // found by itself
        var s = Service();
        s.Look(other);
        Assert.That(Import(s, r => r.Name == "Vinha"), Is.Null);
        s.Open();
        var state = State(s);
        Assert.That(state.GetProperty("source").GetString(), Is.EqualTo(other));
        Assert.That(Rows(state, "items").Select(r => r.Name), Does.Contain("Long field").And.Not.Contain("Somebody elses"));
    }

    [Test]
    public void Closed_while_it_is_read_a_zips_list_and_files_go_as_the_list_comes()
    {
        _later = new();
        var s = Service(_base + "-nowhere");
        string staging = Path.Combine(_data, AgOpenGpsImportService.StagingFolder);
        Assert.That(s.TakeZip(Zip(""), "x.zip"), Is.Null);
        Assert.That(State(s).GetProperty("stage").GetString(), Is.EqualTo("reading"));
        s.Close();
        RunLater();
        Assert.That(State(s).GetProperty("stage").GetString(), Is.EqualTo("none"));
        Assert.That(Directory.Exists(staging), Is.False);

        // opened again before it was read: it is wanted after all
        Assert.That(s.TakeZip(Zip(""), "x.zip"), Is.Null);
        _host.RunAll();
        s.Close();
        s.Open();
        RunLater();
        Assert.That(State(s).GetProperty("stage").GetString(), Is.EqualTo("listed"));
    }

    // Windows' own "Compressed folder" writes an accent in the old code page of the computer, macOS as a letter and its accent apart.
    [TestCase(850, "Várzea do João")]
    [TestCase(65001, "Várzea do João")]
    [TestCase(65001, "Va\u0301rzea do Joa\u0303o")]
    public void A_name_with_accents_in_a_zip_comes_in_as_it_is_written(int codePage, string inZip)
    {
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true, System.Text.CodePagesEncodingProvider.Instance.GetEncoding(codePage) ?? System.Text.Encoding.UTF8))
            foreach (var name in new[] { $"AgOpenGPS/Fields/{inZip}/Field.txt", "AgOpenGPS/VehicleProfiles/T.xml" })
                using (var to = zip.CreateEntry(name).Open()) to.Write("x"u8);
        string into = Path.Combine(_base, "into");
        Assert.That(AgOpenGpsFolder.Unpack(ms.ToArray(), into), Is.Null);
        Assert.That(Directory.GetDirectories(Path.Combine(into, "Fields")).Select(Path.GetFileName), Is.EqualTo(new[] { "Várzea do João" }));
    }

    [Test]
    public void Two_AgOpenGPS_folders_in_a_zip_are_never_read_as_one()
    {
        string? Unpack(string name, params (string, string)[] files) => AgOpenGpsFolder.Unpack(MakeZip(files), Path.Combine(_base, name));
        string[] Files(string name) => Directory.GetFiles(Path.Combine(_base, name), "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(Path.Combine(_base, name), f).Replace('\\', '/') + "=" + File.ReadAllText(f)).Order(StringComparer.Ordinal).ToArray();
        Assert.Multiple(() =>
        {
            Assert.That(Unpack("a", ("AgOpenGPS/Fields/Home/Field.txt", "new"), ("AgOpenGPS backup/Fields/Home/Field.txt", "old"),
                ("AgOpenGPS backup/Fields/Home/TrackLines.txt", "old")), Is.EqualTo("twoFolders"));
            Assert.That(Directory.Exists(Path.Combine(_base, "a")), Is.False, "nothing unpacked");
            // a backup kept in AgOpenGPS's own folder is left out
            Assert.That(Unpack("b", ("AgOpenGPS/Fields/Home/Field.txt", "new"), ("AgOpenGPS/Backup/Fields/Home/Field.txt", "old"),
                ("AgOpenGPS/Backup/Fields/Home/TrackLines.txt", "old")), Is.Null);
            Assert.That(Files("b"), Is.EqualTo(new[] { "Fields/Home/Field.txt=new" }));
            // a folder of the same name beside it that is not AgOpenGPS's does not hide it
            Assert.That(Unpack("c", ("Fields/readme.txt", "x"), ("Vehicles/car.jpg", "x"), ("AgOpenGPS/Fields/Home/Field.txt", "new"),
                ("AgOpenGPS/VehicleProfiles/T.xml", "t")), Is.Null);
            Assert.That(Files("c"), Is.EqualTo(new[] { "Fields/Home/Field.txt=new", "VehicleProfiles/T.xml=t" }));
        });
    }

    [Test]
    public void A_caster_in_two_of_AgIOs_profiles_is_listed_once_and_the_report_says_its_name_here()
    {
        File.Copy(Path.Combine(_aog, "AgIO", "Farm.XML"), Path.Combine(_aog, "AgIO", "Farm copy.XML"));
        var s = Service();
        s.Open();
        Assert.That(Rows(State(s), "items").Count(r => r.Kind == "caster"), Is.EqualTo(1));
        Assert.That(Import(s, r => r.Kind == "caster"), Is.Null);
        var row = State(s).GetProperty("report").EnumerateArray().Single();
        Assert.Multiple(() =>
        {
            Assert.That(row.GetProperty("comesInAs").GetString(), Is.EqualTo(_ntrip.Profiles.Single().Name));
            Assert.That(row.GetProperty("connects").GetBoolean(), Is.True, "NTRIP was on in AgIO and there was no default here");
        });
    }

    [Test]
    public void Casters_that_fail_are_said_so_and_the_rest_comes_in()
    {
        var broken = NSubstitute.Substitute.For<INtripProfileService>();
        NSubstitute.SubstituteExtensions.Returns(broken.Profiles, new List<AgOpenWeb.Models.Ntrip.NtripProfile>());
        NSubstitute.SubstituteExtensions.Returns(broken.DefaultProfile, _ => throw new IOException("the disk"));
        var s = new AgOpenGpsImportService(_host, new ConfigurationService(_vehicles, _tools, _settings, _store), _vehicles, _tools, new FieldService(),
            _settings, broken, dataRoot: _data, worker: job => job());
        s.Open();
        Assert.That(Import(s, r => r.Kind == "caster" || r.Name == "Vinha"), Is.Null);
        var state = State(s);
        Assert.That(state.GetProperty("stage").GetString(), Is.EqualTo("done"));
        Assert.That(Rows(state, "report").Select(r => (r.Kind, r.Why)), Is.EqualTo(new[] { ("caster", "notSaved"), ("field", "") }));
    }

    [Test]
    public void A_choice_made_on_the_list_of_the_app_before_a_restart_is_not_taken()
    {
        var before = Service();
        before.Open();
        long old = State(before).GetProperty("list").GetInt64();
        var after = Service();
        after.Open();
        _host.RunAll();
        Assert.That(after.Import(old, new[] { 0 }, autoSteerOn: false), Is.EqualTo("The list changed: choose again."));
    }

    [Test]
    public void A_zip_gives_only_the_files_we_read_and_never_a_path_of_its_own()
    {
        string into = Path.Combine(_base, "into");
        var bytes = MakeZip(("AgOpenGPS/Fields/Vinha/Field.txt", "x"), ("AgOpenGPS/Fields/../../evil.txt", "x"), ("AgOpenGPS/Fields/Vinha/../../../evil.xml", "x"),
            ("../evil.xml", "x"), ("/AgOpenGPS/VehicleProfiles/..\\..\\evil.xml", "x"), ("AgOpenGPS/VehicleProfiles/run.exe", "x"),
            ("AgOpenGPS/VehicleProfiles/CON.xml", "x"), ("AgOpenGPS\\ToolProfiles\\Drill.xml", "x"), ("AgOpenGPS/Fields/Vinha/zISOXML/TASKDATA.XML", "x"));
        Assert.That(AgOpenGpsFolder.Unpack(bytes, into), Is.Null);
        Assert.That(Directory.GetFiles(_base, "*", SearchOption.AllDirectories).Where(f => !f.StartsWith(_aog, StringComparison.Ordinal))
            .Select(f => Path.GetRelativePath(_base, f).Replace('\\', '/')), Is.EquivalentTo(new[] { "into/Fields/Vinha/Field.txt", "into/ToolProfiles/Drill.xml" }));
    }

    [Test]
    public void A_file_that_is_no_zip_or_has_no_AgOpenGPS_data_is_said_so_and_leaves_nothing()
    {
        var s = Service(_base + "-nowhere");
        Assert.Multiple(() =>
        {
            Assert.That(s.TakeZip("not a zip at all"u8.ToArray(), "x.zip"), Is.EqualTo("notAZip"));
            Assert.That(s.TakeZip(MakeZip(("photos/me.jpg", "x")), "x.zip"), Is.EqualTo("noData"));
            Assert.That(Directory.Exists(Path.Combine(_data, AgOpenGpsImportService.StagingFolder)), Is.False);
            Assert.That(s.TakeZip(Zip(""), "x.zip"), Is.Null, "and the next one is taken");
        });
    }

    [Test]
    public void The_folder_is_found_from_Documents_from_its_Fields_and_never_our_own()
    {
        Assert.Multiple(() =>
        {
            Assert.That(AgOpenGpsFolder.Resolve(_base), Is.EqualTo(_aog));
            Assert.That(AgOpenGpsFolder.Resolve("\"" + _aog + Path.DirectorySeparatorChar + "\""), Is.EqualTo(_aog));
            Assert.That(AgOpenGpsFolder.Resolve(Path.Combine(_aog, "Fields")), Is.EqualTo(_aog));
            Assert.That(AgOpenGpsFolder.Resolve(Path.Combine(_base, "not there")), Is.Null);
            Assert.That(AgOpenGpsFolder.Resolve(""), Is.Null);
        });
        // A field copied from AgOpenGPS by hand lies in our own data folder: still not AgOpenGPS's.
        Directory.CreateDirectory(Path.Combine(_data, "Fields", "Vinha"));
        File.WriteAllText(Path.Combine(_data, "Fields", "Vinha", "Field.txt"), "x");
        var s = Service(_base + "-nowhere");
        s.Look(_data);
        Assert.That(State(s).GetProperty("problem").GetString(), Is.EqualTo("noData"));
    }

    [Test]
    public void The_login_is_never_in_what_the_page_gets()
    {
        var s = Service();
        s.Open();
        string json = State(s).GetRawText();
        var caster = NtripProfileService.ReadAgIoCaster(Directory.GetFiles(Path.Combine(_aog, "AgIO")).First(f => f.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)))!;
        Assert.That(caster.Password, Is.Not.Empty);
        Assert.That(json, Does.Not.Contain(caster.Password).And.Not.Contain(caster.User).And.Contain("\"login\":true"));
    }

    [Test]
    public void Files_that_do_not_read_are_listed_and_left_out_and_the_rest_comes_in()
    {
        File.WriteAllText(Path.Combine(_aog, "VehicleProfiles", "Broken.xml"), "<configuration><userSett");
        string bad = Path.Combine(_aog, "Fields", "Broken field");
        Directory.CreateDirectory(bad);
        File.WriteAllText(Path.Combine(bad, "Field.txt"), "");
        var s = Service();
        s.Open();
        var rows = Rows(State(s), "items");
        Assert.That(rows.Where(r => r.Why == AgOpenGpsReason.Unreadable).Select(r => r.Name), Does.Contain("Broken"));
        Assert.That(Import(s), Is.Null, "ticked or not, one that can't come in is left out");
        Assert.That(Rows(State(s), "report").Select(r => r.Name), Does.Not.Contain("Broken"));
        Assert.That(_vehicles.GetAvailableProfiles(), Does.Not.Contain("Broken"));
    }

    [Test]
    public void A_profile_from_before_6_8_2_comes_in_whole_and_loads_with_its_implement()
    {
        Directory.Delete(Path.Combine(_aog, "VehicleProfiles"), true);
        Directory.Delete(Path.Combine(_aog, "ToolProfiles"), true);
        var s = Service();
        s.Open();
        Assert.That(Rows(State(s), "items").Where(r => r.Kind == "combined").Select(r => r.Name), Does.Contain("Case Maxxum 135"));
        Import(s, r => r.Kind == "combined");
        Assert.That(Rows(State(s), "report").Where(r => r.Why != ""), Is.Empty);
        var store = new ConfigurationStore();
        Assert.That(_vehicles.Load("Case Maxxum 135", store), Is.True);
        Assert.That((store.Vehicle.Wheelbase, _vehicles.LastLoadCarriedTool), Is.EqualTo((2.55, true)));
    }

    [Test]
    public void Nothing_comes_in_with_AutoSteer_on_for_an_older_list_or_with_nothing_ticked()
    {
        var s = Service();
        s.Open();
        long list = State(s).GetProperty("list").GetInt64();
        Assert.Multiple(() =>
        {
            Assert.That(s.Import(list, new[] { 0 }, autoSteerOn: true), Does.Contain("AutoSteer"));
            Assert.That(s.Import(list - 1, new[] { 0 }, autoSteerOn: false), Does.Contain("changed"));
            Assert.That(s.Import(list, new[] { -1, 999 }, autoSteerOn: false), Does.Contain("ticked"));
            Assert.That(_vehicles.GetAvailableProfiles(), Is.Empty);
        });
        s.Close();
        Assert.That(State(s).GetProperty("stage").GetString(), Is.EqualTo("none"));
    }

    [Test]
    public void The_profiles_locked_by_the_installer_stay_out_and_the_fields_come_in()
    {
        _lock = new InstallerLockService(_host, folder: _data);
        _lock.Start();
        _host.RunAll();
        _lock.Command("lock.setPin", "1234");
        _lock.Command("lock.items", "profiles|1");
        _lock.Command("lock.lock", "");
        Assume.That(_lock.ViewAt().Locked && (_lock.ViewAt().Items & InstallerLockItem.Profiles) != 0);
        var s = Service();
        s.Open();
        Import(s);
        var report = Rows(State(s), "report");
        Assert.Multiple(() =>
        {
            Assert.That(report.Where(r => r.Kind is "vehicle" or "tool").All(r => r.Why == AgOpenGpsReason.Locked), Is.True);
            Assert.That(report.Where(r => r.Kind == "field").All(r => r.Why == ""), Is.True);
            Assert.That(_vehicles.GetAvailableProfiles(), Is.Empty);
        });
    }

    private bool Offered(AgOpenGpsImportService s) => State(s).GetProperty("offer").GetBoolean();

    private string Stage(AgOpenGpsImportService s) => State(s).GetProperty("stage").GetString()!;

    [Test]
    public void At_a_first_start_AgOpenGPSs_folder_is_only_looked_for_then_read_for_the_screen_that_asks_and_nothing_comes_in()
    {
        Directory.CreateDirectory(Path.Combine(_data, "Fields"));
        VehicleProfileJsonService.Save(Path.Combine(_data, "Vehicles"), "Default", new ConfigurationStore()); // the app's own is nobody's
        string before = TreeOf(_data), aog = TreeOf(_aog);
        var s = Service();
        s.Start();
        Assert.Multiple(() =>
        {
            Assert.That(Offered(s), Is.True);
            Assert.That(Stage(s), Is.EqualTo("none"), "a big folder is not read at every start");
            Assert.That(s.TakeZip([1, 2, 3], "x.zip"), Is.Not.EqualTo("busy"), "nor is a .zip kept waiting");
            Assert.That(_settings.Settings.AgOpenGpsImportOffered, Is.False, "until the panel opens");
        });

        var next = Service();
        next.Start();
        Assert.That(Offered(next), Is.True, "not opened yet: offered at the next start too");
        next.TakeOffer();
        var state = State(next);
        Assert.Multiple(() =>
        {
            Assert.That(Offered(next), Is.False);
            Assert.That(state.GetProperty("stage").GetString(), Is.EqualTo("listed"));
            Assert.That(state.GetProperty("byItself").GetBoolean(), Is.True);
            Assert.That(_settings.Settings.AgOpenGpsImportOffered, Is.False, "the screen that asked may have lost control by now");
        });
        next.Open(); // as the panel does as it opens
        Assert.Multiple(() =>
        {
            Assert.That(_settings.Settings.AgOpenGpsImportOffered, Is.True);
            Assert.That(State(next).GetProperty("list").GetInt64(), Is.EqualTo(state.GetProperty("list").GetInt64()), "the same list, not read again");
            Assert.That(State(next).GetProperty("byItself").GetBoolean(), Is.True);
            Assert.That(TreeOf(_data), Is.EqualTo(before), "nothing came in");
            Assert.That(TreeOf(_aog), Is.EqualTo(aog));
        });
        _settings.Received(1).Save();
        next.Close();
        next.Open();
        Assert.That(State(next).GetProperty("byItself").GetBoolean(), Is.False, "opened by the operator now");

        var third = Service();
        third.Start();
        Assert.That(Offered(third), Is.False, "once");
    }

    [TestCase("field")]
    [TestCase("vehicle")]
    [TestCase("tool")]
    [TestCase("no AgOpenGPS")]
    [TestCase("stopped")]
    public void It_is_not_offered_with_anything_of_the_operators_here_or_with_no_AgOpenGPS(string what)
    {
        if (what == "no AgOpenGPS") Directory.Delete(_aog, true); else Make(what);
        var s = Service();
        s.Start();
        if (what == "stopped") s.Stop();
        Assert.That(Offered(s), Is.False);
        Assert.That(_settings.Settings.AgOpenGpsImportOffered, Is.False);
    }

    private void Make(string what)
    {
        switch (what)
        {
            case "field": Directory.CreateDirectory(Path.Combine(_data, "Fields", "Vinha")); break;
            case "vehicle": VehicleProfileJsonService.Save(Path.Combine(_data, "Vehicles"), "Puma", new ConfigurationStore()); break;
            case "tool": _tools.Save("Drill", new ConfigurationStore()); break;
        }
    }

    [TestCase("field")]
    [TestCase("vehicle")]
    [TestCase("tool")]
    public void Something_made_since_the_start_takes_the_offer_away_before_the_panel_opens(string what)
    {
        var s = Service();
        s.Start();
        Assume.That(Offered(s), Is.True);
        Make(what);
        s.TakeOffer();
        Assert.Multiple(() =>
        {
            Assert.That(Offered(s), Is.False);
            Assert.That(State(s).GetProperty("byItself").GetBoolean(), Is.False);
            Assert.That(Stage(s), Is.EqualTo("none"));
        });
    }

    [Test]
    public void With_AutoSteer_on_the_offer_waits()
    {
        var s = Service();
        s.Start();
        _steering = true;
        s.TakeOffer();
        Assert.That((Offered(s), Stage(s)), Is.EqualTo((true, "none")));
        _steering = false;
        s.TakeOffer();
        Assert.That(Stage(s), Is.EqualTo("listed"));
    }

    // CodeRabbit on fork #907: a state with the offer gone and nothing read yet was told first, and the screen that asked did not open.
    [Test]
    public void The_offer_taken_is_told_with_the_folder_being_read_never_as_withdrawn()
    {
        var s = Service();
        s.Start();
        Assume.That(Offered(s), Is.True);
        long before = s.Snapshot.Version;
        _later = new(); // the folder is not read yet
        s.TakeOffer();
        Assert.That((s.Snapshot.Version - before, Stage(s), Offered(s), State(s).GetProperty("byItself").GetBoolean()),
            Is.EqualTo((1L, "reading", false, true)));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void Opened_by_the_operator_before_the_offer_is_taken_it_is_not_offered_over_it(bool lookedFor)
    {
        if (!lookedFor) _later = new(); // the folder is still being looked for as the panel is opened
        var s = Service();
        s.Start();
        _host.RunAll();
        Assume.That(Offered(s), Is.EqualTo(lookedFor));
        s.Open();
        s.TakeOffer(); // asked by a screen at the same moment
        if (!lookedFor) RunLater();
        Assert.That((Offered(s), Stage(s), State(s).GetProperty("byItself").GetBoolean()), Is.EqualTo((false, "listed", false)));
        s.Close();
        Assert.That((Offered(s), _settings.Settings.AgOpenGpsImportOffered), Is.EqualTo((false, true)));
    }

    [TestCase(true, 0)]
    [TestCase(false, 1)]
    public void That_it_was_offered_is_said_in_the_log_when_it_could_not_be_saved(bool saved, int lines)
    {
        _settings.Save().Returns(true);
        _settings.FlushWrites(Arg.Any<TimeSpan>()).Returns(saved);
        var s = Service();
        s.Start();
        _host.RunAll();
        s.TakeOffer();
        s.Open();
        Assert.That(_log.Lines.Count(l => l.Contains("could not be saved: it is offered again")), Is.EqualTo(lines));
    }

    [Test]
    public void What_a_last_run_left_goes_at_the_start_and_nothing_else_does()
    {
        string staging = Path.Combine(_data, AgOpenGpsImportService.StagingFolder);
        Directory.CreateDirectory(Path.Combine(staging, "zip-" + Guid.NewGuid().ToString("N"), "AgIO"));
        Directory.CreateDirectory(Path.Combine(staging, "mine"));
        Service().Start();
        Assert.That(Directory.GetDirectories(staging).Select(Path.GetFileName), Is.EqualTo(new[] { "mine" }));
    }

    /// <summary>Two tractors, two implements (the sprayer saved last), the combined file the first tractor had before 6.8.2,
    /// AgIO's caster and two fields, as AgOpenGPS 6.8.6 keeps them.</summary>
    private void WriteAgOpenGps()
    {
        var day = new DateTime(2026, 5, 1, 8, 0, 0, DateTimeKind.Utc);
        Settings("Vehicles/Case Maxxum 135.XML", day.AddYears(-2), ("setVehicle_wheelbase", "2.55"), ("setVehicle_toolWidth", "8"),
            ("setVehicle_numSections", "4"), ("setVehicle_antennaHeight", "2.9"));
        Settings("VehicleProfiles/Case Maxxum 135.xml", day, ("setVehicle_wheelbase", "2.7"), ("setVehicle_antennaOffset", "-0.3"),
            ("setAS_countsPerDegree", "112"));
        Settings("VehicleProfiles/Valtra N134.xml", day.AddDays(-9), ("setVehicle_wheelbase", "2.8"));
        Settings("ToolProfiles/Pulverizador 8 m.xml", day, ("setTool_isToolFront", "True"), ("setVehicle_hitchLength", "3.1"),
            ("setVehicle_toolWidth", "8"), ("setVehicle_goalPointLookAheadHold", "3.5"));
        Settings("ToolProfiles/Semeador 3 m.xml", day.AddDays(-30), ("setTool_isToolTrailing", "True"), ("setVehicle_hitchLength", "-1.7"),
            ("setVehicle_toolWidth", "3"));
        Settings("Environment/environment.xml", day, ("set_youTurnRadius", "8"));
        Settings("AgIO/Farm.XML", day, ("setNTRIP_casterURL", "caster.example.net"), ("setNTRIP_casterPort", "2102"), ("setNTRIP_mount", "NEAR"),
            ("setNTRIP_userName", "the-farmer"), ("setNTRIP_userPassword", "the-secret"), ("setNTRIP_isOn", "True"));
        foreach (var (name, side) in new[] { ("Long field", 300), ("Vinha", 120) })
        {
            string dir = Path.Combine(_aog, "Fields", name);
            Directory.CreateDirectory(dir);
            File.WriteAllLines(Path.Combine(dir, "Field.txt"), new[]
            {
                "2026-04-02 10:30:00", "$FieldDir", name, "$Offsets", "0,0", "Convergence", "0", "StartFix", "38.5,-8.1",
            });
            File.WriteAllLines(Path.Combine(dir, "Boundary.txt"), new[] { "$Boundary", "False", "4", "0,0,0", $"0,{side},0", $"100,{side},0", "100,0,0" });
            File.WriteAllText(Path.Combine(dir, "Flags.txt"), "$Flags\n0\n");
        }
    }

    private void Settings(string relative, DateTime savedUtc, params (string Name, string Value)[] settings)
    {
        string path = Path.Combine(_aog, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "<?xml version=\"1.0\" encoding=\"utf-8\"?><configuration><userSettings><AgOpenGPS.Properties.Settings>"
            + string.Concat(settings.Select(x => $"<setting name=\"{x.Name}\" serializeAs=\"String\"><value>{x.Value}</value></setting>"))
            + "</AgOpenGPS.Properties.Settings></userSettings></configuration>");
        File.SetLastWriteTimeUtc(path, savedUtc);
    }

    /// <summary>Every file under the folder with its bytes and its date.</summary>
    private static string TreeOf(string dir) => string.Join("\n", Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
        .Select(f => $"{Path.GetRelativePath(dir, f)} {File.GetLastWriteTimeUtc(f):O} {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f)))}"));

    private byte[] Zip(string prefix) => MakeZipOf(Directory.GetFiles(_aog, "*", SearchOption.AllDirectories)
        .Select(f => (prefix + Path.GetRelativePath(_aog, f).Replace('\\', '/'), File.ReadAllBytes(f), File.GetLastWriteTime(f))));

    private static byte[] MakeZip(params (string Name, string Text)[] files) =>
        MakeZipOf(files.Select(f => (f.Name, System.Text.Encoding.UTF8.GetBytes(f.Text), new DateTime(2026, 1, 1))));

    private static byte[] MakeZipOf(IEnumerable<(string Name, byte[] Bytes, DateTime Saved)> files)
    {
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, bytes, saved) in files)
            {
                var e = zip.CreateEntry(name);
                e.LastWriteTime = saved;
                using var to = e.Open();
                to.Write(bytes);
            }
        return ms.ToArray();
    }

    private sealed class Host : IUiDispatcher
    {
        private readonly Queue<Action> _waiting = new();
        public bool CheckAccess() => true;
        public void Post(Action action, UiDispatcherPriority priority = UiDispatcherPriority.Default) => _waiting.Enqueue(action);
        public Task InvokeAsync(Action action, UiDispatcherPriority priority = UiDispatcherPriority.Default)
        {
            _waiting.Enqueue(action);
            return Task.CompletedTask;
        }
        public void RunAll() { while (_waiting.TryDequeue(out var a)) a(); }
    }
}
