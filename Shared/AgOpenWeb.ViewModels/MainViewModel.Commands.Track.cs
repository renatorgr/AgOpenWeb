// AgOpenWeb
// Copyright (C) 2024-2025 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Globalization;
using System.Linq;

using AgOpenWeb.Models;
using AgOpenWeb.Models.State;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Track;
using AgOpenWeb.Services.Interfaces;
using Microsoft.Extensions.Logging;
using CommunityToolkit.Mvvm.Input;

using CommunityToolkit.Mvvm.ComponentModel;

namespace AgOpenWeb.ViewModels;

/// <summary>
/// Track management commands - AB lines, curves, guidance control, flags.
/// </summary>
public partial class MainViewModel
{
    /// <summary>
    /// Clear all applied-area coverage. Deletes the painted coverage (its tiles go on the
    /// next save) and refreshes the worked-area stats — and ONLY that. Guidance,
    /// nudge/pathsAway and any active U-turn are deliberately left untouched: coverage
    /// is just painted area and is independent of the guidance line, so clearing it must
    /// not snap the magenta line back to the reference pass or orphan an in-progress turn.
    /// (The earlier version reset _trackGuidanceState + zeroed pathsAway/NudgeDistance,
    /// which forced exactly that — disable/re-enable-autosteer recovery dance.)
    /// </summary>
    private void DeleteContourFile()
    {
        if (State.Field.ActiveField == null) return;
        try { _fieldService.WriteInBackground(Services.GeoJson.GeoJsonFieldService.PrepareDeleteContours(State.Field.ActiveField.DirectoryPath), ex => _logger.LogDebug($"[Contour] Error deleting contours: {ex.Message}")); }
        catch (Exception ex) { _logger.LogDebug($"[Contour] Error deleting contours: {ex.Message}"); }
    }

    public void DeleteAppliedAreaConfirmed()
    {
        if (!IsFieldOpen)
        {
            ReportFailure("Open a field first");
            return;
        }

        _coverageMapService.ClearAll();
        RestartTripDistance(); // AgOpenGPS zeroes distanceUser with the applied area (#321)

        // AgOpenGPS "delete all contours and sections": the contour strips go too, and the
        // field's saved contours are deleted (AgOpenGPS FileCreateContour) (#110).
        _gpsPipelineService.ResetContours();
        DeleteContourFile();

        RefreshCoverageStatistics();
        StatusMessage = "Applied area deleted";
    }

    /// <summary>
    /// Boundary curve from two tapped points (remote/web "Bnd. Curve"): snap A and B to the
    /// nearest outer-boundary vertices, walk the boundary between them, and create an OPEN
    /// curve following it. Without <paramref name="via"/> it takes the shorter way round, as
    /// AgOpenGPS's FormABDraw BtnMakeCurve does; with it, the way round that passes nearer
    /// that point (the operator's A → B / B → A pick, #450).
    /// </summary>
    public void RemoteCreateBoundaryCurveSegment(double aE, double aN, double bE, double bN,
        Models.Base.Vec2? via = null)
    {
        var boundary = State.Field.CurrentBoundary?.OuterBoundary;
        if (boundary?.Points == null || boundary.Points.Count < 3)
        {
            ReportFailure("Load a field with a boundary first");
            return;
        }
        var made = Models.Guidance.DrawnLine.BetweenOnFence(Models.Guidance.DrawnLine.Fence(boundary)!, boundary.AreaSquareMeters,
            new Models.Base.Vec2(aE, aN), new Models.Base.Vec2(bE, bN), via);
        if (made is not { } line) { ReportFailure("Pick two different points on the boundary"); return; }
        var track = new Models.Track.Track
        {
            Name = "Boundary Curve",
            Points = line.Points,
            Type = Models.Track.TrackType.Curve,
            IsVisible = true,
            IsClosed = false,
        };
        AddSavedTrack(track.PlacedAt(line.Fence[0], line.Fence[^1]));
        SelectedTrack = track;
        SaveTracksToFile();
        StatusMessage = $"Created boundary curve ({line.Points.Count} points)";
    }

