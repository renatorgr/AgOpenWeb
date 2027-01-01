// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Profile;

namespace AgOpenWeb.Services.FromAgOpenGps;

/// <summary>What an item of an AgOpenGPS folder is. Its name in lower case is the page's key.</summary>
public enum AgOpenGpsItemKind
{
    /// <summary>A tractor (AgOpenGPS 6.8.2 on, <c>VehicleProfiles</c>).</summary>
    Vehicle,
    /// <summary>An implement (AgOpenGPS 6.8.2 on, <c>ToolProfiles</c>).</summary>
    Tool,
    /// <summary>A tractor and its implement in one file (before 6.8.2, <c>Vehicles</c>).</summary>
    Combined,
    /// <summary>AgIO's NTRIP caster.</summary>
    Caster,
    /// <summary>A field.</summary>
    Field,
}

/// <summary>One thing found in an AgOpenGPS folder, read only: what the import wizard lists.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Name">Its name in AgOpenGPS (a caster's: its mount point).</param>
/// <param name="SavedUtc">When AgOpenGPS last saved it.</param>
public sealed record AgOpenGpsItem(AgOpenGpsItemKind Kind, string Name, DateTime SavedUtc)
{
    /// <summary>Its file (a field's folder), inside the folder looked at.</summary>
    public string Path { get; init; } = "";
    /// <summary>AgOpenWeb has one of this name: it comes in only if asked, under <see cref="ComesInAs"/>.</summary>
    public bool Taken { get; init; }
    /// <summary>The name it comes in under.</summary>
    public string ComesInAs { get; init; } = "";
    /// <summary>It can't come in, and why (a <see cref="AgOpenGpsReason"/> word); "" when it can.</summary>
    public string Reason { get; init; } = "";
    /// <summary>A field's area inside its boundary, hectares; 0 with none.</summary>
    public double AreaHa { get; init; }
    /// <summary>A field's guidance lines.</summary>
    public int Tracks { get; init; }
    /// <summary>A field with worked area saved in it.</summary>
    public bool Painted { get; init; }
    /// <summary>A caster's host and port. Its login is never told: only whether it has one.</summary>
    public string Host { get; init; } = "";
    public bool HasLogin { get; init; }
}

/// <summary>Why an item does not come in: the words are the page's.</summary>
public static class AgOpenGpsReason
{
    /// <summary>The file does not read, or a field's files don't.</summary>
    public const string Unreadable = "unreadable";
    /// <summary>A name AgOpenWeb can't use for a file or a folder.</summary>
    public const string BadName = "badName";
    /// <summary>AgOpenWeb already has this caster.</summary>
    public const string HaveCaster = "haveCaster";
    /// <summary>The disk refused it, or what it has does not save.</summary>
    public const string NotSaved = "notSaved";
    /// <summary>The installer locked profiles (File › Installer Lock).</summary>
    public const string Locked = "locked";
}

/// <summary>The names AgOpenWeb already has, so nothing of its own is ever written over.</summary>
public sealed record AgOpenWebNames(IReadOnlyCollection<string> Vehicles, IReadOnlyCollection<string> Tools,
    IReadOnlyCollection<string> Fields, Func<string, int, string, bool> HasCaster);

/// <summary>
/// Reading an AgOpenGPS folder for the import wizard (fork only): where its data is under the folder the operator gave,
/// what it holds, and the same folder in a <c>.zip</c> sent from the page. It only reads: nothing in AgOpenGPS's folder
/// is changed, moved or deleted. No state; called from <see cref="AgOpenGpsImportService"/>'s worker.
/// </summary>
public static class AgOpenGpsFolder
{
    public const string FieldsFolder = "Fields", AgIoFolder = "AgIO", CombinedFolder = "Vehicles";

    /// <summary>The folders of AgOpenGPS's data this reads.</summary>
    private static readonly string[] Known =
    {
        AgOpenGpsProfileImport.VehicleProfilesFolder, AgOpenGpsProfileImport.ToolProfilesFolder,
        AgOpenGpsProfileImport.EnvironmentFolder, FieldsFolder, AgIoFolder, CombinedFolder,
    };

    /// <summary>The largest .zip taken, what it may come to once unpacked, one file in it, and how many files.</summary>
    public const int MaxZipBytes = 128 * 1024 * 1024;
    public const long MaxUnpackedBytes = 1024L * 1024 * 1024, MaxFileBytes = 256L * 1024 * 1024;
    public const int MaxFiles = 30_000;

