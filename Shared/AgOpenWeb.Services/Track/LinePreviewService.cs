// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.Guidance;
using AgOpenWeb.Models.State;
using Microsoft.Extensions.Logging;

namespace AgOpenWeb.Services.Track;

/// <summary>
/// The passes a line would give, shown on the map before Finish (fork only). An installer asked for it (30 Dec 2026): the
/// only way to know whether the line picked was right was to finish it, then zoom out and look. While the points of a curve
/// or of a straight line, or A and B on the fence, are being placed the page asks at each point (<c>track.preview</c>), and
/// this service makes the line as Finish makes it (<see cref="DrawnLine"/>) and works out every pass it gives in the field (<see cref="LinePasses"/>)
/// with the implement's width less its overlap. Nothing is steered, saved or chosen by it.
///
/// <para><b>Thread.</b> The host loop owns the request (<see cref="Apply"/>, where the web command runs, reads the field and
/// the settings there) and starts one worker for it; a newer request, or none, stops the one before. The worker reads only
/// what it was given and puts the result in place whole (<see cref="Current"/>), only while its request is still the last.
/// The web server's threads read <see cref="Current"/>.</para>
/// </summary>
public sealed class LinePreviewService
{
    /// <summary>The longest a preview is worked on (seconds); what is ready by then is shown, the passes nearest the line.</summary>
    public const double MostSeconds = 4;

    /// <summary>An A and a B nearer than this make no straight line (m), as the host's own command has it.</summary>
    private const double LeastApart = 1;

    /// <summary>The most points one request may hold.</summary>
    private const int MostPoints = 2000;

    /// <summary>What the map shows. <c>Request</c> is the page's number for the points it was made from; <c>Version</c> grows with each.</summary>
    public sealed record Preview(long Version, int Request, double PassWidth, int Every, IReadOnlyList<LinePasses.Piece> Pieces);

    private readonly FieldState _field;
    private readonly ConfigurationStore _store;
    private readonly ILogger<LinePreviewService> _logger;
    private readonly object _gate = new();
    private CancellationTokenSource? _running;
    private long _version;
    private Preview? _current;

    public LinePreviewService(FieldState field, ConfigurationStore store, ILogger<LinePreviewService> logger)
    {
        _field = field;
        _store = store;
        _logger = logger;
    }

    /// <summary>The last preview, none of its pieces when there is nothing to show; null until one is asked for.</summary>
    public Preview? Current => Volatile.Read(ref _current);

    /// <summary>The work under way, for the tests.</summary>
    internal Task Work { get; private set; } = Task.CompletedTask;

    /// <summary>
    /// What a screen asked: <c>off</c>, or <c>request|points|e,n;e,n;...</c> for the points of a curve,
    /// <c>request|straight|e,n;e,n</c> for A and B of a straight line (it never follows the fence, as a curve between two
    /// points on it does), or <c>request|fence|e,n;e,n;e,n</c> for A and B on the fence and a point on the way round chosen.
    /// Anything else, and points that make no line, shows nothing.
    /// </summary>
    public void Apply(string arg)
    {
        var part = arg.Split('|');
        int request = 0;
        var points = part.Length == 3 && int.TryParse(part[0], NumberStyles.None, CultureInfo.InvariantCulture, out request)
            ? Points(part[2]) : null;
        var outer = _field.CurrentBoundary?.OuterBoundary;
        double area = outer is { IsValid: true } ? outer.AreaSquareMeters : 0;
        var fence = DrawnLine.Fence(outer);
        double width = Math.Max(_store.ActualToolWidth - _store.Tool.Overlap, 0.1);
        bool curve = part.Length == 3 && part[1] == "points" && points is { Count: >= 2 };
        bool straight = part.Length == 3 && part[1] == "straight" && points is { Count: 2 }
            && GeometryMath.Distance(points[0], points[1]) >= LeastApart;
        bool onFence = part.Length == 3 && part[1] == "fence" && points is { Count: 3 } && fence != null;

        var run = new CancellationTokenSource();
        lock (_gate)
        {
            _running?.Cancel();
            _running = run;
            if (!curve && !straight && !onFence)
            {
                if (_current is { Pieces.Count: > 0 })
                    Volatile.Write(ref _current, new Preview(++_version, request, width, 1, Array.Empty<LinePasses.Piece>()));
                return;
            }
        }
        run.CancelAfter(TimeSpan.FromSeconds(MostSeconds));
        Work = Task.Run(() => Make(request, part[1], points!, fence, area, width, run));
    }

    private void Make(int request, string kind, List<Vec3> points, List<Vec2>? fence, double area, double width,
        CancellationTokenSource run)
    {
        try
        {
            var began = Stopwatch.GetTimestamp();
            var line = kind switch
            {
                "fence" => DrawnLine.BetweenOnFence(fence!, area, new Vec2(points[0].Easting, points[0].Northing),
                    new Vec2(points[1].Easting, points[1].Northing), new Vec2(points[2].Easting, points[2].Northing))?.Points,
                "straight" => Straight(points[0], points[1], fence),
                _ => DrawnLine.FromTaps(points, fence).Points,
            };
            var result = line is { Count: >= 2 }
                ? LinePasses.Of(line.Count == 2
                    ? Models.Track.Track.FromABLine("", line[0], line[1])
                    : Models.Track.Track.FromCurve("", line, isClosed: false), width, fence, run.Token)
                : new LinePasses.Result(Array.Empty<LinePasses.Piece>(), 1, true);
            lock (_gate)
            {
                if (!ReferenceEquals(_running, run)) return; // another point was placed meanwhile
                Volatile.Write(ref _current, new Preview(++_version, request, width, result.Every, result.Pieces));
            }
            _logger.LogDebug("[Line preview] {Pieces} pieces of passes from {Points} points in {Ms:F0} ms{Cut}", result.Pieces.Count,
                points.Count, Stopwatch.GetElapsedTime(began).TotalMilliseconds, result.Whole ? "" : ", not all of them");
        }
        catch (Exception ex)
        {
            // A preview that cannot be made shows nothing; Finish says why a line cannot be made.
            _logger.LogWarning(ex, "[Line preview] Not made from {Points} points", points.Count);
            lock (_gate)
                if (ReferenceEquals(_running, run))
                    Volatile.Write(ref _current, new Preview(++_version, request, width, 1, Array.Empty<LinePasses.Piece>()));
        }
    }

    private static List<Vec3> Straight(Vec3 a, Vec3 b, List<Vec2>? fence)
    {
        var (from, to) = DrawnLine.ExtendStraight(a, b, fence);
        return new List<Vec3> { from, to };
    }

    private static List<Vec3>? Points(string text)
    {
        var points = new List<Vec3>();
        foreach (var pair in text.Split(';'))
        {
            var en = pair.Split(',');
            if (en.Length != 2 || points.Count == MostPoints
                || !double.TryParse(en[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double e) || !double.IsFinite(e)
                || !double.TryParse(en[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double n) || !double.IsFinite(n))
                return null;
            points.Add(new Vec3(e, n, 0));
        }
        return points;
    }
}