    private void InitializeTrackCommands()
    {
        InitializeRefNudgeCommands();
        InitializeSmoothCommands();

        // AB Line Guidance Commands - Bottom Bar
        SnapLeftCommand = new RelayCommand(() =>
        {
            if (ManualTurnTooFast()) return; // lateral move, AgOpenGPS functionSpeedLimit (#110)
            if (SelectedTrack == null)
            {
                ReportFailure("No track selected");
                return;
            }
            _intents.RequestGuidanceSnap(left: true);
            StatusMessage = "Moved one pass left";
        });

        SnapRightCommand = new RelayCommand(() =>
        {
            if (ManualTurnTooFast()) return; // lateral move, AgOpenGPS functionSpeedLimit (#110)
            if (SelectedTrack == null)
            {
                ReportFailure("No track selected");
                return;
            }
            _intents.RequestGuidanceSnap(left: false);
            StatusMessage = "Moved one pass right";
        });

        UTurnCommand = new RelayCommand(() =>
        {
            if (SelectedTrack == null)
            {
                ReportFailure("No track selected for U-turn");
                return;
            }

            if (!IsAutoSteerEngaged)
            {
                StatusMessage = "Enable autosteer before triggering U-turn";
                return;
            }

            if (!HasBoundary && !HasHeadland)
            {
                _logger.LogDebug("[UTurn] No boundary/headland, triggering manual U-turn left");
            }

            TriggerManualYouTurnLeft();
        });

        SwapABPointsCommand = new RelayCommand(() =>
        {
            if (SelectedTrack != null) SwapTrackAB(SelectedTrack);
        });

        StartAPlusLineCommand = new RelayCommand(() => CreateAPlusLine(null));

        StartDriveABCommand = new RelayCommand(() =>
        {
            State.UI.CloseDialog();
            CurrentABCreationMode = ABCreationMode.DriveAB;
            CurrentABPointStep = ABPointStep.SettingPointA;
            PendingPointA = null;
            StatusMessage = ABCreationInstructions;
        });

        // A water pivot: drive part of the way round it, recording like a curve; Finish fits the
        // circle (AgOpenGPS adds three points by hand and fits a circle through them).
        StartPivotRecordingCommand = new RelayCommand(() =>
        {
            StartCurveRecordingCommand!.Execute(null);
            _recordingPivot = true;
            StatusMessage = "Pivot: drive part of the way round it, then Finish";
        });

        StartCurveRecordingCommand = new RelayCommand(() =>
        {
            State.UI.CloseDialog();
            _recordingPivot = false;
            CurrentABCreationMode = ABCreationMode.Curve;
            _recordedCurvePoints.Clear();
            _lastCurvePoint = null;

            // Capture first point immediately at current position
            var v0 = State.Vehicle; // the cycle's pivot, as the points that follow (AgOpenGPS ptAa = pivotAxlePos)
            if (v0.Easting != 0 || v0.Northing != 0)
            {
                var headingRadians = v0.Heading * Math.PI / 180.0;
                var firstPoint = new Vec3(v0.Easting, v0.Northing, headingRadians);
                _recordedCurvePoints.Add(firstPoint);
                _lastCurvePoint = firstPoint;

                // Show first point on map
                var displayPoints = _recordedCurvePoints.Select(p => (p.Easting, p.Northing)).ToList();
                _mapService.SetRecordingPoints(displayPoints);
            }

            StatusMessage = $"Curve recording started ({_recordedCurvePoints.Count} pts) - drive along path, tap when done";
            OnPropertyChanged(nameof(IsRecordingCurve));
            OnPropertyChanged(nameof(RecordedCurvePointCount));
            OnPropertyChanged(nameof(ABCreationInstructions));
        });

        FinishCurveRecordingCommand = new RelayCommand(() =>
        {
            if (CurrentABCreationMode != ABCreationMode.Curve)
            {
                return;
            }

            // The curve runs to where B was pressed, not to the last point recorded up to a metre
            // before it (AgOpenGPS records every fix, so its last point is the B press).
            var v = State.Vehicle;
            if ((v.Easting != 0 || v.Northing != 0) && _recordedCurvePoints.Count > 0)
            {
                var lastRec = _recordedCurvePoints[^1];
                if (Math.Sqrt(Math.Pow(v.Easting - lastRec.Easting, 2) + Math.Pow(v.Northing - lastRec.Northing, 2)) >= 0.3)
                    _recordedCurvePoints.Add(new Vec3(v.Easting, v.Northing, v.Heading * Math.PI / 180.0));
            }

            // Need at least 3 points for a valid curve
            if (_recordedCurvePoints.Count < 3)
            {
                ReportFailure($"Need at least 3 points for a curve (have {_recordedCurvePoints.Count})");
                return;
            }

            if (_recordingPivot)
            {
                AddPivotFromRecording(); // reports a failure; the recording ends either way, as the map's does
                _mapService.ClearRecordingPoints();
                _recordingPivot = false;
                CurrentABCreationMode = ABCreationMode.None;
                _recordedCurvePoints.Clear();
                _lastCurvePoint = null;
                OnPropertyChanged(nameof(IsRecordingCurve));
                OnPropertyChanged(nameof(RecordedCurvePointCount));
                return;
            }

            // Deactivate all existing tracks before adding the new one
            foreach (var existingTrack in SavedTracks)
            {
                existingTrack.IsActive = false;
            }

            // As AgOpenGPS finishes a driven curve: gaps over 1.6 m filled (a GPS dropout), then a
            // moving average over a few points takes the steering wobble out (SmoothAB(4); centred
            // here, where AgOpenGPS's window sits a point behind and shifts the curve back).
            var driven = Models.Guidance.CurveProcessing.SmoothMovingAverage(
                Models.Guidance.CurveProcessing.Densify(_recordedCurvePoints, 1.6), 2);

            // A driven curve is a pass: move the reference to the implement's edge (#345)
            var refPoints = Models.Guidance.CurveProcessing.CreateOffsetCurve(
                Models.Guidance.CurveProcessing.CalculateHeadings(driven), RefSideOffset());
            if (refPoints.Count < 2)
            {
                // The offset removed all of it (#694): a curve tighter everywhere than half the tool.
                ReportFailure("Curve too tight to make a track from");
                return;
            }

            // Extend curve ends past boundary for U-turn detection
            var extendedPoints = ExtendCurvePastBoundary(refPoints);

            // Create the curve track
            var newTrack = Track.FromCurve(
                $"Curve {DateTime.Now:HH:mm:ss}",
                extendedPoints,
                isClosed: false);

            // Add track and select it as active (SelectedTrack setter handles IsActive and map update)
            AddSavedTrack(newTrack.PlacedAt(refPoints[0], refPoints[^1]));
            SelectedTrack = newTrack;
            SaveTracksToFile();

            StatusMessage = $"Created curve with {_recordedCurvePoints.Count} points: {newTrack.Name}";
            _logger.LogDebug($"[Curve] Created curve track: {newTrack.Name} with {_recordedCurvePoints.Count} points");

            // Clear recording display from map
            _mapService.ClearRecordingPoints();

            // Reset state
            CurrentABCreationMode = ABCreationMode.None;
            _recordedCurvePoints.Clear();
            _lastCurvePoint = null;
            OnPropertyChanged(nameof(IsRecordingCurve));
            OnPropertyChanged(nameof(RecordedCurvePointCount));
        });

        StartDrawABModeCommand = new RelayCommand(() =>
        {
            State.UI.CloseDialog();
            CurrentABCreationMode = ABCreationMode.DrawAB;
            CurrentABPointStep = ABPointStep.SettingPointA;
            PendingPointA = null;
            StatusMessage = ABCreationInstructions;
        });

        StartDrawCurveModeCommand = new RelayCommand(() =>
        {
            State.UI.CloseDialog();
            CurrentABCreationMode = ABCreationMode.DrawCurve;
            _drawnCurvePoints.Clear();
            StatusMessage = ABCreationInstructions;
            OnPropertyChanged(nameof(IsDrawingCurve));
            OnPropertyChanged(nameof(DrawnCurvePointCount));
            OnPropertyChanged(nameof(ABCreationInstructions));
        });

        FinishDrawCurveCommand = new RelayCommand(() =>
        {
            if (CurrentABCreationMode != ABCreationMode.DrawCurve)
            {
                return;
            }

            // Need at least 2 points for a valid track
            if (_drawnCurvePoints.Count < 2)
            {
                ReportFailure($"Need at least 2 points (have {_drawnCurvePoints.Count})");
                return;
            }

            // Clear drawing display from map
            _mapService.ClearRecordingPoints();

            // Deactivate all existing tracks before adding the new one
            foreach (var existingTrack in SavedTracks)
            {
                existingTrack.IsActive = false;
            }

            Track newTrack;

            // Along the fence between two taps in a row on it, an AB line through two, else a smooth curve through them all:
            // the line the map showed the passes of before Finish (LinePreviewService, fork only).
            var (points, shape) = Models.Guidance.DrawnLine.FromTaps(_drawnCurvePoints, Models.Guidance.DrawnLine.Fence(State.Field.CurrentBoundary?.OuterBoundary));
            if (shape == Models.Guidance.DrawnLine.Shape.Straight)
            {
                newTrack = Track.FromABLine($"AB_{points[0].Heading * 180.0 / Math.PI:F1} {DateTime.Now:HH:mm:ss}", points[0], points[1]);
                StatusMessage = $"Created AB line: {newTrack.Name}";
            }
            else
            {
                newTrack = Track.FromCurve($"DrawnCurve {DateTime.Now:HH:mm:ss}", points, isClosed: false);
                StatusMessage = shape == Models.Guidance.DrawnLine.Shape.AlongFence
                    ? $"Created curve along the boundary: {newTrack.Name}"
                    : $"Created smooth curve from {_drawnCurvePoints.Count} control points: {newTrack.Name}";
            }
            _logger.LogDebug($"[DrawCurve] {newTrack.Name}: {shape} from {_drawnCurvePoints.Count} points, {points.Count} points in the line");

            // Add track and select it as active (SelectedTrack setter handles IsActive and map update)
            AddSavedTrack(newTrack.PlacedAt(_drawnCurvePoints[0], _drawnCurvePoints[^1]));
            SelectedTrack = newTrack;
            SaveTracksToFile();

            // Reset state
            CurrentABCreationMode = ABCreationMode.None;
            _drawnCurvePoints.Clear();
            OnPropertyChanged(nameof(IsDrawingCurve));
            OnPropertyChanged(nameof(DrawnCurvePointCount));
        });

        UndoLastDrawnPointCommand = new RelayCommand(() =>
        {
            if (CurrentABCreationMode != ABCreationMode.DrawCurve || _drawnCurvePoints.Count == 0)
            {
                return;
            }

            _drawnCurvePoints.RemoveAt(_drawnCurvePoints.Count - 1);

            // Update map display
            if (_drawnCurvePoints.Count > 0)
            {
                var displayPoints = _drawnCurvePoints.Select(p => (p.Easting, p.Northing)).ToList();
                _mapService.SetRecordingPoints(displayPoints);
            }
            else
            {
                _mapService.ClearRecordingPoints();
            }

            OnPropertyChanged(nameof(DrawnCurvePointCount));
            OnPropertyChanged(nameof(ABCreationInstructions));
            StatusMessage = $"Removed last point ({_drawnCurvePoints.Count} points remaining)";
        });

        SetABPointCommand = new RelayCommand<object?>(param =>
        {
            _logger.LogDebug($"[SetABPointCommand] Called with param={param?.GetType().Name ?? "null"}, Mode={CurrentABCreationMode}, Step={CurrentABPointStep}");

            // A point on the map is for a line drawn on the map only (#1278: with Drive AB a touch set Point A where the tractor was).
            if (CurrentABCreationMode == ABCreationMode.None
                || (param is Position && CurrentABCreationMode is not (ABCreationMode.DrawAB or ABCreationMode.DrawCurve))) return;

            // Handle curve mode - tap to finish recording
            if (CurrentABCreationMode == ABCreationMode.Curve)
            {
                _logger.LogDebug($"[SetABPointCommand] Curve mode - finishing with {_recordedCurvePoints.Count} points");
                FinishCurveRecordingCommand?.Execute(null);
                return;
            }

            // Handle draw curve mode - tap to add points
            if (CurrentABCreationMode == ABCreationMode.DrawCurve && param is Position curveMapPos)
            {
                // Calculate heading from previous point (or use 0 for first point)
                double heading = 0;
                if (_drawnCurvePoints.Count > 0)
                {
                    var lastPt = _drawnCurvePoints[^1];
                    heading = Math.Atan2(curveMapPos.Easting - lastPt.Easting, curveMapPos.Northing - lastPt.Northing);
                }

                var point = new Vec3(curveMapPos.Easting, curveMapPos.Northing, heading);
                _drawnCurvePoints.Add(point);

                // Update map display
                var displayPoints = _drawnCurvePoints.Select(p => (p.Easting, p.Northing)).ToList();
                _mapService.SetRecordingPoints(displayPoints);

                OnPropertyChanged(nameof(DrawnCurvePointCount));
                OnPropertyChanged(nameof(ABCreationInstructions));
                StatusMessage = $"Added point {_drawnCurvePoints.Count} - tap more points or Finish";
                _logger.LogDebug($"[SetABPointCommand] DrawCurve - Added point {_drawnCurvePoints.Count}: E={curveMapPos.Easting:F2}, N={curveMapPos.Northing:F2}");
                return;
            }

            Position pointToSet;

            if (CurrentABCreationMode == ABCreationMode.DriveAB)
            {
                // The pivot the cycle wrote (AgOpenGPS btnALine/btnBLine take pivotAxlePos), not
                // the 5 Hz status mirror, which sat up to 200 ms behind the tractor.
                var v = State.Vehicle;
                pointToSet = new Position
                {
                    Latitude = v.Latitude,
                    Longitude = v.Longitude,
                    Easting = v.Easting,
                    Northing = v.Northing,
                    Heading = v.Heading
                };
                _logger.LogDebug($"[SetABPointCommand] DriveAB - GPS position: E={Easting:F2}, N={Northing:F2}");
            }
            else if (CurrentABCreationMode == ABCreationMode.DrawAB && param is Position mapPos)
            {
                pointToSet = mapPos;
                _logger.LogDebug($"[SetABPointCommand] DrawAB - Map position: E={mapPos.Easting:F2}, N={mapPos.Northing:F2}");
            }
            else
            {
                _logger.LogDebug($"[SetABPointCommand] Invalid state - returning");
                return;
            }

            if (CurrentABPointStep == ABPointStep.SettingPointA)
            {
                PendingPointA = pointToSet;
                CurrentABPointStep = ABPointStep.SettingPointB;
                StatusMessage = ABCreationInstructions;
                _logger.LogDebug($"[SetABPointCommand] Set Point A: E={pointToSet.Easting:F2}, N={pointToSet.Northing:F2}");
            }
            else if (CurrentABPointStep == ABPointStep.SettingPointB)
            {
                if (PendingPointA != null)
                {
                    // A and B on one spot have no direction: atan2(0, 0) made a line due north
                    // that the operator never drew (a double tap on the map, Set B pressed
                    // before moving). The same 1 m as Lat/Lon A-B; B can still be set once the
                    // tractor has moved or the next tap lands elsewhere.
                    double dE = pointToSet.Easting - PendingPointA.Easting;
                    double dN = pointToSet.Northing - PendingPointA.Northing;
                    if (dE * dE + dN * dN < 1.0)
                    {
                        ReportFailure("A and B must be at least 1 m apart");
                        return;
                    }

                    // Deactivate all existing tracks before adding the new one
                    foreach (var existingTrack in SavedTracks)
                    {
                        existingTrack.IsActive = false;
                    }

                    var heading = CalculateHeading(PendingPointA, pointToSet);
                    var headingRadians = heading * Math.PI / 180.0;

                    // A driven line is a pass: move the reference to the implement's edge (#345)
                    double refDist = CurrentABCreationMode == ABCreationMode.DriveAB ? RefSideOffset() : 0;
                    var (aE, aN) = ShiftRight(PendingPointA.Easting, PendingPointA.Northing, headingRadians, refDist);
                    var (bE, bN) = ShiftRight(pointToSet.Easting, pointToSet.Northing, headingRadians, refDist);

                    // Extend AB Line points past boundary for proper U-turn detection
                    var (extendedA, extendedB) = ExtendABLinePastBoundary(
                        new Vec3(aE, aN, headingRadians),
                        new Vec3(bE, bN, headingRadians));

                    var newTrack = Track.FromABLine(
                        $"AB_{heading:F1} {DateTime.Now:HH:mm:ss}",
                        extendedA,
                        extendedB);

                    // Add track and select it as active (SelectedTrack setter handles IsActive and map update)
                    AddSavedTrack(newTrack.PlacedAt(new Vec3(aE, aN, 0), new Vec3(bE, bN, 0)));
                    SelectedTrack = newTrack;
                    SaveTracksToFile();
                    StatusMessage = $"Created AB line: {newTrack.Name} ({heading:F1})";
                    _logger.LogDebug($"[SetABPointCommand] Created AB Line: {newTrack.Name}");

                    CurrentABCreationMode = ABCreationMode.None;
                    CurrentABPointStep = ABPointStep.None;
                    PendingPointA = null;
                }
            }
        });

        CancelABCreationCommand = new RelayCommand(() =>
        {
            // Clean up curve recording state if active
            if (CurrentABCreationMode == ABCreationMode.Curve)
            {
                _mapService.ClearRecordingPoints(); // Clear recording display from map
                _recordedCurvePoints.Clear();
                _lastCurvePoint = null;
                OnPropertyChanged(nameof(IsRecordingCurve));
                OnPropertyChanged(nameof(RecordedCurvePointCount));
            }

            // Clean up draw curve state if active
            if (CurrentABCreationMode == ABCreationMode.DrawCurve)
            {
                _mapService.ClearRecordingPoints(); // Clear drawing display from map
                _drawnCurvePoints.Clear();
                OnPropertyChanged(nameof(IsDrawingCurve));
                OnPropertyChanged(nameof(DrawnCurvePointCount));
            }

            CurrentABCreationMode = ABCreationMode.None;
            CurrentABPointStep = ABPointStep.None;
            PendingPointA = null;
            StatusMessage = "AB line/curve creation cancelled";
        });

        CycleABLinesCommand = new RelayCommand(() => CycleTrack(+1));
        CycleABLinesBackCommand = new RelayCommand(() => CycleTrack(-1));

        // Nudge commands
        NudgeLeftCommand = new RelayCommand(() =>
        {
            NudgeTrack(-ConfigStore.AutoSteer.NudgeDistance * 0.01); // cm to m, negative = left
        });

        NudgeRightCommand = new RelayCommand(() =>
        {
            NudgeTrack(ConfigStore.AutoSteer.NudgeDistance * 0.01); // cm to m, positive = right
        });

        FineNudgeLeftCommand = new RelayCommand(() =>
        {
            NudgeTrack(-ConfigStore.AutoSteer.NudgeDistance * 0.0025); // 1/4 of standard nudge, left
        });

        FineNudgeRightCommand = new RelayCommand(() =>
        {
            NudgeTrack(ConfigStore.AutoSteer.NudgeDistance * 0.0025); // 1/4 of standard nudge, right
        });

        // Half-tool-width nudge (legacy FormNudge half-tool buttons)
        HalfToolNudgeLeftCommand = new RelayCommand(() =>
        {
            double halfWidth = (ConfigStore.ActualToolWidth - ConfigStore.Tool.Overlap) * 0.5;
            NudgeTrack(-halfWidth);
        });

        HalfToolNudgeRightCommand = new RelayCommand(() =>
        {
            double halfWidth = (ConfigStore.ActualToolWidth - ConfigStore.Tool.Overlap) * 0.5;
            NudgeTrack(halfWidth);
        });

        // Reset nudge to zero (legacy FormNudge zero button)
        ResetNudgeCommand = new RelayCommand(() =>
        {
            if (SelectedTrack == null) return;
            (SelectedTrack.NudgeDistance, SelectedTrack.PassWidth, SelectedTrack.Nudge) = TrackPassPosition.Reset(SelectedTrack);
            _intents.RequestGuidanceResetNudge();
            StatusMessage = "Nudge reset to zero";
        });

        // Lengthen / shorten the active line at its A or B end (AB flyout A+/B+/A−/B−, #93;
        // AgOpenGPS FormABDraw btnALength/btnAShrink).
        ExtendTrackACommand = new RelayCommand(() => MoveSelectedTrackEnd(atStart: true, TrackEndStepMeters));
        ExtendTrackBCommand = new RelayCommand(() => MoveSelectedTrackEnd(atStart: false, TrackEndStepMeters));
        ShrinkTrackACommand = new RelayCommand(() => MoveSelectedTrackEnd(atStart: true, -TrackEndStepMeters));
        ShrinkTrackBCommand = new RelayCommand(() => MoveSelectedTrackEnd(atStart: false, -TrackEndStepMeters));

        // Bottom Strip Commands - cycle through preset coverage colors
        ChangeMappingColorCommand = new RelayCommand(() =>
        {
            uint[] presets = new uint[]
            {
                0x98FB98, // Pale green (default)
                0x00CED1, // Dark turquoise
                0xFFD700, // Gold
                0xFF8C00, // Dark orange
                0xFF69B4, // Hot pink
                0x87CEEB, // Sky blue
                0xDDA0DD, // Plum
                0xF0E68C, // Khaki
            };

            var tool = ConfigStore.Tool;
            uint current = tool.SingleCoverageColor;

            // Find current index and cycle to next
            int idx = Array.IndexOf(presets, current);
            int next = (idx + 1) % presets.Length;
            tool.SingleCoverageColor = presets[next];

            // Extract RGB for status message
            byte r = (byte)((presets[next] >> 16) & 0xFF);
            byte g = (byte)((presets[next] >> 8) & 0xFF);
            byte b = (byte)(presets[next] & 0xFF);
            string[] names = { "Green", "Turquoise", "Gold", "Orange", "Pink", "Blue", "Plum", "Khaki" };
            StatusMessage = $"Coverage color: {names[next]}";
        });

        SnapToPivotCommand = new RelayCommand(() =>
        {
            if (SelectedTrack == null)
            {
                ReportFailure("No track selected");
                return;
            }
            // Snap by nudging the track by the current cross-track error (XTE)
            // This aligns the guidance line to the vehicle's current position
            double xte = State.Guidance.CrossTrackError;
            if (Math.Abs(xte) < 0.001)
            {
                StatusMessage = "Already on track";
                return;
            }
            NudgeTrack(xte);
        });

        // Cycle Normal → Alternative → Ignore worked tracks, like AgOpenGPS's skip button;
        // the two skip modes skip at least 1 row (#111). Every tap starts from the operator's
        // own row count, as AgOpenGPS resets rowSkipsWidth to the saved setting, so back in
        // Normal the 1 row the skip modes needed is gone (nightly C5).
        ToggleUTurnSkipRowsCommand = new RelayCommand(() =>
        {
            UTurnSkipMode = (UTurnSkipMode + 1) % 3;
            UTurnSkipRows = UTurnSkipMode != 0 ? Math.Max(1, _uTurnSkipRowsChosen) : _uTurnSkipRowsChosen;
            // The setters above push the new pattern to the pipeline (SetYouTurnConfig),
            // which drops the snake sequence so it rebuilds on the next turn.
            StatusMessage = UTurnSkipMode switch
            {
                1 => $"U-Turn skip: alternative ({UTurnSkipRows} rows)",
                2 => $"U-Turn skip: ignore worked tracks ({UTurnSkipRows} rows)",
                _ => $"U-Turn skip: normal ({UTurnSkipRows} rows)",
            };
            SaveUTurnSkipToField(); // the field keeps its own choice, also after the app is closed
        });

        CycleUTurnSkipRowsCommand = new RelayCommand(() =>
        {
            UTurnSkipRows = (UTurnSkipRows + 1) % 10;
            _uTurnSkipRowsChosen = UTurnSkipRows;
            StatusMessage = $"Skip rows: {UTurnSkipRows}";
            SaveUTurnSkipToField();
        });

        // Flags Commands
        PlaceRedFlagCommand = new RelayCommand(() => PlaceFlag(FlagColor.Red));

        PlaceFlagHereCommand = new RelayCommand(() => PlaceFlag(null));

        // Section control commands
        ToggleManualModeCommand = new RelayCommand(() =>
        {
            // The section buttons need an open field, as AgOpenGPS's button panel does (disabled
            // with no job, so the hotkeys' and the work switch's PerformClick do nothing). With no
            // field the section bar is hidden: a section switched on by the M, N or 1-8 keys or by
            // lowering the implement would have sprayed with nothing on the screen to turn it off.
            if (!IsFieldOpen) return;

            IsManualSectionMode = !IsManualSectionMode;
            if (IsManualSectionMode)
                IsSectionMasterOn = false;

            var newState = IsManualSectionMode ? SectionButtonState.On : SectionButtonState.Off;
            _sectionControlService.SetAllSections(newState);
            // Sound on the user button press only — NOT in OnSectionStateChanged, which also
            // fires every auto coverage cycle and would spam it (issue #48).
            _audioService.Play(IsManualSectionMode
                ? Services.Interfaces.SoundEffect.SectionOn
                : Services.Interfaces.SoundEffect.SectionOff);

            StatusMessage = IsManualSectionMode ? "All sections ON" : "All sections OFF";
            if (IsManualSectionMode) WarnSectionsWithoutRelay();
        });

        ToggleSectionMasterCommand = new RelayCommand(() =>
        {
            if (!IsFieldOpen) return; // as ToggleManualModeCommand
            IsSectionMasterOn = !IsSectionMasterOn;
            if (IsSectionMasterOn)
                IsManualSectionMode = false;

            var newState = IsSectionMasterOn ? SectionButtonState.Auto : SectionButtonState.Off;
            _sectionControlService.SetAllSections(newState);
            _audioService.Play(IsSectionMasterOn
                ? Services.Interfaces.SoundEffect.SectionOn
                : Services.Interfaces.SoundEffect.SectionOff);

            StatusMessage = IsSectionMasterOn ? "All sections AUTO" : "All sections OFF";
            if (IsSectionMasterOn) WarnSectionsWithoutRelay();
        });

        ToggleSectionCommand = new RelayCommand<object>(param =>
        {
            if (param == null) return;
            if (!IsFieldOpen) return; // as ToggleManualModeCommand

            int sectionIndex;
            if (param is int intVal)
                sectionIndex = intVal;
            else if (param is string strVal && int.TryParse(strVal, out var parsed))
                sectionIndex = parsed;
            else
                return;

            if (sectionIndex < 0 || sectionIndex >= _sectionControlService.NumSections)
                return;

            var currentState = _sectionControlService.SectionStates[sectionIndex].ButtonState;
            var newState = currentState switch
            {
                SectionButtonState.Off => SectionButtonState.Auto,
                SectionButtonState.Auto => SectionButtonState.On,
                SectionButtonState.On => SectionButtonState.Off,
                _ => SectionButtonState.Off
            };

            _sectionControlService.SetSectionState(sectionIndex, newState);
            _audioService.Play(newState == SectionButtonState.Off
                ? Services.Interfaces.SoundEffect.SectionOff
                : Services.Interfaces.SoundEffect.SectionOn);
            StatusMessage = $"Section {sectionIndex + 1}: {newState}";
            if (newState != SectionButtonState.Off) WarnSectionsWithoutRelay();
        });

        ToggleYouTurnCommand = new RelayCommand(() =>
        {
            // No U-turns on a closed/polygon track — there's no field end to turn at (#421).
            if (IsActiveTrackClosed)
            {
                SwitchYouTurn(false, "closed track");
                StatusMessage = "U-turns aren't available on a closed (polygon) track";
                return;
            }

            _youTurnsOnBeforeClosedTrack = false; // the operator's choice stands
            SwitchYouTurn(!IsYouTurnEnabled, "U-turn button");
            SyncGuidanceStateToPipeline();
            StatusMessage = IsYouTurnEnabled ? "YouTurn enabled" : "YouTurn disabled";
        });

        ManualYouTurnLeftCommand = new RelayCommand(TriggerManualYouTurnLeft);
        ManualYouTurnRightCommand = new RelayCommand(TriggerManualYouTurnRight);
        // The operator's answer to the offered way to the start of the pass (fork only).
        TakeLineEntryCommand = new RelayCommand(() => _intents.RequestLineEntryAnswer(take: true));
        KeepNearestEntryCommand = new RelayCommand(() => _intents.RequestLineEntryAnswer(take: false));
        ToggleUTurnDirectionCommand = new RelayCommand(ToggleUTurnDirection);

        // The parameter says what toggled it, for the log: null is the operator (the screen
        // button or its hotkey); the module's steer switch, kickouts and guards pass a reason.
        ToggleAutoSteerCommand = new RelayCommand<string?>(source =>
        {
            // Disengage is always allowed — the user must be able to stop the
            // tractor even after the track/field has been cleared. Engagement
            // is the only path with preconditions.
            if (!IsAutoSteerEngaged && !IsAutoSteerAvailable)
            {
                ReportFailure("AutoSteer not available - no active track");
                return;
            }

            // A dual heading that doesn't match the way the tractor moves: guidance would steer
            // for a tractor driving across its line (offset 90° out), or backwards along it
            // (180° out, which reads as reversing). Engaging while really reversing isn't needed:
            // engaged AutoSteer keeps on when the tractor reverses, as before. Nor with no position (#1353): it steered for a second.
            if (!IsAutoSteerEngaged && (_gpsService.IsPositionStale ? _gpsService.WhyNoFix("no position from the receiver") : WhyDualHeadingCannotSteer()) is { } why)
            {
                ReportFailure("AutoSteer not available - " + why);
                return;
            }

            // The steer wizard drives the steering itself (#154). Every engage — screen button,
            // web command, hotkey, the module's steer switch / button — comes through here.
            if (!IsAutoSteerEngaged && (IsSteerWizardOpen || _autoSteerService.IsInFreeDriveMode))
            {
                ReportFailure("AutoSteer is off while " + (IsSteerWizardOpen ? "the steer wizard is open" : "Free Drive is on"));
                return;
            }

            // Settings the guidance cannot steer with, however they got there (a profile from
            // before the settings had ranges, a hand-edited file): a wheelbase of 0 never steers,
            // a negative one steers away from the line, an overlap as wide as the implement
            // puts every pass on one line.
            if (!IsAutoSteerEngaged && Models.Configuration.VehicleToolLimits.WhyCannotSteer(ConfigStore) is { } cannot)
            {
                ReportFailure("AutoSteer not available - " + cannot);
                return;
            }

            // Engagement has no boundary/headland preconditions.
            //  - No boundary: AB-lines-only workflow with manual sections.
            //  - Boundary but no headland: auto-uturn still works against a
            //    synthetic headland line inset from the outer boundary by
            //    (UTurnRadius + UTurnDistanceFromBoundary). See
            //    GpsPipelineService.GetOrComputeSyntheticHeadland.

            IsAutoSteerEngaged = !IsAutoSteerEngaged;
            if (IsAutoSteerEngaged)
                _logger.LogInformation("[AutoSteer] On: {Source}", source ?? "AutoSteer button");
            else
                LogAutoSteerOff(source ?? "AutoSteer button");
            _audioService.Play(IsAutoSteerEngaged
                ? Services.Interfaces.SoundEffect.AutoSteerOn
                : Services.Interfaces.SoundEffect.AutoSteerOff);
            if (IsAutoSteerEngaged)
            {
                _autoSteerService.Engage();
                double widthMinusOverlap = ConfigStore.ActualToolWidth - Tool.Overlap;
                _logger.LogDebug($"[NUDGE] AutoSteer ENGAGED: State.Guidance.HowManyPathsAway={State.Guidance.HowManyPathsAway}, offset={State.Guidance.HowManyPathsAway * widthMinusOverlap:F2}m");
            }
            else
            {
                _autoSteerService.Disengage();
            }
            SyncGuidanceStateToPipeline();
            StatusMessage = !IsAutoSteerEngaged ? "AutoSteer disengaged"
                : !IsSimulatorEnabled ? "AutoSteer ENGAGED"
                : IsSimulatorDrivingSteering ? "AutoSteer ENGAGED on the simulator - it moves the real steering"
                : "AutoSteer ENGAGED on the simulator - the steer module is not driven";
        });

        // Contour commands
        // Like AgOpenGPS btnContour_Click (#110): Auto Track off; turning contour off
        // while steering stops AutoSteer (no line to follow any more).
        ToggleContourModeCommand = new RelayCommand(() =>
        {
            IsAutoTrackEnabled = false;
            IsContourModeOn = !IsContourModeOn;
            if (!IsContourModeOn && IsAutoSteerEngaged)
            {
                ToggleAutoSteerCommand?.Execute("contour mode turned off");
                ReportFailure("Guidance stopped - contour off");
                return;
            }
            StatusMessage = IsContourModeOn ? "Contour mode ON" : "Contour mode OFF";
        });

        // Contour lock (AgOpenGPS btnContourLock): keep following the current strip.
        ToggleContourLockCommand = new RelayCommand(() =>
        {
            if (!IsContourModeOn) return;
            bool locked = _gpsPipelineService.ToggleContourLock();
            State.Operation.IsContourLocked = locked;
            StatusMessage = locked ? "Contour locked" : "Contour unlocked";
        });

        // Delete the recorded contour paths — and nothing else, like AgOpenGPS
        // deleteContourPaths (ct.stripList.Clear()). This used to clear ALL coverage plus
        // every track's nudge and worked-path history, with no confirmation (#107); that's
        // Delete Applied Area's job, which asks first. The web asks before sending this.
        DeleteContoursCommand = new RelayCommand(() =>
        {
            // The recorded strips (#110), and the saved contours with them. AgOpenGPS only clears
            // them from memory, so they came back when the field reopened.
            _gpsPipelineService.ResetContours();
            DeleteContourFile();
            var contours = SavedTracks.Where(t => t.Type == TrackType.Contour).ToList();
            if (contours.Count == 0)
            {
                StatusMessage = "Contour paths deleted";
                return;
            }
            if (SelectedTrack != null && contours.Contains(SelectedTrack))
                SelectedTrack = null;
            foreach (var c in contours)
                SavedTracks.Remove(c); // mirrors into State.Field.Tracks
            RebuildRecordedPathsAndContours();
            SaveTracksToFile();
            StatusMessage = $"Deleted {contours.Count} contour path(s)";
        });

        DeleteAppliedAreaCommand = new RelayCommand(() =>
        {
            ShowConfirmationDialog(
                "Delete Applied Area",
                "Are you sure you want to delete all applied area coverage? This cannot be undone.",
                DeleteAppliedAreaConfirmed);
        }, () => IsFieldOpen);

        // Tram line commands
        ToggleTramDisplayCommand = new RelayCommand(() =>
        {
            var tram = ConfigStore.Tram;

            // Cycle through modes like legacy: if only parallel lines, toggle on/off
            // Otherwise cycle Off -> All -> Lines -> Outer -> Off
            if (_tramLineService.ParallelTramLines.Count > 0 &&
                _tramLineService.OuterBoundaryTrack.Count == 0)
            {
                tram.DisplayMode = tram.DisplayMode != Models.Configuration.TramDisplayMode.Off
                    ? Models.Configuration.TramDisplayMode.Off
                    : Models.Configuration.TramDisplayMode.LinesOnly;
            }
            else
            {
                tram.DisplayMode = tram.DisplayMode switch
                {
                    Models.Configuration.TramDisplayMode.Off => Models.Configuration.TramDisplayMode.All,
                    Models.Configuration.TramDisplayMode.All => Models.Configuration.TramDisplayMode.LinesOnly,
                    Models.Configuration.TramDisplayMode.LinesOnly => Models.Configuration.TramDisplayMode.OuterOnly,
                    _ => Models.Configuration.TramDisplayMode.Off,
                };
            }

            UpdateTramLines(SelectedTrack);
            OnPropertyChanged(nameof(TramDisplayLabel));
            StatusMessage = tram.DisplayMode switch
            {
                Models.Configuration.TramDisplayMode.Off => "Tram lines OFF",
                Models.Configuration.TramDisplayMode.All => "Tram lines: All",
                Models.Configuration.TramDisplayMode.LinesOnly => "Tram lines: Lines only",
                Models.Configuration.TramDisplayMode.OuterOnly => "Tram lines: Outer only",
                _ => "Tram lines"
            };
        });

        BuildTramLinesCommand = new RelayCommand(() =>
        {
            // Systems resolve their own references. Without systems we build
            // controlled-traffic lanes parallel to the field boundary, so a boundary
            // is required (no guidance track needed).
            if (ConfigStore.Tram.Systems.Count == 0 && !HasBoundary)
            {
                ShowErrorDialog("No Boundary",
                    "Create a field boundary before building tram lines.");
                return;
            }

            ConfigStore.Tram.DisplayMode = Models.Configuration.TramDisplayMode.All;
            UpdateTramLines(SelectedTrack);
            OnPropertyChanged(nameof(TramDisplayLabel));
            StatusMessage = ConfigStore.Tram.Systems.Count > 0
                ? $"Tram lines built from {ConfigStore.Tram.Systems.Count} system(s)"
                : SelectedTrack != null
                    ? $"Tram lines built from '{SelectedTrack.Name}'"
                    : "Tram lines built from boundary";
        });

        void SetTramMode(Models.Configuration.TramDisplayMode mode)
        {
            ConfigStore.Tram.DisplayMode = mode;
            UpdateTramLines(SelectedTrack);
            OnPropertyChanged(nameof(TramDisplayLabel));
        }

        ToggleTramLeftManualCommand = new RelayCommand(() =>
        {
            _tramLineService.IsLeftManualOn = !_tramLineService.IsLeftManualOn;
        });

        ToggleTramRightManualCommand = new RelayCommand(() =>
        {
            _tramLineService.IsRightManualOn = !_tramLineService.IsRightManualOn;
        });

        CreateTrackFromBoundaryCommand = new RelayCommand(() =>
        {
            var boundary = State.Field.CurrentBoundary?.OuterBoundary;
            if (boundary?.Points == null || boundary.Points.Count < 3)
            {
                ShowErrorDialog("No Boundary", "Load a field with a boundary first.");
                return;
            }

            // The longest side, between two corners (as All Edges finds them): a straight side an
            // AB line, a bowed one a curve.
            if (Models.Track.BoundaryEdgeTracks.BuildSides(boundary.Points) is { Count: > 0 } sides)
            {
                var (side, length) = sides.MaxBy(x => x.Length);
                side.Name = $"Longest Edge ({length:F0}m)";
                AddSavedTrack(side);
                SaveTracksToFile(); // persist now (#107), before selecting — see A+ below
                SelectedTrack = side;
                StatusMessage = $"Created a line along the longest boundary side ({length:F0}m)";
                return;
            }

            // No corners (a round field): the longest piece between two boundary points.
            var pts = boundary.Points;
            double maxDist = 0;
            int bestIdx = 0;

            for (int i = 0; i < pts.Count; i++)
            {
                int next = (i + 1) % pts.Count;
                double dx = pts[next].Easting - pts[i].Easting;
                double dy = pts[next].Northing - pts[i].Northing;
                double dist = Math.Sqrt(dx * dx + dy * dy);
                if (dist > maxDist)
                {
                    maxDist = dist;
                    bestIdx = i;
                }
            }

            var p1 = pts[bestIdx];
            var p2 = pts[(bestIdx + 1) % pts.Count];
            double heading = Math.Atan2(p2.Easting - p1.Easting, p2.Northing - p1.Northing);

            // Extend 50m past both ends for full field coverage
            var a = new Models.Base.Vec3(
                p1.Easting - Math.Sin(heading) * 50,
                p1.Northing - Math.Cos(heading) * 50,
                heading);
            var b = new Models.Base.Vec3(
                p2.Easting + Math.Sin(heading) * 50,
                p2.Northing + Math.Cos(heading) * 50,
                heading);

            var track = new Models.Track.Track
            {
                Name = $"Boundary Edge {bestIdx + 1}",
                Points = new System.Collections.Generic.List<Models.Base.Vec3> { a, b },
                Type = Models.Track.TrackType.ABLine,
                IsVisible = true
            };

            AddSavedTrack(track);
            SaveTracksToFile(); // persist now, not only on field close (#107) — before selecting, so the
                                // previous track's live pass/nudge isn't written onto the new one
            SelectedTrack = track;
            StatusMessage = $"Created AB line from longest boundary edge ({maxDist:F0}m)";
        });

        CreateCurveFromBoundaryCommand = new RelayCommand(() =>
        {
            var boundary = State.Field.CurrentBoundary?.OuterBoundary;
            if (boundary?.Points == null || boundary.Points.Count < 3)
            {
                ShowErrorDialog("No Boundary", "Load a field with a boundary first.");
                return;
            }

            var pts = boundary.Points;

            // The fence itself is the reference line, as in AgOpenGPS: passes lie half a
            // width either side of it (PassGeometry), so the one inside the field keeps the
            // whole implement in (#422) and the nearest-pass pick takes it. It gets a point
            // every metre or so, as AgOpenGPS's fence line has, so inward passes round off
            // their corners instead of keeping them sharp and skewed (#450). The loop is
            // closed (last point = first) and the headings are recomputed in the curve-segment
            // convention (atan2(dEast,dNorth)): guidance's "which way is forward" test keys
            // off them, and the boundary's stored heading made it random (#422).
            var ring = new System.Collections.Generic.List<Models.Base.Vec3>(pts.Count);
            for (int i = 0; i < pts.Count; i++)
                ring.Add(new Models.Base.Vec3(pts[i].Easting, pts[i].Northing, 0));
            var curvePoints = Models.Guidance.CurveProcessing.DensifyLoop(ring);

            var track = new Models.Track.Track
            {
                Name = "Boundary Curve",
                Points = curvePoints,
                Type = Models.Track.TrackType.Curve,
                IsVisible = true,
                // The boundary curve is a closed loop; guidance must wrap at the
                // seam instead of treating it as an open polyline that "ends".
                IsClosed = true
            };

            AddSavedTrack(track);
            SaveTracksToFile(); // persist now, not only on field close (#107) — before selecting, so the
                                // previous track's live pass/nudge isn't written onto the new one
            SelectedTrack = track;
            StatusMessage = $"Created boundary curve ({curvePoints.Count} points)";
        });

        CreateTracksFromAllEdgesCommand = new RelayCommand(() =>
        {
            var boundary = State.Field.CurrentBoundary?.OuterBoundary;
            if (boundary?.Points == null || boundary.Points.Count < 3)
            {
                ShowErrorDialog("No Boundary", "Load a field with a boundary first.");
                return;
            }

            // A straight edge becomes an AB line, a curved one an AB curve (#365).
            var edges = Models.Track.BoundaryEdgeTracks.Build(boundary.Points);
            foreach (var t in edges) AddSavedTrack(t);
            int created = edges.Count;
            int curves = edges.Count(t => t.Type == Models.Track.TrackType.Curve);

            if (created > 0)
            {
                SaveTracksToFile(); // persist now (#107), before selecting — see A+ above
                SelectedTrack = SavedTracks[SavedTracks.Count - 1];
            }
            if (created > 0)
                StatusMessage = curves > 0
                    ? $"Created {created - curves} AB lines and {curves} curves from boundary edges"
                    : $"Created {created} AB lines from boundary edges";
            else
                // Said to the operator: the status message is not shown, and the tap looked
                // as if it had done nothing (#933).
                ReportFailure("No edges found: this boundary has no corners. Use Boundary Curve for a field without them");
        });

        // Map zoom commands
        Toggle3DModeCommand = new RelayCommand(() =>
        {
            _mapService.Toggle3DMode();
            Is2DMode = !_mapService.Is3DMode;
        });

        ZoomInCommand = new RelayCommand(() =>
        {
            _mapService.Zoom(1.2);
        });

        ZoomOutCommand = new RelayCommand(() =>
        {
            _mapService.Zoom(0.8);
        });
    }

