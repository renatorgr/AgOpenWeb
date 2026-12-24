// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace AgOpenWeb.Services.Isobus;

/// <summary>
/// The conversation between the ISOBUS implements and the terminals of the VT cards, kept in memory for the bug report
/// (fork only). An implement that sends its whole screen set and is then refused left one line in the log and nothing
/// of what it had sent (an installer's implement on a Deutz, 24 Dec 2026: 99 % every time), and no one but its owner can
/// try it again. The report's <see cref="LogEntry"/> has every frame of it, both ways, as can-utils' <c>candump -L</c>
/// writes them, so the upload can be put together again and played to the terminal on a desk.
///
/// <para>Only that conversation is kept (<see cref="IsTerminalTraffic"/>): the terminal's messages, the transport
/// protocols the screens are sent with, address claims, requests and their answers, the working set and the language.
/// The tractor's own traffic (engine, speed, position) is not, so an upload stays in for as long as the app runs unless
/// more than <see cref="MaxFrames"/> frames come after it: the oldest go first.</para>
///
/// <para><b>Thread.</b> <see cref="Received"/> is called on the link's thread and <see cref="Sent"/> on the terminal
/// stack's, <see cref="AddToReport"/> on the bug report's: everything is under one lock, held for one frame at a time
/// (the report takes the list of blocks under it and writes them out of it). Nothing is allocated for a frame but a new
/// block every <see cref="BlockFrames"/>.</para>
/// </summary>
public sealed class IsobusTerminalRecorder
{
    /// <summary>Where a report holds it.</summary>
    public const string ReportFolder = "isobus/";
    public const string LogEntry = ReportFolder + "terminal.log";
    public const string ReadmeEntry = ReportFolder + "README.txt";

    /// <summary>Frames in one block: what is allocated, and let go, at once.</summary>
    public const int BlockFrames = 8192;

    /// <summary>The most kept, about 10 MB of memory: an upload of half a megabyte is some 85 000 frames, so an implement
    /// that was tried four times over is all there.</summary>
    public const int MaxFrames = 48 * BlockFrames;

    private const uint Extended = 0x80000000, FromUs = 0x40000000, IdBits = 0x1FFFFFFF;

    private readonly record struct Frame(long UtcTicks, ulong Data, uint IdAndFlags, byte Channel, byte Length);

    private readonly object _gate = new();
    private readonly TimeProvider _time;
    private readonly int _maxBlocks;
    private readonly Queue<Frame[]> _blocks = new();
    private Frame[]? _last;     // the block being filled, the queue's newest
    private int _inLast;
    private long _droppedFrames;

    public IsobusTerminalRecorder() : this(null) { }

    /// <param name="time">The clock the frames are stamped with (the computer's).</param>
    /// <param name="maxFrames">The most kept, in whole blocks (a test's).</param>
    public IsobusTerminalRecorder(TimeProvider? time, int maxFrames = MaxFrames)
    {
        _time = time ?? TimeProvider.System;
        _maxBlocks = Math.Max(1, maxFrames / BlockFrames);
    }

    /// <summary>A frame heard on the bus.</summary>
    public void Received(int channel, uint id, ReadOnlySpan<byte> data, bool extended) => Keep(channel, id, data, extended, 0);

    /// <summary>A frame the terminals sent.</summary>
    public void Sent(int channel, uint id, ReadOnlySpan<byte> data, bool extended) => Keep(channel, id, data, extended, FromUs);

    /// <summary>Whether a frame belongs to an implement's conversation with a terminal, by its parameter group (ISO
    /// 11783-3, -5, -6, -7). A transfer to every address at once is not one: the tractor's faults and names go that way.
    /// </summary>
    public static bool IsTerminalTraffic(uint id, bool extended)
    {
        if (!extended) return false;
        uint format = (id >> 16) & 0xFF, specific = (id >> 8) & 0xFF;
        return format switch
        {
            0xE6 or 0xE7 => true,                       // the terminal to the implement, the implement to the terminal
            0xEB or 0xEC => specific != 0xFF,           // transport protocol: its frames, its handshake
            0xC7 or 0xC8 => true,                       // extended transport protocol (over 1785 bytes): the same
            0xE8 or 0xEA or 0xEE => true,               // acknowledge, request, address claim
            0xFE => specific is 0x0C or 0x0D or 0x0F,   // working set member, working set master, language
            _ => false,
        };
    }