    /// <summary>
    /// AgOpenGPS's data folder from the one given: itself, the <c>AgOpenGPS</c> folder in it (Documents given), or the
    /// one above (its <c>Fields</c> given). Null when none of them holds AgOpenGPS data.
    /// </summary>
    public static string? Resolve(string? given)
    {
        string path = (given ?? "").Trim().Trim('"');
        if (path.Length == 0) return null;
        try
        {
            path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            if (!Directory.Exists(path)) return null;
            var tries = new List<string?> { path, Path.Combine(path, "AgOpenGPS") };
            if (Known.Contains(Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)) tries.Insert(0, Path.GetDirectoryName(path));
            return tries.FirstOrDefault(t => t is not null && HasData(t));
        }
        catch (Exception) { return null; } // not a path, or one the system refuses
    }

    /// <summary>A folder AgOpenGPS keeps its data in: profiles, or a field of its own (a folder with Field.txt).
    /// AgOpenWeb's own data folder has Fields and Vehicles too, in its own files: it is not one.</summary>
    private static bool HasData(string root) =>
        XmlFiles(root, AgOpenGpsProfileImport.VehicleProfilesFolder).Count > 0
        || XmlFiles(root, AgOpenGpsProfileImport.ToolProfilesFolder).Count > 0
        || XmlFiles(root, CombinedFolder).Count > 0
        || XmlFiles(root, AgIoFolder).Count > 0
        || FieldFolders(root).Any();