    /// <summary>An AB line's points run on past the outer boundary, so a turn finds its crossing.</summary>
    private (Vec3 extendedA, Vec3 extendedB) ExtendABLinePastBoundary(Vec3 pointA, Vec3 pointB) =>
        Models.Guidance.DrawnLine.ExtendStraight(pointA, pointB, Models.Guidance.DrawnLine.Fence(State.Field.CurrentBoundary?.OuterBoundary));

    /// <summary>A curve's ends run on past the outer boundary, so a turn finds its crossing.</summary>
    private List<Vec3> ExtendCurvePastBoundary(List<Vec3> points) =>
        Models.Guidance.DrawnLine.ExtendCurve(points, Models.Guidance.DrawnLine.Fence(State.Field.CurrentBoundary?.OuterBoundary));

    private const double TrackEndStepMeters = 5.0;

    /// <summary>
    /// The selected track's points were replaced (smooth, extend/shrink, swap A/B). Re-push
    /// it to the pipeline — SetActiveTrack drops the cycle's guidance state, whose
    /// nearest-segment index and PP integral refer to the old point list — then refresh
    /// the map and persist.
    /// </summary>
    /// <summary>
    /// Cycle Lines forward (+1) or back (−1), as AgOpenGPS btnCycleLines / btnCycleLinesBk:
    /// the next visible track, auto track off (a track picked by hand wins), and AutoSteer
    /// and auto U-turn off when the track changes, so the vehicle doesn't swing onto the
    /// new line by itself (#336). Onto a closed track U-turns go off as the closed track turns
    /// them off, remembered, so an open track after it gives them back, as when it is picked from
    /// the list (<see cref="TurnYouTurnsOffForClosedTrack"/>, <see cref="TurnYouTurnsBackOnAfterClosedTrack"/>; fork only).
    /// </summary>
    private void CycleTrack(int step)
    {
        if (SavedTracks.Count == 0)
        {
            ReportFailure("No tracks to cycle");
            return;
        }

        IsAutoTrackEnabled = false;
        int count = SavedTracks.Count;
        int current = SelectedTrack != null ? SavedTracks.IndexOf(SelectedTrack) : -1;
        int start = current < 0 ? (step > 0 ? -1 : 0) : current;
        Track? next = null;
        for (int i = 1; i <= count; i++)
        {
            var t = SavedTracks[((start + step * i) % count + count) % count];
            if (t.TakenBySwap) { next = t; break; }
        }
        if (next == null || ReferenceEquals(next, SelectedTrack)) { if (SavedTracks.Any(t => t.LeftOut)) ReportFailure("No other line is on: hold the swap button for the list"); return; }

        if (IsAutoSteerEngaged)
        {
            IsAutoSteerEngaged = false;
            _autoSteerService.Disengage();
            _audioService.Play(Services.Interfaces.SoundEffect.AutoSteerOff);
            LogAutoSteerOff("track changed");
            ReportFailure("Guidance stopped: track changed");
        }
        // Onto a closed track U-turns go off as the closed track turns them off, remembering
        // they were on, so the next open track gives them back (#319). Turned off here as a
        // plain track change, the closed track found them off and they stayed off: Eucaliptal
        // in the simulator (25 Nov 2026), the AB line, the Boundary Curve and the AB line again
        // by this button, U-turns off at the end. Done before the track changes, as before.
        if (next.IsClosed)
            TurnYouTurnsOffForClosedTrack();
        else
            SwitchYouTurn(false, "track changed");

        SelectedTrack = next; // the setter pushes it to the pipeline with its own pass and nudge
        StatusMessage = $"Active track: {next.Name}";
    }

