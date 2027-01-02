// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;

namespace AgOpenWeb.Services;

/// <summary>
/// Whether a stream nobody forwards (the fallback tried before a switch, the main service watched for coming back) carries
/// corrections, by the rule of the one in use: a whole RTCM 3 message, or <see cref="UnframedAfterBytes"/> of something
/// else (RTCM 2, CMR). Any byte counted before: the end mark of an empty chunked answer, or a line of text after the 200
/// ("mount point offline"), switched to a service with no corrections. One session's, fed on its task.
/// </summary>
internal sealed class CorrectionsSeen
{
    /// <summary>A stream with no RTCM 3 message in this many bytes is another format, forwarded byte for byte.</summary>
    public const int UnframedAfterBytes = 4096;

    private readonly RtcmFramer _framer = new();
    private ChunkedDecoder? _chunked;

    public bool Seen => _framer.Messages > 0 || _framer.BytesSkipped >= UnframedAfterBytes;

    public void Started(bool chunked)
    {
        _framer.Reset();
        _chunked = chunked ? new ChunkedDecoder() : null;
    }

    public void Feed(ReadOnlySpan<byte> data)
    {
        if (Seen) return;
        if (_chunked != null) _chunked.Feed(data, bytes => _framer.Feed(bytes));
        else _framer.Feed(data);
    }
}
