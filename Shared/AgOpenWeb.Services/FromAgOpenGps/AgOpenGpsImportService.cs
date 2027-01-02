// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Concurrent;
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
/// <param name="Connects">A caster that is now the one AgOpenWeb connects to, as NTRIP was on in AgIO.</param>
public sealed record AgOpenGpsImported(AgOpenGpsItem Item, string Reason, bool Connects = false);

/// <summary>
/// File / Application Menu › Import from AgOpenGPS (fork only): an AgOpenGPS folder on this computer, or its .zip sent
/// from the page, is read and listed (<see cref="AgOpenGpsFolder"/>), and what the operator ticks comes in through the
/// importers AgOpenWeb has always had: the profiles (<see cref="AgOpenGpsProfileImport"/>), AgIO's caster
/// (<see cref="INtripProfileService.LoadProfilesAsync"/>) and the fields (copied; each converted the first time it is opened).
/// <para><b>AgOpenGPS's folder is only read, and nothing AgOpenWeb has is written over</b>: an item whose name is taken comes
/// in under another one ("name (AOG)"), and only if ticked. The pair in use stays as it is.</para>
/// <para><b>Offered once by itself</b>: at a start with nothing of the operator's in AgOpenWeb yet and an AgOpenGPS folder on
/// this computer, the folder is listed and the page opens the panel on it (<c>offer</c> in the state). Nothing comes in
/// until Import is pressed.</para>
/// <para><b>Threads.</b> The host loop owns the state: every command and every answer of the worker is taken there, and the
/// profiles and the caster come in there, as at a start. The folder is read and the fields are copied on a worker, one
/// job at a time (<c>_busy</c>), and a .zip's files are deleted there; the web server's thread unpacks a .zip (<see cref="TakeZip"/>) and reads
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
    private readonly Func<bool> _steering;

    private Stage _stage;
    private string _root = "", _source = "", _problem = "";
    private string? _unpacked;                         // the .zip's folder, deleted once it is no longer listed
    private List<AgOpenGpsItem> _items = new();
    private List<AgOpenGpsImported> _report = new();
    // A choice sent for an older list is not taken, nor one for the list of a backend before this one (a page left open
    // over a restart): the numbers start anywhere.
    private long _listNumber = Random.Shared.Next(1 << 20) * (1L << 20);
    private int _done, _of;
    private bool _letGo;                               // closed while it was being read: the list goes as it comes
    private bool _opened;                              // the panel was opened since the start, by itself or by the operator
    private bool _byItself;                            // the list is the one the panel opened by itself on
    private bool _offer;                               // found at a first start: the page opens the panel by itself, once
    private bool _taken;                               // a screen asked for it, its panel not open yet: if never, offered at the next start
    private static readonly ConcurrentDictionary<string, bool> Writing = new(); // the fields being copied, by any backend of this process
    private static readonly object StagingGate = new(); // an empty staging folder is not taken away as another is made in it
    private int _busy;                                 // 1 while a folder is read, a .zip unpacked or fields copied
    private volatile bool _stopped;
    private long _version;
    private volatile AgOpenGpsImportSnapshot _snapshot = new(0, "{}");

    /// <param name="places">Where AgOpenGPS's folder is looked for; by definition this computer's Documents, and beside
    /// AgOpenWeb's own data folder.</param>
    /// <param name="worker">Runs a job off the host loop (a test runs it in place).</param>
    /// <param name="steering">Whether AutoSteer is on (any thread).</param>
    public AgOpenGpsImportService(IUiDispatcher host, IConfigurationService config, IVehicleProfileService vehicles,
        IToolProfileService tools, IFieldService fields, ISettingsService settings, INtripProfileService? ntrip = null,
        InstallerLockService? installerLock = null, ILoggerFactory? logs = null, string? dataRoot = null,
        IReadOnlyList<string>? places = null, Action<Action>? worker = null, Func<bool>? steering = null)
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
        _steering = steering ?? (() => false);
        Publish();
    }

    /// <summary>AutoSteer is on: nothing is read or unpacked then, as a big folder keeps the processor and the disk busy.</summary>
    public bool Refused => _steering();

    /// <summary>AgOpenWeb's data folder.</summary>
    public string DataRoot { get; }

    /// <summary>The state for the page (any thread).</summary>
    public AgOpenGpsImportSnapshot Snapshot => _snapshot;

    /// <summary>What a last run left half done goes (a .zip unpacked, a field half copied), and at a first start AgOpenGPS's
    /// folder is looked for.</summary>
    public void Start()
    {
        // Looked for now, before the web server takes a .zip: one sent as the old ones are being deleted is not among them.
        var left = new[] { Staging, FieldStaging }.Distinct().SelectMany(LeftIn).Where(f => !Writing.ContainsKey(f)).ToList();
        if (left.Count > 0) _worker(() => left.ForEach(DeleteFolder));
        _host.Post(OfferAtFirstStart);
    }

    /// <summary>Whether this is still a first start: nothing of the operator's in AgOpenWeb (no field, no vehicle or tool but
    /// the app's own Default), and the import never offered nor opened.</summary>
    private bool IsFirstStart()
    {
        if (_stopped || _settings.Settings.AgOpenGpsImportOffered || _stage != Stage.None) return false;
        try
        {
            var have = Names();
            return have.Fields.Count == 0
                && have.Vehicles.Concat(have.Tools).All(n => string.Equals(n, "Default", StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex)
        {
            _log?.LogWarning(ex, "[AgOpenGPS import] What AgOpenWeb has could not be read");
            return false; // not known to be empty
        }
    }

    /// <summary>At a first start the page is told when there is an AgOpenGPS folder on this computer. Only looked for: a big
    /// one is not read at every start until somebody looks.</summary>
    private void OfferAtFirstStart()
    {
        if (!IsFirstStart()) return;
        _worker(() =>
        {
            try { if (!Places().Any()) return; }
            catch (Exception ex)
            {
                _log?.LogWarning(ex, "[AgOpenGPS import] AgOpenGPS's folder could not be looked for");
                return;
            }
            _host.Post(() =>
            {
                if (!_opened && !IsFirstStart()) return;
                _offer = true;
                if (_opened) Offered(); // by the operator, while the folder was looked for
                else Publish();
            });
        });
    }

    /// <summary>A screen with nothing else going on would open the panel now: still a first start, the folder is read, and that
    /// screen opens it on <c>byItself</c>; something made since, the offer goes.</summary>
    public void TakeOffer()
    {
        OwnerThread.Assert(_host, "AgOpenGPS import");
        if (!_offer || _steering()) return;
        if (!IsFirstStart())
        {
            _offer = false;
            Publish();
            return;
        }
        if (!TakeTurn()) return; // asked again a second later
        Forget(); // the offer too, told with the reading below: told before it, the screen that asked took it as withdrawn
        _taken = true;
        _byItself = true;
        Read(() => Places().FirstOrDefault(), "AgOpenGPS", null, given: false);
    }

    /// <summary>The panel was opened, by itself or by the operator: it does not open by itself again, at no start.</summary>
    public void Offered()
    {
        OwnerThread.Assert(_host, "AgOpenGPS import");
        _opened = true;
        if (!_offer && !_taken) return;
        bool told = _offer;
        _offer = _taken = false;
        _settings.Settings.AgOpenGpsImportOffered = true;
        bool queued = _settings.Save();
        _worker(() =>
        {
            if (!queued || !_settings.FlushWrites(TimeSpan.FromSeconds(5)))
                _log?.LogWarning("[AgOpenGPS import] That the import was offered could not be saved: it is offered again at the next start");
        });
        if (told) Publish();
    }

    /// <summary>No more fields copied after the one under way.</summary>
    public void Stop() => _stopped = true;

    private string Staging => Path.Combine(DataRoot, StagingFolder);

    private string FieldsRoot => _settings.Settings.FieldsDirectory is { Length: > 0 } set ? set : Path.Combine(DataRoot, "Fields");

    /// <summary>Beside the fields folder, so a field whole is moved in, never copied in place; in it when it is a drive of
    /// its own (<c>D:\</c>, a card): a folder can't be moved from one drive to another.</summary>
    private string FieldStaging => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(FieldsRoot)) ?? FieldsRoot, StagingFolder);

    /// <summary>The page was opened, or asks for more after an import: what was imported from is read again, and with nothing
    /// read yet AgOpenGPS's folder on this computer is looked for. A list up stays, as a .zip's would have to be sent
    /// again.</summary>
    public void Open()
    {
        OwnerThread.Assert(_host, "AgOpenGPS import");
        _letGo = false;
        Offered();
        if ((_stage == Stage.Listed && _items.Count > 0) || !TakeTurn()) return;
        if (_stage == Stage.Done && _root.Length > 0)
        {
            _report = new();
            string again = _root;
            Read(() => again, _source, _unpacked);
            return;
        }
        Forget();
        Read(() => Places().FirstOrDefault(), "AgOpenGPS", null, given: false);
    }

    /// <summary>Reads the folder the operator gave.</summary>
    public void Look(string folder)
    {
        OwnerThread.Assert(_host, "AgOpenGPS import");
        _letGo = false;
        if (!TakeTurn()) return;
        Forget();
        Read(() => AgOpenGpsFolder.Resolve(folder) is { } root && !IsOwn(root) ? root : null, folder.Trim(), null);
    }

    /// <summary>A .zip of AgOpenGPS's folder sent from the page (the web server's thread; one at a time). Null when it is
    /// taken and being read, else why not.</summary>
    public string? TakeZip(byte[] zip, string name)
    {
        if (!TakeTurn()) return "busy";
        string into = Path.Combine(Staging, ZipPrefix + Guid.NewGuid().ToString("N"));
        string? why;
        try
        {
            lock (StagingGate) Directory.CreateDirectory(into);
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
            _host.Post(() => // closed meanwhile: what was listed before it goes
            {
                if (_letGo && TakeTurn()) { Forget(); EndTurn(); }
                _letGo = false;
            });
            return why;
        }
        string label = Path.GetFileName(name.Replace('\\', '/').Split('/')[^1]);
        _host.Post(() =>
        {
            Forget();
            Read(() => into, label.Length > 0 ? label : "AgOpenGPS", into);
        });
        return null;
    }

    /// <summary>The page was closed: the list goes, and the .zip's files with it; one still being read goes as its list comes.
    /// An import under way goes on, and its report waits for the page.</summary>
    public void Close()
    {
        OwnerThread.Assert(_host, "AgOpenGPS import");
        if (!TakeTurn())
        {
            _letGo = _stage != Stage.Copying;
            return;
        }
        Forget();
        EndTurn();
    }

    /// <summary>One thing at a time, whichever thread asks: a folder read, a .zip unpacked, an import. False while another is.</summary>
    private bool TakeTurn() => Interlocked.CompareExchange(ref _busy, 1, 0) == 0;

    /// <summary>The turn given back (host loop) and the state told.</summary>
    private void EndTurn()
    {
        Interlocked.Exchange(ref _busy, 0);
        Publish();
    }

    private void Forget()
    {
        if (_unpacked is { } old) _worker(() => DeleteFolder(old));
        _unpacked = null;
        _stage = Stage.None;
        _items = new();
        _report = new();
        _root = _source = _problem = "";
        _offer = _byItself = false;
    }

    /// <summary>Finds and reads a folder on the worker (one on a network may take long to answer), with the turn taken; it is
    /// given back with the list.</summary>
    /// <param name="find">The folder, null when there is none.</param>
    /// <param name="given">The operator named it (told when nothing is there), not one looked for by itself.</param>
    private void Read(Func<string?> find, string source, string? unpacked, bool given = true)
    {
        (_root, _source, _unpacked, _problem, _done, _of) = ("", source, unpacked, "", 0, 0);
        AgOpenWebNames have;
        try { have = Names(); }
        catch (Exception ex)
        {
            _log?.LogWarning(ex, "[AgOpenGPS import] What AgOpenWeb has could not be read");
            _stage = Stage.None;
            _problem = AgOpenGpsReason.Unreadable;
            EndTurn();
            return;
        }
        _stage = Stage.Reading;
        Publish();
        _worker(() =>
        {
            string? root = null;
            List<AgOpenGpsItem> items = new();
            try
            {
                root = find();
                if (root is not null) items = AgOpenGpsFolder.Scan(root, have, _fields, Told());
            }
            catch (Exception ex) { _log?.LogWarning(ex, "[AgOpenGPS import] The folder could not be read"); }
            _host.Post(() =>
            {
                if (_letGo || root is null)
                {
                    Forget();
                    if (!_letGo && given) (_source, _problem) = (source, "noData");
                    _letGo = false;
                    EndTurn();
                    return;
                }
                _root = root;
                if (_unpacked is null) _source = root;
                _items = items;
                _listNumber++;
                _stage = Stage.Listed;
                if (items.Count == 0) _problem = "noData";
                _log?.LogInformation("[AgOpenGPS import] {Source}: {Count} things found", _source, items.Count);
                EndTurn();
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
        if (_stage != Stage.Listed) return "The list is not ready yet.";
        if (listNumber != _listNumber) return "The list changed: choose again.";
        var chosen = ticked.Distinct().Where(i => i >= 0 && i < _items.Count).OrderBy(i => i).Select(i => _items[i])
            .Where(i => i.Reason.Length == 0).ToList();
        if (chosen.Count == 0) return "Nothing is ticked.";

        if (!TakeTurn()) return "The list is not ready yet.";
        _stage = Stage.Copying;
        var report = ImportProfiles(chosen);
        var fields = chosen.Where(i => i.Kind == AgOpenGpsItemKind.Field).ToList();
        (_done, _of) = (0, fields.Count);
        Publish();

        string fieldsRoot = FieldsRoot, staging = FieldStaging;
        var tell = Told();
        _ = ImportCastersAsync(chosen.Where(i => i.Kind == AgOpenGpsItemKind.Caster).ToList()).ContinueWith(casters => _worker(() =>
        {
            if (casters.IsCompletedSuccessfully) report.AddRange(casters.Result);
            else
            {
                _log?.LogWarning(casters.Exception, "[AgOpenGPS import] The NTRIP caster could not be imported");
                report.AddRange(chosen.Where(i => i.Kind == AgOpenGpsItemKind.Caster).Select(c => new AgOpenGpsImported(c, AgOpenGpsReason.NotSaved)));
            }
            for (int i = 0; i < fields.Count; i++)
            {
                tell(i, fields.Count);
                report.Add(_stopped ? new AgOpenGpsImported(fields[i], AgOpenGpsReason.NotSaved) : CopyField(fields[i], fieldsRoot, staging));
            }
            RemoveIfEmpty(staging);
            // A .zip's files stay until the report is closed: Import More reads them again.
            _host.Post(() =>
            {
                _report = report;
                _stage = Stage.Done;
                LogReport();
                EndTurn();
            });
        }), TaskContinuationOptions.ExecuteSynchronously);
        return null;
    }

    private List<AgOpenGpsImported> ImportProfiles(List<AgOpenGpsItem> chosen)
    {
        var report = new List<AgOpenGpsImported>();
        var profiles = chosen.Where(i => i.Kind is AgOpenGpsItemKind.Vehicle or AgOpenGpsItemKind.Tool or AgOpenGpsItemKind.Combined).ToList();
        if (profiles.Count == 0) return report;
        if (ProfilesLocked()) return profiles.Select(p => new AgOpenGpsImported(p, AgOpenGpsReason.Locked)).ToList();

        // Each one's name is settled before any comes in, looked at again now: neither one made since the list was read nor
        // another of these ("Drill" coming in as "Drill (AOG)" beside AgOpenGPS's own "Drill (AOG)") is written over.
        AgOpenGpsImport came = AgOpenGpsImport.None;
        try
        {
            var have = Names();
            var takenVehicles = new HashSet<string>(have.Vehicles, StringComparer.OrdinalIgnoreCase);
            var takenTools = new HashSet<string>(have.Tools, StringComparer.OrdinalIgnoreCase);
            profiles = profiles.Select(p =>
            {
                var taken = p.Kind == AgOpenGpsItemKind.Tool ? takenTools : takenVehicles;
                string name = taken.Contains(p.ComesInAs) ? AgOpenGpsFolder.FreeName(p.Name, taken.Contains) : p.ComesInAs;
                taken.Add(name);
                return p with { ComesInAs = name };
            }).ToList();
            came = _config.ImportAgOpenGpsProfiles(_root, (folder, name) =>
                profiles.FirstOrDefault(p => p.Kind == (folder == AgOpenGpsProfileImport.ToolProfilesFolder ? AgOpenGpsItemKind.Tool : AgOpenGpsItemKind.Vehicle)
                    && p.Name == name)?.ComesInAs);
        }
        catch (Exception ex)
        {
            _log?.LogWarning(ex, "[AgOpenGPS import] The profiles could not be imported");
        }
        foreach (var p in profiles)
        {
            bool ok = p.Kind switch
            {
                AgOpenGpsItemKind.Vehicle => came.Vehicles.Contains(p.ComesInAs),
                AgOpenGpsItemKind.Tool => came.Tools.Contains(p.ComesInAs),
                _ => CopyCombined(p, p.ComesInAs),
            };
            report.Add(new AgOpenGpsImported(p, ok ? "" : AgOpenGpsReason.NotSaved));
        }
        return report;
    }

    /// <summary>A file from before AgOpenGPS 6.8.2 goes among the vehicle profiles as it is: the vehicle profile service
    /// reads it, the tractor and its implement, as it is loaded.</summary>
    private bool CopyCombined(AgOpenGpsItem item, string name)
    {
        try
        {
            string temp = Path.Combine(Staging, FieldPrefix + Guid.NewGuid().ToString("N"));
            lock (StagingGate) Directory.CreateDirectory(temp);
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
        string? before = _ntrip?.DefaultProfile?.Id;
        string agIo = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(_ntrip?.ProfilesDirectory ?? Path.Combine(DataRoot, "x")))!,
            AgOpenGpsFolder.AgIoFolder);
        foreach (var c in casters)
        {
            string why = AgOpenGpsReason.NotSaved;
            NtripProfile? made = null;
            try
            {
                if (_ntrip is not null && NtripProfileService.ReadAgIoCaster(c.Path) is { } read)
                {
                    Directory.CreateDirectory(agIo);
                    File.Copy(c.Path, Path.Combine(agIo, Path.GetFileName(c.Path)), overwrite: true);
                    await _ntrip.LoadProfilesAsync();
                    made = _ntrip.Profiles.ToList().FirstOrDefault(p => IsCaster(p, read.Host, read.Port, read.Mount));
                    if (made is not null) why = "";
                }
            }
            catch (Exception ex) { _log?.LogWarning(ex, "[AgOpenGPS import] The NTRIP caster could not be imported"); }
            report.Add(new AgOpenGpsImported(made is null ? c : c with { ComesInAs = made.Name }, why, made is { IsDefault: true } && made.Id != before));
        }
        RemoveIfEmpty(agIo);
        return report;
    }

    /// <summary>A field copied aside, whole, then moved in: one the disk refuses part way leaves nothing behind.</summary>
    private AgOpenGpsImported CopyField(AgOpenGpsItem item, string fieldsRoot, string staging)
    {
        string aside = Path.Combine(staging, FieldPrefix + Guid.NewGuid().ToString("N"));
        string name = item.ComesInAs;
        Writing[aside] = true;
        try
        {
            if (FieldNames.ExistingTwin(fieldsRoot, name) is not null)
                name = AgOpenGpsFolder.FreeName(item.Name, n => FieldNames.ExistingTwin(fieldsRoot, n) is not null);
            lock (StagingGate) Directory.CreateDirectory(aside);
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
        finally { Writing.TryRemove(aside, out _); }
    }

    private bool ProfilesLocked() => _lock?.ViewAt() is { Locked: true } v && (v.Items & InstallerLockItem.Profiles) != 0;

    private AgOpenWebNames Names()
    {
        var casters = _ntrip?.Profiles.ToList() ?? new();
        return new AgOpenWebNames(_vehicles.GetAvailableProfiles(), _tools.GetAvailableProfiles(),
            _fields.GetAvailableFields(FieldsRoot), (host, port, mount) => HasCaster(casters, host, port, mount));
    }

    private static bool HasCaster(List<NtripProfile> profiles, string host, int port, string mount) =>
        profiles.Any(p => IsCaster(p, host, port, mount));

    private static bool IsCaster(NtripProfile p, string host, int port, string mount) =>
        string.Equals(p.CasterHost, host, StringComparison.OrdinalIgnoreCase)
        && p.CasterPort == port && string.Equals(p.MountPoint, mount, StringComparison.Ordinal);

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
        static object Row(AgOpenGpsItem i, bool connects = false) => new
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
            connects,
        };
        object state = new
        {
            stage = _stage.ToString().ToLowerInvariant(),
            source = _source,
            problem = _problem,
            list = _listNumber,
            offer = _offer,
            byItself = _byItself,
            done = _done,
            of = _of,
            items = _stage == Stage.Listed ? _items.Select(i => Row(i)) : Array.Empty<object>(),
            report = _stage == Stage.Done ? _report.Select(r => Row(r.Item with { Reason = r.Reason }, r.Connects)) : Array.Empty<object>(),
        };
        _snapshot = new AgOpenGpsImportSnapshot(Interlocked.Increment(ref _version), JsonSerializer.Serialize(state));
    }

    /// <summary>Only the folders this service makes there, by their whole name.</summary>
    private static IEnumerable<string> LeftIn(string staging)
    {
        string[] dirs;
        try { dirs = Directory.Exists(staging) ? Directory.GetDirectories(staging) : Array.Empty<string>(); }
        catch (Exception) { return Array.Empty<string>(); } // tried again at the next start
        return dirs.Where(dir =>
        {
            string name = Path.GetFileName(dir);
            string id = name.StartsWith(ZipPrefix, StringComparison.Ordinal) ? name[ZipPrefix.Length..]
                : name.StartsWith(FieldPrefix, StringComparison.Ordinal) ? name[FieldPrefix.Length..] : "";
            return Guid.TryParseExact(id, "N", out _);
        });
    }

    private static void DeleteFolder(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
        catch (Exception) { /* the next start deletes it */ }
        if (Path.GetDirectoryName(dir) is { } staging) RemoveIfEmpty(staging);
    }

    private static void RemoveIfEmpty(string staging)
    {
        try
        {
            lock (StagingGate)
                if (Directory.Exists(staging) && !Directory.EnumerateFileSystemEntries(staging).Any()) Directory.Delete(staging);
        }
        catch (Exception) { }
    }
}