    /// <summary>
    /// A+ line: point A at the vehicle, at the vehicle's heading or at
    /// <paramref name="headingDeg"/> (degrees true, as typed in the Quick AB dialog; AgOpenGPS
    /// FormQuickAB nudHeading) (#335).
    /// </summary>
    /// <summary>
    /// Which edge of the implement a driven line's (A+, Drive AB, recorded curve) reference
    /// goes to, AgOpenGPS's "ref side" (#345). The reference line is the edge between passes
    /// (<see cref="Models.Track.PassGeometry"/>), so the track is saved half a working width to
    /// this side, plus the tool offset, and a pass runs where the tractor drove. Drawn, typed
    /// and boundary lines aren't moved: the line itself is the edge, as in AgOpenGPS.
    /// </summary>
    public bool TrackRefSideRight { get; set; } = true;

    /// <summary>Distance (m, + = right of heading) a driven line moves to the implement's edge:
    /// AgOpenGPS FormBuildTracks/FormQuickAB <c>(width - overlap) * ±0.5 + offset</c>.</summary>
    private double RefSideOffset()
    {
        double half = (ConfigStore.ActualToolWidth - ConfigStore.Tool.Overlap) * 0.5;
        return (TrackRefSideRight ? half : -half) + ConfigStore.Tool.Offset;
    }

