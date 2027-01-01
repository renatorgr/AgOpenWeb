// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
using AgOpenWeb.Services.Storage;

namespace AgOpenWeb.Services.Profile;

/// <summary>Which kind of profile a <see cref="ProfileFileProbe"/> describes.</summary>
public enum ProfileKind
{
    Vehicle,
    Tool,
    /// <summary>The vehicle's AutoSteer settings, in a file of their own beside its profile.</summary>
    AutoSteer,
}

/// <summary>How one read of a profile's file went: what came of it, when the copy it was read from was saved, and
/// whether another program held the file itself (it is then left as it is, newer than what was read).</summary>
public readonly record struct ProfileFileRead(LoadOutcome Outcome, DateTime? BackupTimestamp, bool Held);

/// <summary>
/// Corruption status of a single profile file, established by a read-only
/// probe (no store mutation, no quarantine) so the UI can decide whether to
/// prompt before loading.
/// </summary>
public sealed record ProfileFileProbe
{
    public required ProfileKind Kind { get; init; }

    /// <summary>Human-readable label for the prompt, e.g. <c>vehicle 'JohnDeere'</c>.</summary>
    public required string Label { get; init; }

    /// <summary>The profile asked for: a tool that did not load leaves the one before it in use, so the name in use is
    /// another's.</summary>
    public string? Name { get; init; }

    public required LoadOutcome Outcome { get; init; }

    /// <summary>Last-write time of the recoverable backup, when <see cref="Outcome"/> is <see cref="LoadOutcome.RecoveredFromBackup"/>.</summary>
    public DateTime? BackupTimestamp { get; init; }

    /// <summary>Another program held the file: nothing is written over it (<see cref="LoadResult{T}.Held"/>).</summary>
    public bool Held { get; init; }
}

/// <summary>
/// Aggregate corruption status for a vehicle+tool pair (the files behind one
/// <see cref="Interfaces.IConfigurationService.LoadProfiles"/> call).
/// </summary>
public sealed class ProfileLoadProbe
{
    public IReadOnlyList<ProfileFileProbe> Files { get; init; } = Array.Empty<ProfileFileProbe>();

    /// <summary>At least one file was damaged but recoverable from its backup.</summary>
    public bool AnyRecovered => Files.Any(f => f.Outcome == LoadOutcome.RecoveredFromBackup);

    /// <summary>At least one file was damaged with no usable backup.</summary>
    public bool AnyUnrecoverable => Files.Any(f => f.Outcome == LoadOutcome.CorruptNoBackup);

    /// <summary>At least one file another program holds.</summary>
    public bool AnyHeld => Files.Any(f => f.Held);

    /// <summary>What to tell the operator of the files another program held, or null: they are not damaged.</summary>
    public string? HeldText => !AnyHeld ? null
        : "Another program had these files open, so they were not read. They are left as they are. Before you steer, load the "
          + "profile again in Vehicle & Tool:\n\n" + string.Join("\n", Files.Where(f => f.Held).Select(f => $"• The {f.Label} (in use: "
          + (f.Outcome != LoadOutcome.RecoveredFromBackup ? "not its settings)" // the defaults, or an older combined profile's
              : f.BackupTimestamp is { } when ? $"an older copy, saved {when:g})" : "an older copy)")));

    /// <summary>Whether the caller should surface a recovery prompt before/after loading.</summary>
    public bool NeedsPrompt => AnyRecovered || AnyUnrecoverable;

    /// <summary>Only the damaged files (the ones worth mentioning in a prompt).</summary>
    public IEnumerable<ProfileFileProbe> Damaged =>
        Files.Where(f => f.Outcome is LoadOutcome.RecoveredFromBackup or LoadOutcome.CorruptNoBackup);
}

/// <summary>
/// A save that left a profile's file as it is, with something changed in the settings used in its place: another
/// program held the file as the profile was loaded, so it is whole and newer than they are. Loading it again reads it.
/// </summary>
public sealed class ProfileNotReadException(IReadOnlyList<ProfileKind> files) : System.IO.IOException(
    $"another program had the file open as it was loaded ({string.Join(", ", files)}): load the profile again")
{
    public IReadOnlyList<ProfileKind> Files { get; } = files;
}
