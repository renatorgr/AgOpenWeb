// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Concurrent;
using System.IO;

namespace AgOpenWeb.Services.Storage;

/// <summary>
/// A field's own small files (tram settings and systems, the U-turn skip, the headland's segments). Each is read as
/// the field opens and written as it closes, and one that could not be read was taken for none: the close then wrote
/// that over what was in it. One that another program holds is remembered here and nothing is written over it until it
/// has been read (the field opened again); one that is damaged is kept beside (<c>.corrupt.</c>) before a new one takes
/// its place.
/// <para><b>Thread.</b> Any: the list of files not read is a concurrent one, and each file has one writer at a time
/// (the host loop).</para>
/// </summary>
public static class SmallFieldFile
{
    // The files there but not read, by their whole path.
    private static readonly ConcurrentDictionary<string, bool> NotRead = new();

    /// <summary>For who uses what the file holds and writes it back: what <paramref name="parse"/> makes of it, or
    /// <paramref name="none"/> with no file, one that can't be opened (then not written over, <see cref="Write"/>) or one
    /// that does not read.</summary>
    public static T Read<T>(string path, T none, Func<string, T?> parse) where T : class
    {
        path = Path.GetFullPath(path);
        try
        {
            var read = Look(path, none, parse, keepDamaged: true);
            NotRead.TryRemove(path, out _);
            return read;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            NotRead[path] = true;
            return none;
        }
    }

    /// <summary>As <see cref="Read"/>, for who only looks (a copy kept elsewhere, the field's move): an
    /// <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/> when the file is there and can't be opened,
    /// so none is not taken for what it holds.</summary>
    public static T Look<T>(string path, T none, Func<string, T?> parse) where T : class => Look(path, none, parse, keepDamaged: false);

    private static T Look<T>(string path, T none, Func<string, T?> parse, bool keepDamaged) where T : class
    {
        if (!File.Exists(path)) return none;
        var text = AtomicJsonFile.ReadAllText(path);
        try
        {
            if (parse(text) is { } read) return read;
        }
        catch (Exception) { /* whatever is wrong with it: it is damaged */ }
        if (keepDamaged) File.Copy(path, AtomicJsonFile.DamagedName(path), overwrite: true);
        return none;
    }

    /// <summary>Written whole (<see cref="AtomicJsonFile.WriteWhole"/>); an <see cref="IOException"/> over one that could
    /// not be read: what is in use is not what it holds.</summary>
    public static void Write(string path, string contents)
    {
        if (NotRead.ContainsKey(Path.GetFullPath(path)) && File.Exists(path))
            throw new IOException($"{Path.GetFileName(path)} could not be read when the field opened: it is left as it was. Close the field and open it again.");
        AtomicJsonFile.WriteWhole(path, contents);
        NotRead.TryRemove(Path.GetFullPath(path), out _);
    }
}