    private static (double E, double N) ShiftRight(double e, double n, double headingRad, double dist) =>
        (e + Math.Sin(headingRad + GeometryMath.PIBy2) * dist, n + Math.Cos(headingRad + GeometryMath.PIBy2) * dist);

    public void CreateAPlusLine(double? headingDeg)
    {
        State.UI.CloseDialog();
        if (!FieldIsOpen()) return;
        var v = State.Vehicle; // the cycle's pivot (AgOpenGPS pivotAxlePos), not the 5 Hz status mirror
        if (!HasGpsPosition(v.Easting, v.Northing))
        {
            ReportFailure("No GPS position - cannot create A+ line");
            return;
        }
        double deg = headingDeg is double h && double.IsFinite(h) ? WrapDegrees(h) : v.Heading;
        var (e, n) = ShiftRight(v.Easting, v.Northing, deg * Math.PI / 180.0, RefSideOffset());
        var track = AddABTrack($"A+ {DateTime.Now:HH:mm}", e, n, deg);
        StatusMessage = $"A+ line '{track.Name}' created at heading {deg:F1}";
    }

    /// <summary>
    /// AB line from typed coordinates (AgOpenGPS Build Tracks "Lat/Lon + Heading"): A at
    /// the given point, along <paramref name="headingDeg"/> (degrees true) (#335).
    /// </summary>
    private bool _recordingPivot;

