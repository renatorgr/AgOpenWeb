// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Ntrip;
using AgOpenWeb.Services.InstallerLock;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Profile;
using AgOpenWeb.Services.Threading;
using Microsoft.Extensions.Logging;

namespace AgOpenWeb.Services.FromAgOpenGps;

/// <summary>The wizard's state for the page: a number that goes up with every change, and the state as JSON.</summary>
public sealed record AgOpenGpsImportSnapshot(long Version, string Json);

/// <summary>What became of one item asked for.</summary>
public sealed record AgOpenGpsImported(AgOpenGpsItem Item, string Reason);

/// <summary>
/// File / Application Menu › Import from AgOpenGPS (fork only): an AgOpenGPS folder on this computer, or its .zip sent
/// from the page, is read and listed (<see cref="AgOpenGpsFolder"/>), and what the operator ticks comes in through the
/// importers AgOpenWeb has always had: the profiles (<see cref="AgOpenGpsProfileImport"/>), AgIO's caster
/// (<see cref="INtripProfileService.LoadProfilesAsync"/>) and the fields (copied; each converted the first time it is opened).
/// <para><b>AgOpenGPS's folder is only read, and nothing AgOpenWeb has is written over</b>: an item whose name is taken comes
/// in under another one ("name (AOG)"), and only if ticked. The pair in use stays as it is.</para>
/// <para><b>Threads.</b> The host loop owns the state: every command and every answer of the worker is taken there, and the
/// profiles and the caster come in there, as at a start. The folder is read and the fields are copied on a worker, one
/// job at a time (<c>_busy</c>); the web server's thread unpacks a .zip (<see cref="TakeZip"/>) and reads
/// <see cref="Snapshot"/> (one record replaced whole, volatile).</para>
/// </summary>
public sealed class AgOpenGpsImportService
{
    /// <summary>The app's own folder for a .zip unpacked and a field half copied; empty but while one is being read.</summary>
    public const string StagingFolder = "AogImport";
    private const string ZipPrefix = "zip-", FieldPrefix = "field-";
    private const int TellEveryMs = 250;

    private enum Stage { None, Reading, Copying, Listed, Done }

    private readonly IUiDispatcher _host;
    private readonly IConfigurationService _config;
    private readonly IVehicleProfileService _vehicles;
    private readonly IToolProfileService _tools;
    private readonly IFieldService _fields;
    private readonly INtripProfileService? _ntrip;
    private readonly ISettingsService _settings;
    private readonly InstallerLockService? _lock;
    private readonly ILogger? _log;
    private readonly IReadOnlyList<string> _places;
    private readonly Action<Action> _worker;

    private Stage _stage;
    private string _root = "", _source = "", _problem = "";
    private string? _unpacked;                         // the .zip's folder, deleted once it is no longer listed
    private List<AgOpenGpsItem> _items = new();
    private List<AgOpenGpsImported> _report = new();
    private long _listNumber;                          // a choice sent for an older list is not taken
    private int _done, _of;
    private int _busy;                                 // 1 while a folder is read, a .zip unpacked or fields copied
    private volatile bool _stopped;
    private long _version;
    private volatile AgOpenGpsImportSnapshot _snapshot = new(0, "{}");

