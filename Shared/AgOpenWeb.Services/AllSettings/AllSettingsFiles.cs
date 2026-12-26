// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using System.Text;

namespace AgOpenWeb.Services.AllSettings;

/// <summary>
/// View All Settings saved as a picture or as text (fork only; AgOpenGPS saves its AllSet.PNG in its own folder): the
/// page makes the file, and the host writes it in the data folder's <c>AllSettings</c> folder and serves it back by
/// name, so the screen in the hand can download it. Only a PNG or a text file, by a name of one folder's part with no
/// path in it, and never over a file already there (<c>_2</c>, <c>_3</c> … before the extension).
/// No state of its own: called on the web server's threads, each call on its own file (a new file is created, never
/// opened again for writing), so no thread owns anything here.
/// </summary>
public static class AllSettingsFiles
{
    /// <summary>The folder in the data folder.</summary>
    public const string Folder = "AllSettings";

    /// <summary>A picture of the whole list at 1.5 times is some hundreds of KB; this is far more than any.</summary>
    public const int MaxBytes = 16 * 1024 * 1024;

    /// <summary>The longest name kept, without its extension.</summary>
    public const int MaxNameChars = 120;

    /// <summary>Why a file was not saved.</summary>
    public enum Refusal { None, Name, Empty, TooLarge, NotPng, Failed }

    private static readonly byte[] PngSignature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

    /// <summary>The name a file is kept by, or null when it can't be one: a <c>.png</c> or <c>.txt</c> name, every
    /// character that is not a letter, a digit, a space or one of <c>-_.()</c> made <c>_</c>, no dot first, at most
    /// <see cref="MaxNameChars"/> before the extension.</summary>
    public static string? SafeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        string ext = Path.GetExtension(name).ToLowerInvariant();
        if (ext != ".png" && ext != ".txt") return null;
        var stem = new StringBuilder();
        foreach (char c in name[..^ext.Length])
            stem.Append(char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '.' or '(' or ')' ? c : '_');
        string s = stem.ToString().Trim().TrimStart('.').TrimEnd('.', ' ');
        if (s.Length > MaxNameChars) s = s[..MaxNameChars].TrimEnd('.', ' ');
        if (s.Length == 0 || s.All(c => c == '_')) return null;
        // A name Windows keeps for a device (CON, NUL, COM1 …) is no file there.
        string device = s.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
        if (device is "CON" or "PRN" or "AUX" or "NUL"
            || (device.Length == 4 && (device.StartsWith("COM") || device.StartsWith("LPT")) && char.IsDigit(device[3])))
            s = "_" + s;
        return s + ext;
    }

    /// <summary>Write one file in <c>&lt;root&gt;/AllSettings</c>. Returns the name it was saved by.</summary>
    public static (Refusal Refusal, string? File) Save(string root, string? name, byte[] body)
    {
        string? safe = SafeName(name);
        if (safe is null) return (Refusal.Name, null);
        if (body.Length == 0) return (Refusal.Empty, null);
        if (body.Length > MaxBytes) return (Refusal.TooLarge, null);
        bool png = safe.EndsWith(".png", StringComparison.OrdinalIgnoreCase);
        if (png && !body.AsSpan().StartsWith(PngSignature)) return (Refusal.NotPng, null);

        string dir = Path.Combine(root, Folder);
        Directory.CreateDirectory(dir);
        string stem = safe[..^4], ext = safe[^4..];
        for (int n = 1; n <= 1000; n++)
        {
            string file = n == 1 ? safe : $"{stem}_{n}{ext}";
            try
            {
                using var fs = new FileStream(Path.Combine(dir, file), FileMode.CreateNew, FileAccess.Write, FileShare.None);
                fs.Write(body, 0, body.Length);
                return (Refusal.None, file);
            }
            catch (IOException) when (File.Exists(Path.Combine(dir, file)))
            {
                // Taken: the next number.
            }
        }
        return (Refusal.Failed, null);
    }

    /// <summary>The path of a file saved here, or null: a name <see cref="SafeName"/> keeps as it is (no path, no
    /// other kind of file), that is in the folder.</summary>
    public static string? PathOf(string root, string? file)
    {
        if (file is null || SafeName(file) != file) return null;
        string path = Path.Combine(root, Folder, file);
        return File.Exists(path) ? path : null;
    }
}