    // Width of a pass (width − overlap), for a pivot's reference circle.
    private double PassWidth => Math.Max(ConfigStore.ActualToolWidth - ConfigStore.Tool.Overlap, 0.1);

    /// <summary>
    /// The pivot through the recorded points: the circle that fits them, with a pass where the
    /// tractor drove (its reference half a width outside, like a driven line's). Refuses points
    /// that are not on a circle or one too small or too big to be a pivot.
    /// </summary>
    private bool AddPivotFromRecording()
    {
        var fit = Models.Guidance.CurveProcessing.FitCircle(_recordedCurvePoints);
        if (fit is not { } c || c.Radius < 5 || c.Radius > 2000)
        {
            ReportFailure("Drive further round the pivot: the points don't make a circle yet");
            return false;
        }
        if (c.Rms > Math.Max(1.0, 0.02 * c.Radius))
        {
            ReportFailure($"The driven points are not on a circle (they stray {c.Rms:F1} m from it)");
            return false;
        }
        AddPivot(c.Center, c.Radius + PassWidth / 2);
        return true;
    }

    /// <summary>
    /// A water pivot from its centre typed in (AgOpenGPS Build Tracks "Pivot" lat/lon). A pass runs
    /// where the tractor is, as for a driven line; standing at the centre, the passes are AgOpenGPS's,
    /// half a width and then a whole width apart from the centre.
    /// </summary>
    public void CreateLatLonPivot(double lat, double lon)
    {
        State.UI.CloseDialog();
        if (!TryLatLonToLocal(lat, lon, out var c)) return;
        var v = State.Vehicle;
        double here = Math.Sqrt(Math.Pow(v.Easting - c.Easting, 2) + Math.Pow(v.Northing - c.Northing, 2));
        AddPivot(new Vec3(c.Easting, c.Northing, 0), here > PassWidth / 2 ? here + PassWidth / 2 : PassWidth);
    }

