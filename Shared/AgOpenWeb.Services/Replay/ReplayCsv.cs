// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Buffers.Text;
using System.IO;

namespace AgOpenWeb.Services.Replay;

/// <summary>
/// Reads one of the day's CSV files line by line without making a string of each: a day at 10 Hz is some 100 MB. The
/// columns are found by their names, so a file written by an older or a newer build is read as far as its columns go.
/// The file is opened to be shared: today's is still being written.
/// </summary>
internal sealed class ReplayCsv : IDisposable
{
    private const int MaxLine = 64 * 1024;
    private readonly FileStream _file;
    private readonly long _end;
    private byte[] _buffer = new byte[256 * 1024];
    private int _from, _to;
    private long _bufferAt;
    private int _lineFrom, _lineLength;
    private int[] _cuts = new int[64];
    private int _fields;
    private readonly Dictionary<string, int> _columns = new(StringComparer.Ordinal);

    /// <param name="from">Where to start (the start of a row), or 0 for the first row after the header.</param>
    /// <param name="to">Where to stop, or a negative number for the end of the file as it is now.</param>
    public ReplayCsv(string path, long from = 0, long to = -1)
    {
        _file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
        _end = to < 0 ? _file.Length : Math.Min(to, _file.Length);
        if (!Next()) return;
        for (int i = 0; i < _fields; i++)
            _columns.TryAdd(System.Text.Encoding.UTF8.GetString(Field(i)).Trim('\uFEFF', ' '), i);
        if (from <= 0) return;
        _file.Position = from;
        _bufferAt = from;
        _from = _to = 0;
    }

    /// <summary>The byte offset of the line read last, and of the one after it.</summary>
    public long LineAt { get; private set; }
    public long NextAt { get; private set; }

    /// <summary>The place of a column, or -1.</summary>
    public int Column(string name) => _columns.GetValueOrDefault(name, -1);

    /// <summary>Goes to the next whole line; false at the end (a last line still being written is not whole).</summary>
    public bool Next()
    {
        while (true)
        {
            int cut = _to > _from ? Array.IndexOf(_buffer, (byte)'\n', _from, _to - _from) : -1;
            if (cut >= 0)
            {
                LineAt = _bufferAt + _from;
                NextAt = _bufferAt + cut + 1;
                if (LineAt >= _end) return false;
                _lineFrom = _from;
                _lineLength = cut - _from;
                if (_lineLength > 0 && _buffer[cut - 1] == '\r') _lineLength--;
                _from = cut + 1;
                Split();
                return true;
            }
            if (_from > 0)
            {
                Buffer.BlockCopy(_buffer, _from, _buffer, 0, _to - _from);
                _bufferAt += _from;
                _to -= _from;
                _from = 0;
            }
            // No line of these files is this long: zeros left by a power cut, or not one of ours.
            if (_to > MaxLine) return false;
            int read = _file.Read(_buffer, _to, _buffer.Length - _to);
            if (read <= 0) return false;
            _to += read;
        }
    }

    private void Split()
    {
        _fields = 0;
        int start = _lineFrom, end = _lineFrom + _lineLength;
        for (int i = start; i <= end; i++)
        {
            if (i < end && _buffer[i] != ',') continue;
            if (2 * _fields + 2 > _cuts.Length) Array.Resize(ref _cuts, _cuts.Length * 2);
            _cuts[2 * _fields] = start;
            _cuts[2 * _fields + 1] = i - start;
            _fields++;
            start = i + 1;
        }
    }

    /// <summary>A field as written; empty for a column the file does not have or a line cut short.</summary>
    public ReadOnlySpan<byte> Field(int column) => column >= 0 && column < _fields
        ? _buffer.AsSpan(_cuts[2 * column], _cuts[2 * column + 1])
        : default;

    /// <summary>A field as a number, NaN when it is empty or does not read.</summary>
    public double Number(int column)
    {
        var f = Field(column);
        return f.Length > 0 && Utf8Parser.TryParse(f, out double v, out int used) && used == f.Length && double.IsFinite(v)
            ? v : double.NaN;
    }

    /// <summary>A field that is 1.</summary>
    public bool IsOne(int column) => Field(column) is { Length: 1 } f && f[0] == '1';

    public void Dispose() => _file.Dispose();
}
