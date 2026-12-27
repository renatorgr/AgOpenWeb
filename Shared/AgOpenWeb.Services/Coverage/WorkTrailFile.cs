// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

using AgOpenWeb.Services.Storage;

namespace AgOpenWeb.Services.Coverage;

/// <summary>
/// A job's work trail on the disk (<c>work-trail.bin</c> beside <c>job.json</c>; fork only; <see cref="WorkTrail"/>,
/// Docs/FIELD_FILE_FORMATS.md): little-endian, the magic "AOWT", a version, the number of runs, then each run's left and
/// right (f32, m), its kind (i32) and its points (i32 count; easting, northing, heading, way: f32 each), and the CRC-32 of
/// all of it before. Written aside and put in its place whole. A file that is missing, damaged or of a later version is no
/// trail: the painted area is then drawn as with none.
/// </summary>
internal static class WorkTrailFile
{
    public const string Name = "work-trail.bin";

    private const uint Magic = 0x54574F41; // "AOWT"
    private const int Version = 1;
    private const int HeaderBytes = 12, RunBytes = 16, PointBytes = 16;

    internal sealed record Run(float Left, float Right, WorkTrailKind Kind, IReadOnlyList<WorkTrailPoint> Points);

    /// <summary>Writes the runs, or takes the file away when there are none. A later version's file is left alone.</summary>
    public static void Write(string directory, IReadOnlyList<Run> runs)
    {
        string path = Path.Combine(directory, Name);
        if (IsLaterVersion(path)) return;
        if (runs.Count == 0)
        {
            if (File.Exists(path)) File.Delete(path);
            return;
        }

        int size = HeaderBytes + 4;
        foreach (var run in runs) size += RunBytes + run.Points.Count * PointBytes;
        var bytes = new byte[size];
        int at = 0;
        void I32(int v) { BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(at), v); at += 4; }
        void F32(float v) { BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(at), v); at += 4; }
        I32(unchecked((int)Magic));
        I32(Version);
        I32(runs.Count);
        foreach (var run in runs)
        {
            F32(run.Left);
            F32(run.Right);
            I32((int)run.Kind);
            I32(run.Points.Count);
            foreach (var p in run.Points)
            {
                F32(p.Easting);
                F32(p.Northing);
                F32(p.Heading);
                F32(p.Way);
            }
        }
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(at), CoverageTileStore.Crc32.Compute(bytes.AsSpan(0, at)));

        Directory.CreateDirectory(directory);
        string aside = path + ".tmp";
        using (var stream = new FileStream(aside, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(bytes);
            stream.Flush(flushToDisk: true);
        }
        AtomicJsonFile.MoveIntoPlace(aside, path);
    }

    /// <summary>The runs in the job's file; none when it is missing, damaged or of a later version.</summary>
    public static IReadOnlyList<Run> Read(string directory)
    {
        string path = Path.Combine(directory, Name);
        try
        {
            if (!File.Exists(path)) return Array.Empty<Run>();
            var bytes = File.ReadAllBytes(path);
            return Parse(bytes) ?? (IReadOnlyList<Run>)Array.Empty<Run>();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"[Coverage] {Name} not read: {ex.Message}");
            return Array.Empty<Run>();
        }
    }

    private static List<Run>? Parse(byte[] bytes)
    {
        int end = bytes.Length - 4;
        if (end < HeaderBytes
            || BinaryPrimitives.ReadUInt32LittleEndian(bytes) != Magic
            || BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(4)) != Version
            || BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(end)) != CoverageTileStore.Crc32.Compute(bytes.AsSpan(0, end)))
            return null;
        int at = 8;
        int I32() { int v = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(at)); at += 4; return v; }
        float F32() { float v = BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(at)); at += 4; return v; }
        int count = I32();
        var runs = new List<Run>();
        int points = 0;
        for (int i = 0; i < count; i++)
        {
            if (end - at < RunBytes) return null;
            float left = F32(), right = F32();
            var kind = (WorkTrailKind)(byte)I32();
            int n = I32();
            if (n < 2 || n > (end - at) / PointBytes || !float.IsFinite(left) || !float.IsFinite(right) || right <= left)
                return null;
            points += n;
            if (points > WorkTrail.MostPoints * 2) return null;
            var run = new WorkTrailPoint[n];
            for (int k = 0; k < n; k++)
            {
                run[k] = new WorkTrailPoint(F32(), F32(), F32(), F32());
                if (!float.IsFinite(run[k].Easting) || !float.IsFinite(run[k].Northing)
                    || !float.IsFinite(run[k].Heading) || !float.IsFinite(run[k].Way)) return null;
            }
            runs.Add(new Run(left, right, kind, run));
        }
        return at == end ? runs : null;
    }

    private static bool IsLaterVersion(string path)
    {
        if (!File.Exists(path)) return false;
        Span<byte> head = stackalloc byte[8];
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return stream.ReadAtLeast(head, 8, throwOnEndOfStream: false) == 8
            && BinaryPrimitives.ReadUInt32LittleEndian(head) == Magic
            && BinaryPrimitives.ReadInt32LittleEndian(head[4..]) > Version;
    }
}