    private void AddPivot(Vec3 center, double referenceRadius)
    {
        foreach (var t in SavedTracks) t.IsActive = false;
        var track = Track.FromPivot($"Pivot {DateTime.Now:HH:mm}", center, referenceRadius);
        AddSavedTrack(track);
        SaveTracksToFile(); // before selecting: the previous track's pass and nudge stay its own
        SelectedTrack = track;
        StatusMessage = $"Created pivot: centre {center.Easting:F1}, {center.Northing:F1}, passes {PassWidth:F1} m apart";
    }

    public void CreateLatLonHeadingLine(double lat, double lon, double headingDeg)
    {
        State.UI.CloseDialog();
        if (!double.IsFinite(headingDeg)) { ReportFailure("Invalid heading"); return; }
        if (!TryLatLonToLocal(lat, lon, out var a)) return;

        double deg = WrapDegrees(headingDeg);
        var track = AddABTrack(string.Create(CultureInfo.InvariantCulture, $"A+ {deg:0.#}°"), a.Easting, a.Northing, deg);
        StatusMessage = $"Line '{track.Name}' created";
    }

    /// <summary>
    /// AB line through two typed points (AgOpenGPS Build Tracks "Lat/Lon"); the heading
    /// runs from A to B (#335).
    /// </summary>
    public void CreateLatLonABLine(double latA, double lonA, double latB, double lonB)
    {
        State.UI.CloseDialog();
        if (!TryLatLonToLocal(latA, lonA, out var a) || !TryLatLonToLocal(latB, lonB, out var b)) return;
        double de = b.Easting - a.Easting, dn = b.Northing - a.Northing;
        if (de * de + dn * dn < 1.0)
        {
            ReportFailure("A and B must be at least 1 m apart");
            return;
        }

        double deg = WrapDegrees(Math.Atan2(de, dn) * 180.0 / Math.PI);
        var track = AddABTrack(string.Create(CultureInfo.InvariantCulture, $"AB {deg:0.#}°"), a.Easting, a.Northing, deg);
        StatusMessage = $"Line '{track.Name}' created";
    }

