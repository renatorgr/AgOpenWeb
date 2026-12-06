// AgOpenWeb
// Copyright (C) 2024-2025 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.Tool;

namespace AgOpenWeb.Services.Section;

/// <summary>
/// Where an implement that changes side every pass really works (fork only): the reversible ploughs turn over at
/// each headland and plough beside the furrow left by the pass before, the centre-pivot mower conditioner swings
/// across to the grass still standing. Their sections, so the painted area, move that way from where the tool settings
/// put them (a tester, 6 Dec 2026: "the ploughs do not paint the area really worked"). The line, the steering, the
/// U-turns and every check made from the passes are as they were: only the sections move
/// (<see cref="Interfaces.ISectionControlService.WorkSideShift"/>).
///
/// <para>The side is that of the ground still to work, followed as the map's implement picture follows it
/// (map-draw.js implWorkLeft): the pass label says which way the tractor drives on the line and, as the passes
/// change, which way the work goes across the field. Until the pass has changed on this track, the side of the
/// next U-turn (it goes towards the ground still to work). During a U-turn the pass shown is the one it lands on,
/// driven the other way, so the implement changes side as the turn starts. A pass counts once the tractor has gone
/// 10 m on it without leaving its line (or a U-turn lands on it): crossing passes in a turn by hand does not.
/// Started again on another track.</para>
///
/// <para>Thread: the GPS pipeline's worker, once a cycle (<c>GpsPipelineService.RunCycle</c>, after the guidance);
/// the shift crosses to the control loop through <see cref="Interfaces.ISectionControlService.WorkSideShift"/>.
/// No allocation per fix.</para>
/// </summary>
public sealed class ImplementWorkSide
{
    /// <summary>How far the tractor goes on a pass, without leaving its line, before the pass counts (m).</summary>
    public const double PassCountsAfterM = 10.0;

    /// <summary>The swing of a centre-pivot mower conditioner to the side, as the picture draws it (degrees).</summary>
    public const double MowerSwingDegrees = 25.0;

    /// <summary>
    /// The least a mower conditioner's strip keeps over its own pass line, each side (m). The real machine swings
    /// further (its strip clear of the tractor's wheels), but the U-turns and the worked-pass checks read a pass as
    /// worked from the coverage on its line: a strip over the next pass's line would make it look worked.
    /// </summary>
    public const double MowerStripOverLineM = 0.3;

    private (string? Name, double E, double N) _track;
    private int? _pass;
    private int? _candidate;
    private double _candidateM;
    private int _step;
    private bool _sameWay = true;
    private double _lastE, _lastN;
    private bool _hasLast;

    /// <summary>True when the ground still to work is on the tractor's left (as it drives now).</summary>
    public bool WorkLeft { get; private set; }

    /// <summary>
    /// Follows the work for this cycle. <paramref name="shownPass"/> and <paramref name="shownSameWay"/>: the pass
    /// the label names (the U-turn's landing pass while it is driven) and the way it is driven on it;
    /// <paramref name="turnLeft"/> the next U-turn's side (the arrow's); <paramref name="toolWidth"/> the tool's
    /// width (m), for how near the line a pass counts.
    /// </summary>
    public bool Update(string? trackName, double trackE, double trackN, bool hasGuidance, int shownPass,
        bool shownSameWay, double crossTrackError, double easting, double northing, bool inUTurn, bool turnLeft,
        double toolWidth)
    {
        var track = (trackName, trackE, trackN);
        if (track != _track)
        {
            _track = track;
            _pass = _candidate = null;
            _step = 0;
        }
        double moved = _hasLast ? Math.Min(5.0, Math.Sqrt(Sq(easting - _lastE) + Sq(northing - _lastN))) : 0;
        _lastE = easting; _lastN = northing; _hasLast = true;
        if (hasGuidance)
        {
            _sameWay = shownSameWay;
            double near = Math.Max(0.5, toolWidth / 4);
            if (shownPass != _candidate || Math.Abs(crossTrackError) > near) { _candidate = shownPass; _candidateM = 0; }
            else _candidateM += moved;
            if ((inUTurn || _candidateM >= PassCountsAfterM) && shownPass != _pass)
            {
                if (_pass is int before) _step = Math.Sign(shownPass - before);
                _pass = shownPass;
            }
        }
        // positive: the work goes towards the passes right of A to B. Before a pass change, from the U-turn's side
        // (seen from the tractor: turnLeft = positive XOR same way).
        bool positive = _step != 0 ? _step > 0 : turnLeft != _sameWay;
        WorkLeft = positive != _sameWay;
        return WorkLeft;
    }

    /// <summary>Forgets the passes followed (another field, or no field).</summary>
    public void Reset()
    {
        _track = default;
        _pass = _candidate = null;
        _candidateM = 0;
        _step = 0;
        _sameWay = true;
        _hasLast = false;
        WorkLeft = false;
    }

    /// <summary>
    /// How far the sections move across (m, + right of the tool) for the implement in use, working on its left
    /// (<paramref name="workLeft"/>) or right: 0 for any other implement, with the map's drawings off (as official
    /// draws and paints) or when the picture is not drawn (another tool type or vehicle, as the map's
    /// IMPLEMENT_PICTURES list says, or a tool wider than any drawn). A reversible plough's front body runs behind
    /// the rear tyre in the open furrow, its land side 30 cm inside that tyre (map-draw.js iPloughBodyPlaces), the
    /// others step towards the ground still to plough: its middle is half its width less that from the tractor's.
    /// A mower conditioner swung <see cref="MowerSwingDegrees"/> on its drawbar, as far as its strip still covers
    /// its pass line by <see cref="MowerStripOverLineM"/>.
    /// </summary>
    public static double Shift(ConfigurationStore config, bool workLeft)
    {
        var tool = config.Tool;
        if (!config.ForkExtras.IsOn(ForkExtra.MapDrawings)) return 0;
        double width = config.ActualToolWidth;
        if (!(width > 0) || width > PictureMaxWidthM) return 0;
        var mount = RigGeometry.Mount(tool);
        bool tractor = config.Vehicle.Type == VehicleType.Tractor, articulated = config.Vehicle.Type == VehicleType.FourWD;
        double towardsWork = tool.Picture switch
        {
            ToolPicture.ReversiblePlough or ToolPicture.DiscPlough when mount == ToolMount.RearFixed && (tractor || articulated)
                => PloughMiddle(width, config.Vehicle.TrackWidth),
            ToolPicture.SemiMountedPlough when mount == ToolMount.Trailing && (tractor || articulated)
                => PloughMiddle(width, config.Vehicle.TrackWidth),
            ToolPicture.MowerConditioner when mount == ToolMount.Trailing && tractor
                => Math.Min(Math.Tan(MowerSwingDegrees * Math.PI / 180) * Math.Abs(tool.TrailingHitchLength),
                    Math.Max(0, width / 2 - MowerStripOverLineM)),
            _ => 0,
        };
        return workLeft ? -towardsWork : towardsWork;
    }

    /// <summary>The widest tool drawn from shapes (map-draw.js IMPL_SHAPES_MAX_W): wider, the section bars.</summary>
    public const double PictureMaxWidthM = 60;

    // A reversible plough's middle from the tractor's, towards the ground still to plough (m).
    private static double PloughMiddle(double width, double trackWidth) =>
        width / 2 - ((trackWidth > 0 ? trackWidth : 1.8) / 2 - 0.3);

    private static double Sq(double x) => x * x;
}