    /// <summary>What the folder holds, the profiles saved last first and the fields by name.</summary>
    /// <param name="tell">Told as the fields are read: how many of how many.</param>
    public static List<AgOpenGpsItem> Scan(string root, AgOpenWebNames have, IFieldService fields, Action<int, int>? tell = null)
    {
        var items = new List<AgOpenGpsItem>();
        var vehicles = Profiles(root, AgOpenGpsProfileImport.VehicleProfilesFolder, AgOpenGpsItemKind.Vehicle, have.Vehicles);
        items.AddRange(vehicles);
        items.AddRange(Profiles(root, AgOpenGpsProfileImport.ToolProfilesFolder, AgOpenGpsItemKind.Tool, have.Tools));
        // AgOpenGPS 6.8.2 on leaves the old combined file where it was once converted: the converted ones are the ones used.
        var converted = vehicles.Select(v => v.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        items.AddRange(Profiles(root, CombinedFolder, AgOpenGpsItemKind.Combined, have.Vehicles)
            .Where(c => !converted.Contains(c.Name)));
        items.AddRange(Casters(root, have));

        var folders = FieldFolders(root).ToList();
        var folderNames = folders.Select(f => Path.GetFileName(f)).ToList();
        for (int i = 0; i < folders.Count; i++)
        {
            tell?.Invoke(i, folders.Count);
            items.Add(Field(folders[i], have.Fields, fields, folderNames));
        }
        return items;
    }

    private static List<AgOpenGpsItem> Profiles(string root, string folder, AgOpenGpsItemKind kind, IReadOnlyCollection<string> have)
    {
        var list = new List<AgOpenGpsItem>();
        var files = XmlFiles(root, folder);
        var names = files.Select(f => Path.GetFileNameWithoutExtension(f)).ToList();
        foreach (var file in files)
        {
            string name = Path.GetFileNameWithoutExtension(file);
            string reason = "";
            try { if (AgOpenGpsSettings.Read(file).Count == 0) reason = AgOpenGpsReason.Unreadable; }
            catch (Exception) { reason = AgOpenGpsReason.Unreadable; }
            list.Add(Named(new AgOpenGpsItem(kind, name, File.GetLastWriteTimeUtc(file)) { Path = file, Reason = reason }, have, names));
        }
        return list.OrderByDescending(i => i.SavedUtc).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static IEnumerable<AgOpenGpsItem> Casters(string root, AgOpenWebNames have)
    {
        // AgIO keeps a file for each of its own profiles, often with the same caster in them: listed once, as last saved.
        var seen = new HashSet<(string, int, string)>();
        foreach (var file in XmlFiles(root, AgIoFolder).OrderByDescending(File.GetLastWriteTimeUtc))
        {
            NtripProfileService.AgIoCaster? c;
            try { c = NtripProfileService.ReadAgIoCaster(file); }
            catch (Exception) { continue; } // AgIO keeps other files there too
            if (c is null || NtripProfileService.IsAgIoShippedCaster(c.Host, c.Port, c.Mount, c.User, c.Password, c.IsOn)) continue;
            if (!seen.Add((c.Host.ToLowerInvariant(), c.Port, c.Mount))) continue;
            yield return new AgOpenGpsItem(AgOpenGpsItemKind.Caster, c.Mount, File.GetLastWriteTimeUtc(file))
            {
                Path = file,
                ComesInAs = c.Mount,
                Host = c.Host + ":" + c.Port.ToString(System.Globalization.CultureInfo.InvariantCulture),
                HasLogin = c.User.Length > 0,
                Reason = have.HasCaster(c.Host, c.Port, c.Mount) ? AgOpenGpsReason.HaveCaster : "",
            };
        }
    }

    private static AgOpenGpsItem Field(string folder, IReadOnlyCollection<string> have, IFieldService fields, List<string> others)
    {
        var item = new AgOpenGpsItem(AgOpenGpsItemKind.Field, Path.GetFileName(folder), LastSaved(folder)) { Path = folder };
        try
        {
            // PeekField and PeekTracks only read: the field is converted in AgOpenWeb's copy, the first time it is opened.
            var field = fields.PeekField(folder);
            item = item with
            {
                AreaHa = field.Boundary?.AreaHectares ?? 0,
                Painted = new FileInfo(Path.Combine(folder, "Sections.txt")) is { Exists: true, Length: > 0 },
            };
            try { item = item with { Tracks = fields.PeekTracks(folder).Count }; }
            catch (Exception) { /* its lines do not read: the field still comes in, and says so as it is opened */ }
        }
        catch (Exception) { item = item with { Reason = AgOpenGpsReason.Unreadable }; }
        return Named(item, have, others);
    }

    /// <summary>The name an item comes in under: its own, or "name (AOG)" (then "name (AOG 2)") when AgOpenWeb has it:
    /// one neither AgOpenWeb nor another of the folder's has.</summary>
    private static AgOpenGpsItem Named(AgOpenGpsItem item, IReadOnlyCollection<string> have, List<string> others)
    {
        if (!Models.FieldNames.TryCheck(item.Name, out var name, out _) || name != item.Name
            || (item.Kind != AgOpenGpsItemKind.Field && ProfileNames.WhyNot(name) is not null))
            return item with { ComesInAs = item.Name, Reason = item.Reason.Length > 0 ? item.Reason : AgOpenGpsReason.BadName };
        bool Has(string n) => have.Contains(n, StringComparer.OrdinalIgnoreCase);
        return Has(name) ? item with { Taken = true, ComesInAs = FreeName(name, n => Has(n) || others.Contains(n, StringComparer.OrdinalIgnoreCase)) } : item with { ComesInAs = name };
    }

    /// <summary>"name (AOG)", or with a number when that one is there too.</summary>
    public static string FreeName(string name, Func<string, bool> has)
    {
        string free = name + " (AOG)";
        for (int n = 2; has(free); n++)
            free = name + " (AOG " + n.ToString(System.Globalization.CultureInfo.InvariantCulture) + ")";
        return free;
    }

    private static DateTime LastSaved(string folder)
    {
        try { return Directory.EnumerateFiles(folder).Select(File.GetLastWriteTimeUtc).DefaultIfEmpty(Directory.GetLastWriteTimeUtc(folder)).Max(); }
        catch (Exception) { return Directory.GetLastWriteTimeUtc(folder); }
    }

    private static List<string> XmlFiles(string root, string folder)
    {
        string dir = Path.Combine(root, folder);
        try
        {
            return !Directory.Exists(dir) ? new List<string>() : Directory.EnumerateFiles(dir)
                .Where(f => string.Equals(Path.GetExtension(f), ".xml", StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f, StringComparer.Ordinal).ToList();
        }
        catch (Exception) { return new List<string>(); }
    }

    private static IEnumerable<string> FieldFolders(string root)
    {
        string dir = Path.Combine(root, FieldsFolder);
        try
        {
            return !Directory.Exists(dir) ? Array.Empty<string>() : Directory.GetDirectories(dir)
                .Where(d => File.Exists(Path.Combine(d, "Field.txt")))
                .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase).ToArray();
        }
        catch (Exception) { return Array.Empty<string>(); }
    }

    /// <summary>A field's files as AgOpenGPS keeps them: those of its folder, not its subfolders (its ISOXML exports).</summary>
    public static IEnumerable<string> FieldFiles(string folder) =>
        Directory.EnumerateFiles(folder).Where(f => !string.Equals(Path.GetFileName(f), "field.geojson", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Unpacks the AgOpenGPS data of a .zip into <paramref name="into"/> (an empty folder of the app's own). The zip may
    /// hold the AgOpenGPS folder, or what is in it. Only the files this reads are unpacked, each under a name checked
    /// here (no path of the zip's own is used), with its date, and counted as it is unpacked. Null when it went well,
    /// else why not.
    /// </summary>
    public static string? Unpack(byte[] zip, string into)
    {
        try
        {
            using var archive = OpenZip(zip);
            if (archive.Entries.Count > MaxFiles) return "tooMany";
            var parts = archive.Entries.Where(e => e.Name.Length > 0)
                .Select(e => (Entry: e, Path: e.FullName.Normalize().Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries)))
                .ToList();
            // The folder its data folders stand in, told by a profile or a field there ("Fields/readme.txt" beside AgOpenGPS's
            // folder is neither). Two of them, one beside the other (a backup, another farm's), are never read as one: a
            // field would get its boundary from one and its lines from the other. One inside the other is a backup in it.
            var roots = parts.Select(p => RootOf(p.Path)).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            roots = roots.Where(r => !roots.Any(o => o.Length < r.Length && r.StartsWith(o, StringComparison.OrdinalIgnoreCase))).ToList();
            if (roots.Count == 0) return "noData";
            if (roots.Count > 1) return "twoFolders";
            int depth = roots[0].Count(ch => ch == '/');
            long left = MaxUnpackedBytes;
            int taken = 0;
            foreach (var (entry, path) in parts)
            {
                if (path.Length <= depth || !string.Join('/', path).StartsWith(roots[0], StringComparison.OrdinalIgnoreCase)
                    || Target(path[depth..]) is not { } target) continue;
                string file = Path.Combine(into, target);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                long size = CopyCounted(entry, file, Math.Min(left, MaxFileBytes));
                if (size < 0) return "tooLarge";
                left -= size;
                taken++;
                try { File.SetLastWriteTimeUtc(file, entry.LastWriteTime.UtcDateTime); } // the newest profiles are the ones in use
                catch (Exception) { }
            }
            return taken == 0 ? "noData" : null;
        }
        catch (InvalidDataException) { return "notAZip"; }
    }

    /// <summary>Windows' own "Compressed folder" writes a name with an accent ("Várzea") in the old code page of its computer and
    /// does not say so: read as UTF-8 it does not read, and is read again as Western Europe's. (macOS writes the letter and
    /// its accent apart: <c>Normalize</c> above.)</summary>
    private static ZipArchive OpenZip(byte[] zip)
    {
        var archive = new ZipArchive(new MemoryStream(zip, writable: false), ZipArchiveMode.Read);
        if (!archive.Entries.Any(e => e.FullName.Contains('\uFFFD'))) return archive;
        archive.Dispose();
        return new ZipArchive(new MemoryStream(zip, writable: false), ZipArchiveMode.Read, leaveOpen: false,
            System.Text.CodePagesEncodingProvider.Instance.GetEncoding(850));
    }

    /// <summary>The folder AgOpenGPS's data folders stand in for a profile or a field's <c>Field.txt</c> of the zip (<c>""</c>, or
    /// with a slash at its end), null for any other file.</summary>
    private static string? RootOf(string[] path)
    {
        int at = Array.FindIndex(path, s => Known.Contains(s, StringComparer.OrdinalIgnoreCase));
        if (at < 0 || Target(path[at..]) is not { } target) return null;
        if (target.StartsWith(FieldsFolder + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            && !string.Equals(path[^1], "Field.txt", StringComparison.OrdinalIgnoreCase)) return null;
        return string.Concat(path.Take(at).Select(p => p + "/"));
    }

    /// <summary>Where a file of the zip goes, or null for one this does not read: <c>VehicleProfiles/x.xml</c> and the
    /// like, and <c>Fields/name/file</c>.</summary>
    private static string? Target(string[] path)
    {
        string? folder = Known.FirstOrDefault(k => string.Equals(k, path[0], StringComparison.OrdinalIgnoreCase));
        bool field = folder == FieldsFolder;
        if (folder is null || path.Length != (field ? 3 : 2)) return null;
        foreach (var part in path.AsSpan(1))
            if (!Models.FieldNames.TryCheck(part, out var ok, out _) || ok != part) return null;
        string name = path[^1];
        if (!field && !name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) return null;
        return field ? Path.Combine(FieldsFolder, path[1], name) : Path.Combine(folder, name);
    }

    /// <summary>The bytes written, or -1 when the file came to more than <paramref name="most"/>, whatever size the zip said.</summary>
    private static long CopyCounted(ZipArchiveEntry entry, string file, long most)
    {
        using var from = entry.Open();
        using var to = File.Create(file);
        var buffer = new byte[81920];
        long size = 0;
        for (int n; (n = from.Read(buffer, 0, buffer.Length)) > 0;)
        {
            if ((size += n) > most) return -1;
            to.Write(buffer, 0, n);
        }
        return size;
    }
}