    private static double WrapDegrees(double deg) => (deg % 360 + 360) % 360;

    /// <summary>A typed point in the open field's local plane, the frame guidance runs in.</summary>
    private bool TryLatLonToLocal(double lat, double lon, out GeoCoord local)
    {
        local = default;
        if (!FieldIsOpen()) return false;
        if (!double.IsFinite(lat) || lat < -90 || lat > 90)
        {
            ReportFailure("Invalid latitude (must be -90 to 90)");
            return false;
        }
        if (!double.IsFinite(lon) || lon < -180 || lon > 180)
        {
            ReportFailure("Invalid longitude (must be -180 to 180)");
            return false;
        }
        var plane = State.Field.LocalPlane;
        if (plane == null)
        {
            ReportFailure("Open a field first");
            return false;
        }
        local = plane.ConvertWgs84ToGeoCoord(new Wgs84(lat, lon));
        return true;
    }

    /// <summary>Add a straight track from (e, n) along <paramref name="deg"/>, make it the active one.</summary>
    private Track AddABTrack(string name, double e, double n, double deg)
    {
        double headingRad = deg * Math.PI / 180.0;
        var pointA = new Vec3(e, n, headingRad);
        // Point B 100 m ahead along the heading
        var pointB = new Vec3(e + Math.Sin(headingRad) * 100.0, n + Math.Cos(headingRad) * 100.0, headingRad);

        var track = Track.FromABLine(name, pointA, pointB);
        AddSavedTrack(track);
        SaveTracksToFile(); // persist now, not only on field close (#107) — before selecting, so the
                            // previous track's live pass/nudge isn't written onto the new one
        SelectedTrack = track;
        _mapService.SetActiveTrack(track);

        CurrentABCreationMode = ABCreationMode.None;
        return track;
    }

    /// <summary>Reverse a track's direction (Swap A/B). For the active track the pass
    /// number and nudge flip too so the guidance line stays where it physically is.</summary>
    private void SwapTrackAB(Track track)
    {
        if (track.Points.Count < 2 || HasUnsavedChange(track)) return;

        // Reverse the direction: points in reverse order AND each heading turned 180°.
        // Guidance reads the travel direction from ptA.Heading but the cross-track sign
        // and goal-point direction from the ptA→ptB geometry, so reversing only the
        // points left them disagreeing (#104).
        var reversed = new List<Vec3>(track.Points.Count);
        for (int i = track.Points.Count - 1; i >= 0; i--)
        {
            var p = track.Points[i];
            reversed.Add(new Vec3(p.Easting, p.Northing, (p.Heading + Math.PI) % (2 * Math.PI)));
        }
        (track.Points, track.Placed) = (reversed, track.Placed?.Swapped());

        // "Right of the line" flips with the direction, so mirror the pass number and
        // nudge to keep the guidance line where it physically is (an engaged tractor on
        // pass 3 right must not jump to pass 3 left). Pass n is (n + ½) widths out
        // (PassGeometry), so its mirror is pass -n - 1; on a boundary-follow track, -n.
        // The pair goes to the pipeline with the re-pushed track (SetActiveTrack); the cycle's next snapshot
        // mirrors it. Seeded from State.Guidance only when it is this track's: else the sync reads the swapped NudgeDistance.
        int mirror = track.NoPassOffset ? 0 : -1;
        double width = TrackPassPosition.IsKeptWidth(track.PassWidth) ? track.PassWidth : ConfigStore.ActualToolWidth - ConfigStore.Tool.Overlap;
        bool isActive = track == SelectedTrack;
        if (isActive && ReferenceEquals(State.Guidance.ActiveTrack, track))
        {
            _pendingInitialPathsAway = -State.Guidance.HowManyPathsAway + mirror;
            _pendingInitialNudgeOffset = -State.Guidance.NudgeOffset;
        }
        // the pair as stored (pass, nudge) in its width, the nudge kept beside the number too (TrackPassPosition.Mirror)
        (track.NudgeDistance, track.PassWidth, track.Nudge) = TrackPassPosition.Mirror(track, mirror, width);
        track.Zone = track.Zone?.Mirrored(); // its zone's left and right change places with A and B (fork only)

        // The mirror still holds the pre-swap pair until that snapshot lands, so the save
        // keeps the NudgeDistance just set rather than recomputing it from the mirror.
        if (isActive) OnSelectedTrackGeometryChanged(refreshNudgeFromGuidance: false);
        else SaveTracksToFile(); // not guiding on it → nothing live to keep in place
        StatusMessage = $"Swapped A/B points for {track.Name}";
    }

    /// <summary>Tracks manager Swap A/B (web, #109): acts on the highlighted track, like
    /// AgOpenGPS, not necessarily the active one.</summary>
    public void SwapTrackABAt(int index)
    {
        if (index < 0 || index >= SavedTracks.Count)
        {
            ReportFailure("No track selected");
            return;
        }
        SwapTrackAB(SavedTracks[index]);
    }

    private void OnSelectedTrackGeometryChanged(bool refreshNudgeFromGuidance = true)
    {
        SyncGuidanceStateToPipeline();
        _mapService.SetActiveTrack(SelectedTrack);
        SaveTracksToFile(refreshNudgeFromGuidance);
    }

    /// <summary>
    /// Extend (+) or trim (−) the selected track at its A (first point) or B (last point)
    /// end, then persist. Closed loops, contours and recorded paths have no free ends.
    /// </summary>
    private void MoveSelectedTrackEnd(bool atStart, double meters)
    {
        var track = SelectedTrack;
        if (track == null)
        {
            ReportFailure("No track selected");
            return;
        }
        if (track.IsClosed || track.IsContour || track.IsRecordedPath)
        {
            ReportFailure("This track has no ends to adjust");
            return;
        }
        if (HasUnsavedChange(track)) return;
        var moved = Models.Guidance.CurveProcessing.MoveTrackEnd(track.Points, atStart, meters);
        if (moved == null)
        {
            StatusMessage = "Track is too short to shorten further";
            return;
        }
        track.Points = moved;
        OnSelectedTrackGeometryChanged();

        StatusMessage = $"{(meters > 0 ? "Extended" : "Shortened")} '{track.Name}' at {(atStart ? "A" : "B")} by {Math.Abs(meters):F0} m";
    }

    /// <summary>
    /// Nudge the current guidance line by a distance in meters.
    /// Positive = right, Negative = left (unadjusted — the cycle applies
    /// the heading-same-way sign flip).
    /// Phase D D5: posts an intent; the cycle drains and mutates
    /// _guidanceWorking.NudgeOffset on its own thread.
    /// </summary>
    private void NudgeTrack(double distanceMeters)
    {
        if (SelectedTrack == null)
        {
            ReportFailure("No track selected");
            return;
        }

        _intents.RequestGuidanceNudge(distanceMeters);
        StatusMessage = $"Nudged {(distanceMeters > 0 ? "right" : "left")} {Math.Abs(distanceMeters * 100):F1}cm";
    }

    /// <summary>
    /// Zone button (#111), as AgOpenGPS btnZoneX_Click: cycle the zone's last section
    /// Off → Auto → On and give every section in the zone that state. Zone z covers
    /// sections ZoneRanges[z-1]..ZoneRanges[z]-1 (zone 1 starts at 0).
    /// </summary>
    public void ToggleZone(int zone)
    {
        if (!IsFieldOpen) return; // as ToggleManualModeCommand
        var tool = ConfigStore.Tool;
        int zones = Math.Clamp(tool.Zones, 1, 8);
        if (zone < 1 || zone > zones) return;
        var ranges = tool.ZoneRanges;
        int start = zone == 1 ? 0 : ranges[zone - 1];
        int end = Math.Min(ranges[zone], _sectionControlService.NumSections);
        if (end <= start) return;

        var next = _sectionControlService.SectionStates[end - 1].ButtonState switch
        {
            SectionButtonState.Off => SectionButtonState.Auto,
            SectionButtonState.Auto => SectionButtonState.On,
            _ => SectionButtonState.Off,
        };
        for (int i = start; i < end; i++)
            _sectionControlService.SetSectionState(i, next);
        _audioService.Play(next == SectionButtonState.Off
            ? Services.Interfaces.SoundEffect.SectionOff
            : Services.Interfaces.SoundEffect.SectionOn);
        StatusMessage = $"Zone {zone}: {next}";
    }
}