    private void Keep(int channel, uint id, ReadOnlySpan<byte> data, bool extended, uint from)
    {
        if (!IsTerminalTraffic(id, extended)) return;
        int length = Math.Min(data.Length, 8);
        ulong bytes = 0;
        for (int i = 0; i < length; i++) bytes |= (ulong)data[i] << (8 * i);
        lock (_gate)
        {
            if (_last == null || _inLast == BlockFrames)
            {
                if (_blocks.Count >= _maxBlocks)
                {
                    _blocks.Dequeue();
                    _droppedFrames += BlockFrames;
                }
                _blocks.Enqueue(_last = new Frame[BlockFrames]);
                _inLast = 0;
            }
            _last[_inLast++] = new Frame(_time.GetUtcNow().UtcTicks, bytes,
                (id & IdBits) | (extended ? Extended : 0) | from, (byte)channel, (byte)length);
        }
    }

    /// <summary>Adds the record to a bug report's zip: nothing when no implement or terminal was heard.</summary>
    public void AddToReport(ZipArchive archive)
    {
        Frame[][] blocks;
        int inLast;
        long dropped;
        lock (_gate)
        {
            // A block is only ever added to, after the frames counted here, and never used again once let go.
            blocks = _blocks.ToArray();
            inLast = _inLast;
            dropped = _droppedFrames;
        }
        if (blocks.Length == 0) return;

        long count = (blocks.Length - 1L) * BlockFrames + inLast;
        long received = 0;
        using (var file = new StreamWriter(archive.CreateEntry(LogEntry, CompressionLevel.Optimal).Open(), new UTF8Encoding(false)))
        {
            Span<char> line = stackalloc char[80];
            for (int b = 0; b < blocks.Length; b++)
            {
                int frames = b == blocks.Length - 1 ? inLast : BlockFrames;
                for (int i = 0; i < frames; i++)
                {
                    ref readonly var frame = ref blocks[b][i];
                    if ((frame.IdAndFlags & FromUs) == 0) received++;
                    file.Write(line[..Write(frame, line)]);
                }
            }
        }

        var readme = new StringBuilder();
        readme.Append("What the ISOBUS implements and the terminals of the VT cards said to each other, as can-utils' candump -L\n")
            .Append("writes it: (seconds since 1970, UTC) bus id#data, then R for a frame heard on the bus and T for one the\n")
            .Append("terminals sent. Only that conversation: the terminal's messages, the transport protocols, address claims,\n")
            .Append("requests and answers, the working set and the language. The tractor's own traffic is not in it.\n")
            .Append(CultureInfo.InvariantCulture, $"{count} frames ({received} R, {count - received} T), ")
            .Append(CultureInfo.InvariantCulture, $"{Utc(blocks[0][0]):yyyy-MM-dd HH:mm:ss} to {Utc(blocks[^1][inLast - 1]):yyyy-MM-dd HH:mm:ss} UTC.\n");
        if (dropped > 0)
            readme.Append(CultureInfo.InvariantCulture, $"{dropped} older frames were let go (the newest {_maxBlocks * BlockFrames} are kept).\n");
        using var note = new StreamWriter(archive.CreateEntry(ReadmeEntry, CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
        note.Write(readme);
    }

    private static DateTime Utc(in Frame frame) => new(frame.UtcTicks, DateTimeKind.Utc);

    /// <summary><c>(1766600000.123456) can0 18E726F7#FF00000000000000 R</c> and a line feed.</summary>
    private static int Write(in Frame frame, Span<char> line)
    {
        long micros = (frame.UtcTicks - DateTime.UnixEpoch.Ticks) / TimeSpan.TicksPerMicrosecond;
        line.TryWrite(CultureInfo.InvariantCulture,
            $"({micros / 1_000_000}.{micros % 1_000_000:D6}) can{frame.Channel} {frame.IdAndFlags & IdBits:X8}#", out int at);
        for (int i = 0; i < frame.Length; i++)
        {
            ((byte)(frame.Data >> (8 * i))).TryFormat(line[at..], out int written, "X2", CultureInfo.InvariantCulture);
            at += written;
        }
        line[at++] = ' ';
        line[at++] = (frame.IdAndFlags & FromUs) != 0 ? 'T' : 'R';
        line[at++] = '\n';
        return at;
    }
}