    /// <param name="places">Where AgOpenGPS's folder is looked for; by definition this computer's Documents, and beside
    /// AgOpenWeb's own data folder.</param>
    /// <param name="worker">Runs a job off the host loop (a test runs it in place).</param>
    public AgOpenGpsImportService(IUiDispatcher host, IConfigurationService config, IVehicleProfileService vehicles,
        IToolProfileService tools, IFieldService fields, ISettingsService settings, INtripProfileService? ntrip = null,
        InstallerLockService? installerLock = null, ILoggerFactory? logs = null, string? dataRoot = null,
        IReadOnlyList<string>? places = null, Action<Action>? worker = null)
    {
        _host = host;
        _config = config;
        _vehicles = vehicles;
        _tools = tools;
        _fields = fields;
        _settings = settings;
        _ntrip = ntrip;
        _lock = installerLock;
        _log = logs?.CreateLogger("AgOpenGpsImport");
        DataRoot = dataRoot ?? AppDataRoot.Documents;
        _places = places ?? new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), Path.GetDirectoryName(Path.GetFullPath(DataRoot)) ?? "",
        };
        _worker = worker ?? (job => Task.Run(job));
        Publish();
    }

    /// <summary>AgOpenWeb's data folder.</summary>
    public string DataRoot { get; }

    /// <summary>The state for the page (any thread).</summary>
    public AgOpenGpsImportSnapshot Snapshot => _snapshot;

    /// <summary>What a last run left half done goes (a .zip unpacked, a field half copied).</summary>
    public void Start() => _worker(() =>
    {
        foreach (var dir in new[] { Staging, FieldStaging }.Distinct())
            CleanStaging(dir);
    });

    /// <summary>No more fields copied after the one under way.</summary>
    public void Stop() => _stopped = true;

    private string Staging => Path.Combine(DataRoot, StagingFolder);

    private string FieldsRoot => _settings.Settings.FieldsDirectory is { Length: > 0 } set ? set : Path.Combine(DataRoot, "Fields");

    /// <summary>Beside the fields folder, so a field whole is moved in, never copied in place.</summary>
    private string FieldStaging => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(FieldsRoot)) ?? DataRoot, StagingFolder);

    /// <summary>The page was opened, or asks for more after an import: with no list up, AgOpenGPS's folder on this computer is
    /// looked for and read. A list up stays, as a .zip's would have to be sent again.</summary>
    public void Open()
    {
        OwnerThread.Assert(_host, "AgOpenGPS import");
        if (_busy != 0 || (_stage == Stage.Listed && _items.Count > 0)) return;
        Forget();
        if (Places().FirstOrDefault() is { } found) Read(found, found, null);
        else Publish();
    }

    /// <summary>Reads the folder the operator gave.</summary>
    public void Look(string folder)
    {
        OwnerThread.Assert(_host, "AgOpenGPS import");
        if (_busy != 0) return;
        Forget();
        if (AgOpenGpsFolder.Resolve(folder) is { } root && !IsOwn(root)) Read(root, root, null);
        else { _problem = "noData"; _source = folder.Trim(); Publish(); }
    }

    /// <summary>A .zip of AgOpenGPS's folder sent from the page (the web server's thread; one at a time). Null when it is
    /// taken and being read, else why not.</summary>
    public string? TakeZip(byte[] zip, string name)
    {
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return "busy";
        string into = Path.Combine(Staging, ZipPrefix + Guid.NewGuid().ToString("N"));
        string? why;
        try
        {
            Directory.CreateDirectory(into);
            why = AgOpenGpsFolder.Unpack(zip, into);
        }
        catch (Exception ex)
        {
            _log?.LogWarning(ex, "[AgOpenGPS import] The .zip could not be unpacked");
            why = AgOpenGpsReason.NotSaved;
        }
        if (why is not null)
        {
            DeleteFolder(into);
            Interlocked.Exchange(ref _busy, 0);
            return why;
        }
        string label = Path.GetFileName(name.Replace('\\', '/').Split('/')[^1]);
        _host.Post(() =>
        {
            Forget();
            Interlocked.Exchange(ref _busy, 0); // Read takes it again, on this same turn of the host loop
            Read(into, label.Length > 0 ? label : "AgOpenGPS", into);
        });
        return null;
    }

    /// <summary>The page was closed, or another folder is wanted: the list goes, and the .zip's files with it.</summary>
    public void Close()
    {
        OwnerThread.Assert(_host, "AgOpenGPS import");
        if (_busy != 0) return;
        Forget();
        Publish();
    }

    private void Forget()
    {
        if (_unpacked is { } old) DeleteFolder(old);
        _unpacked = null;
        _stage = Stage.None;
        _items = new();
        _report = new();
        _root = _source = _problem = "";
    }

    private void Read(string root, string source, string? unpacked)
    {
        _busy = 1;
        _stage = Stage.Reading;
        (_root, _source, _unpacked, _problem, _done, _of) = (root, source, unpacked, "", 0, 0);
        var have = Names();
        Publish();
        _worker(() =>
        {
            List<AgOpenGpsItem> items;
            try { items = AgOpenGpsFolder.Scan(root, have, _fields, Told()); }
            catch (Exception ex)
            {
                _log?.LogWarning(ex, "[AgOpenGPS import] The folder could not be read");
                items = new();
            }
            _host.Post(() =>
            {
                _busy = 0;
                _items = items;
                _listNumber++;
                _stage = Stage.Listed;
                if (items.Count == 0) _problem = "noData";
                _log?.LogInformation("[AgOpenGPS import] {Source}: {Count} things found", _source, items.Count);
                Publish();
            });
        });
    }

    /// <summary>
    /// Brings in the items ticked (their places in the list, for the list numbered <paramref name="listNumber"/>). Null
    /// when it started, else the words to tell the operator.
    /// </summary>
    public string? Import(long listNumber, IReadOnlyCollection<int> ticked, bool autoSteerOn)
    {
        OwnerThread.Assert(_host, "AgOpenGPS import");
        if (autoSteerOn) return "Turn AutoSteer off before importing.";
        if (_busy != 0 || _stage != Stage.Listed) return "The list is not ready yet.";
        if (listNumber != _listNumber) return "The list changed: choose again.";
        var chosen = ticked.Distinct().Where(i => i >= 0 && i < _items.Count).OrderBy(i => i).Select(i => _items[i])
            .Where(i => i.Reason.Length == 0).ToList();
        if (chosen.Count == 0) return "Nothing is ticked.";

        _busy = 1;
        _stage = Stage.Copying;
        var report = new List<AgOpenGpsImported>();
        report.AddRange(ImportProfiles(chosen));
        var fields = chosen.Where(i => i.Kind == AgOpenGpsItemKind.Field).ToList();
        (_done, _of) = (0, fields.Count);
        Publish();

        string fieldsRoot = FieldsRoot, staging = FieldStaging;
        var tell = Told();
        _ = ImportCastersAsync(chosen.Where(i => i.Kind == AgOpenGpsItemKind.Caster).ToList()).ContinueWith(casters => _worker(() =>
        {
            report.AddRange(casters.Result);
            for (int i = 0; i < fields.Count && !_stopped; i++)
            {
                tell(i, fields.Count);
                report.Add(CopyField(fields[i], fieldsRoot, staging));
            }
            RemoveIfEmpty(staging);
            _host.Post(() =>
            {
                _busy = 0;
                _report = report;
                _stage = Stage.Done;
                if (_unpacked is { } old) DeleteFolder(old);
                _unpacked = null;
                LogReport();
                Publish();
            });
        }), TaskContinuationOptions.ExecuteSynchronously);
        return null;
    }

    private IEnumerable<AgOpenGpsImported> ImportProfiles(List<AgOpenGpsItem> chosen)
    {
        var profiles = chosen.Where(i => i.Kind is AgOpenGpsItemKind.Vehicle or AgOpenGpsItemKind.Tool or AgOpenGpsItemKind.Combined).ToList();
        if (profiles.Count == 0) yield break;
        if (ProfilesLocked())
        {
            foreach (var p in profiles) yield return new AgOpenGpsImported(p, AgOpenGpsReason.Locked);
            yield break;
        }
        // The names are looked at again now: one made since the list was read is not written over either.
        var have = Names();
        string NameOf(AgOpenGpsItem item)
        {
            bool Has(string n) => (item.Kind == AgOpenGpsItemKind.Tool ? have.Tools : have.Vehicles).Contains(n, StringComparer.OrdinalIgnoreCase);
            return Has(item.ComesInAs) ? AgOpenGpsFolder.FreeName(item.Name, Has) : item.ComesInAs;
        }
        AgOpenGpsImport came;
        try
        {
            came = _config.ImportAgOpenGpsProfiles(_root, (folder, name) =>
                profiles.FirstOrDefault(p => p.Kind == (folder == AgOpenGpsProfileImport.ToolProfilesFolder ? AgOpenGpsItemKind.Tool : AgOpenGpsItemKind.Vehicle)
                    && p.Name == name) is { } item ? NameOf(item) : null);
        }
        catch (Exception ex)
        {
            _log?.LogWarning(ex, "[AgOpenGPS import] The profiles could not be imported");
            came = AgOpenGpsImport.None;
        }
        foreach (var p in profiles)
        {
            string name = NameOf(p);
            bool ok = p.Kind switch
            {
                AgOpenGpsItemKind.Vehicle => came.Vehicles.Contains(name),
                AgOpenGpsItemKind.Tool => came.Tools.Contains(name),
                _ => CopyCombined(p, name),
            };
            yield return new AgOpenGpsImported(p with { ComesInAs = name }, ok ? "" : AgOpenGpsReason.NotSaved);
        }
    }

    /// <summary>A file from before AgOpenGPS 6.8.2 goes among the vehicle profiles as it is: the vehicle profile service
    /// reads it, the tractor and its implement, as it is loaded.</summary>
    private bool CopyCombined(AgOpenGpsItem item, string name)
    {
        try
        {
            string temp = Path.Combine(Staging, FieldPrefix + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try
            {
                string copy = Path.Combine(temp, name + ".XML");
                File.Copy(item.Path, copy);
                File.Move(copy, Path.Combine(_vehicles.VehiclesDirectory, name + ".XML"), overwrite: false);
            }
            finally { DeleteFolder(temp); }
            return true;
        }
        catch (Exception ex)
        {
            _log?.LogWarning(ex, "[AgOpenGPS import] The profile '{Name}' could not be copied", item.Name);
            return false;
        }
    }

    /// <summary>AgIO's settings file is copied where the NTRIP profiles look for it (the data folder's <c>AgIO</c>), which
    /// makes the profile and deletes the copy.</summary>
    private async Task<List<AgOpenGpsImported>> ImportCastersAsync(List<AgOpenGpsItem> casters)
    {
        var report = new List<AgOpenGpsImported>();
        if (casters.Count == 0) return report;
        // beside the NTRIP profiles' folder, where LoadProfilesAsync looks
        string agIo = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(_ntrip?.ProfilesDirectory ?? Path.Combine(DataRoot, "x")))!,
            AgOpenGpsFolder.AgIoFolder);
        foreach (var c in casters)
        {
            string why = AgOpenGpsReason.NotSaved;
            try
            {
                if (_ntrip is not null && NtripProfileService.ReadAgIoCaster(c.Path) is { } read)
                {
                    Directory.CreateDirectory(agIo);
                    File.Copy(c.Path, Path.Combine(agIo, Path.GetFileName(c.Path)), overwrite: true);
                    await _ntrip.LoadProfilesAsync();
                    if (HasCaster(_ntrip.Profiles.ToList(), read.Host, read.Port, read.Mount)) why = "";
                }
            }
            catch (Exception ex) { _log?.LogWarning(ex, "[AgOpenGPS import] The NTRIP caster could not be imported"); }
            report.Add(new AgOpenGpsImported(c, why));
        }
        RemoveIfEmpty(agIo);
        return report;
    }

    /// <summary>A field copied aside, whole, then moved in: one the disk refuses part way leaves nothing behind.</summary>
    private AgOpenGpsImported CopyField(AgOpenGpsItem item, string fieldsRoot, string staging)
    {
        string aside = Path.Combine(staging, FieldPrefix + Guid.NewGuid().ToString("N"));
        string name = item.ComesInAs;
        try
        {
            if (FieldNames.ExistingTwin(fieldsRoot, name) is not null)
                name = AgOpenGpsFolder.FreeName(item.Name, n => FieldNames.ExistingTwin(fieldsRoot, n) is not null);
            Directory.CreateDirectory(aside);
            Directory.CreateDirectory(fieldsRoot);
            foreach (var file in AgOpenGpsFolder.FieldFiles(item.Path))
                File.Copy(file, Path.Combine(aside, Path.GetFileName(file)));
            Directory.Move(aside, Path.Combine(fieldsRoot, name));
            return new AgOpenGpsImported(item with { ComesInAs = name }, "");
        }
        catch (Exception ex)
        {
            _log?.LogWarning(ex, "[AgOpenGPS import] The field '{Name}' could not be copied", item.Name);
            DeleteFolder(aside);
            return new AgOpenGpsImported(item, AgOpenGpsReason.NotSaved);
        }
    }

    private bool ProfilesLocked() => _lock?.ViewAt() is { Locked: true } v && (v.Items & InstallerLockItem.Profiles) != 0;

    private AgOpenWebNames Names()
    {
        var casters = _ntrip?.Profiles.ToList() ?? new();
        return new AgOpenWebNames(_vehicles.GetAvailableProfiles(), _tools.GetAvailableProfiles(),
            _fields.GetAvailableFields(FieldsRoot), (host, port, mount) => HasCaster(casters, host, port, mount));
    }

    private static bool HasCaster(List<NtripProfile> profiles, string host, int port, string mount) =>
        profiles.Any(p => string.Equals(p.CasterHost, host, StringComparison.OrdinalIgnoreCase)
            && p.CasterPort == port && string.Equals(p.MountPoint, mount, StringComparison.Ordinal));

    private IEnumerable<string> Places() => _places.Where(p => !string.IsNullOrEmpty(p))
        .Select(p => AgOpenGpsFolder.Resolve(Path.Combine(p, "AgOpenGPS"))).OfType<string>().Where(p => !IsOwn(p)).Distinct();

    /// <summary>AgOpenWeb's own data folder is no AgOpenGPS folder, whatever lies in it.</summary>
    private bool IsOwn(string root) => string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)),
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(DataRoot)), StringComparison.OrdinalIgnoreCase);

    /// <summary>The worker's progress, told at most every quarter of a second.</summary>
    private Action<int, int> Told()
    {
        long last = long.MinValue;
        return (done, of) =>
        {
            long now = Environment.TickCount64;
            if (last != long.MinValue && now - last < TellEveryMs) return;
            last = now;
            _host.Post(() => { if (_busy != 0) { (_done, _of) = (done, of); Publish(); } });
        };
    }

    private void LogReport()
    {
        string Of(AgOpenGpsImported r) => $"{r.Item.Kind} '{r.Item.Name}'" + (r.Item.ComesInAs != r.Item.Name ? $" as '{r.Item.ComesInAs}'" : "");
        var came = _report.Where(r => r.Reason.Length == 0).Select(Of).ToList();
        var not = _report.Where(r => r.Reason.Length > 0).Select(r => $"{Of(r)} ({r.Reason})").ToList();
        _log?.LogInformation("[AgOpenGPS import] From {Source}: {Count} came in: {Came}; not: {Not}", _source, came.Count,
            string.Join(", ", came), not.Count == 0 ? "none" : string.Join(", ", not));
    }

    private void Publish()
    {
        static object Row(AgOpenGpsItem i) => new
        {
            kind = i.Kind.ToString().ToLowerInvariant(),
            name = i.Name,
            saved = new DateTimeOffset(DateTime.SpecifyKind(i.SavedUtc, DateTimeKind.Utc)).ToUnixTimeMilliseconds(),
            taken = i.Taken,
            comesInAs = i.ComesInAs,
            why = i.Reason,
            ha = Math.Round(i.AreaHa, 2),
            tracks = i.Tracks,
            painted = i.Painted,
            host = i.Host,
            login = i.HasLogin,
        };
        object state = new
        {
            stage = _stage.ToString().ToLowerInvariant(),
            source = _source,
            problem = _problem,
            list = _listNumber,
            done = _done,
            of = _of,
            items = _stage == Stage.Listed ? _items.Select(Row) : Array.Empty<object>(),
            report = _stage == Stage.Done ? _report.Select(r => Row(r.Item with { Reason = r.Reason })) : Array.Empty<object>(),
        };
        _snapshot = new AgOpenGpsImportSnapshot(Interlocked.Increment(ref _version), JsonSerializer.Serialize(state));
    }

    /// <summary>Only the folders this service makes there, by their whole name.</summary>
    private static void CleanStaging(string staging)
    {
        try
        {
            if (!Directory.Exists(staging)) return;
            foreach (var dir in Directory.GetDirectories(staging))
            {
                string name = Path.GetFileName(dir);
                string id = name.StartsWith(ZipPrefix, StringComparison.Ordinal) ? name[ZipPrefix.Length..]
                    : name.StartsWith(FieldPrefix, StringComparison.Ordinal) ? name[FieldPrefix.Length..] : "";
                if (Guid.TryParseExact(id, "N", out _)) DeleteFolder(dir);
            }
            RemoveIfEmpty(staging);
        }
        catch (Exception) { /* tried again at the next start */ }
    }

    private static void DeleteFolder(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
        catch (Exception) { /* the next start deletes it */ }
        if (Path.GetDirectoryName(dir) is { } staging) RemoveIfEmpty(staging);
    }

    private static void RemoveIfEmpty(string staging)
    {
        try { if (Directory.Exists(staging) && !Directory.EnumerateFileSystemEntries(staging).Any()) Directory.Delete(staging); }
        catch (Exception) { }
    }
}
