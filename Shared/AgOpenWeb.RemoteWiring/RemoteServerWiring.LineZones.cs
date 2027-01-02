// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.Track;
using Microsoft.Extensions.Logging;

namespace AgOpenWeb.RemoteWiring;

// Fork only: a line's zone (Fork Extras › A zone for each line, TrackZone). The zone is the line's own data, kept in
// field.geojson with it; the view model only saves the field's lines. Host loop, as every command.
public static partial class RemoteServerWiring
{
    /// <summary><c>track.zone|index,left,right,past</c> sets the zone of the line at <paramref name="arg"/>'s index: so
    /// many passes left and right of A to B, counted in the pass width in use now (the zone keeps that width, so another
    /// implement's passes fill the same ground), and so many metres past the line's ends. <c>track.zone|index,off</c>
    /// takes it away. A line that can't have one (a closed lap, a water pivot, a line of no points) or a zone that does
    /// not read is refused, and the line keeps the zone it had.</summary>
    internal static void ApplyTrackZone(AgOpenWeb.ViewModels.MainViewModel vm, ConfigurationStore store, string arg,
        ILogger? log = null)
    {
        int comma = arg.IndexOf(',');
        if (comma <= 0 || !int.TryParse(arg[..comma], NumberStyles.Integer, CultureInfo.InvariantCulture, out int index)
            || index < 0 || index >= vm.SavedTracks.Count)
            return;
        var track = vm.SavedTracks[index];
        double width = store.ActualToolWidth - store.Tool.Overlap;
        if (!double.IsFinite(width) || width < 0.1) width = 1.0;
        bool reads = TrackZone.TryParse(arg[(comma + 1)..], width, out var zone);
        if (!TrackZone.CanHave(track) && !(reads && zone == null)) // one a file gave it can be taken away all the same
        {
            vm.ReportFailure($"'{track.Name}' can't have a zone: " + (TrackZone.IsOpenLine(track)
                ? "its points are all in one place" : "only an open line or curve can"));
            return;
        }
        if (!reads)
        {
            vm.ReportFailure("That zone can't be used: 0 to 200 passes each side, at least one in all, 0 to 1000 m past the ends");
            return;
        }
        if (Equals(track.Zone, zone)) return;
        track.Zone = zone;
        log?.LogInformation(zone == null
            ? $"[Tracks] Zone of '{track.Name}' taken away"
            : string.Create(CultureInfo.InvariantCulture,
                $"[Tracks] Zone of '{track.Name}': {zone.PassesLeft} passes left, {zone.PassesRight} right ({zone.PassWidthM:0.###} m each), {zone.PastEndsM:0.#} m past the ends"));
        vm.SaveTracksToFile();
    }
}
