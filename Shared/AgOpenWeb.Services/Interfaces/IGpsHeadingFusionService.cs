// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models.GPS;

namespace AgOpenWeb.Services.Interfaces;

/// <summary>
/// Produces a final vehicle heading from a raw GPS-sentence heading by
/// applying dual-antenna offset, fix-to-fix smoothing at low speed, and
/// (when available) IMU fusion.
///
/// Called by the cycle worker once per tick, after parsing and before
/// guidance. Holds fix-to-fix state between calls; <see cref="Reset"/>
/// clears that state on field close or connection drop.
/// </summary>
public interface IGpsHeadingFusionService
{
    /// <summary>
    /// Compute the final heading given the raw GPS sentence heading, the
    /// IMU heading (when valid), and the current fix's position and speed.
    /// </summary>
    /// <param name="gpsHeading">Raw heading from the NMEA sentence, degrees 0–360.
    /// For PANDA this is seeded from the IMU; for PAOGI it's the dual-antenna heading.
    /// Used as the dual heading only when <paramref name="hasDualHeading"/> is true.</param>
    /// <param name="imuHeading">IMU heading in degrees 0–360. Only meaningful
    /// when <paramref name="imuValid"/> is true (PANDA + IMU present).</param>
    /// <param name="imuValid">True when the IMU block in the latest sentence
    /// is valid. False for PAOGI or PANDA with the 65535 sentinel.</param>
    /// <param name="speedMs">Current speed, m/s.</param>
    /// <param name="easting">Current easting, meters, local frame.</param>
    /// <param name="northing">Current northing, meters, local frame.</param>
    /// <param name="hasDualHeading">True when <paramref name="gpsHeading"/> is a
    /// dual-antenna heading ($PAOGI, simulator). With Dual GPS on and this false
    /// ($PANDA), the single-antenna path is used instead (#157).</param>
    /// <returns>Final heading in degrees, normalized to 0–360.</returns>
    double FuseHeading(double gpsHeading, double imuHeading, bool imuValid,
                       double speedMs, double easting, double northing,
                       bool hasDualHeading);

    /// <summary>Last fix-to-fix GPS heading, degrees (heading chart).</summary>
    double GpsHeadingDeg { get; }

    /// <summary>IMU heading plus the fusion offset, degrees; NaN with no IMU (heading chart).</summary>
    double ImuCorrectedDeg { get; }

    /// <summary>True while the vehicle is detected as reversing (#125). The returned
    /// heading is flipped so it still points the way the vehicle faces.</summary>
    bool IsReverse { get; }

    /// <summary>How many sideways position jumps the fix-to-fix heading was kept across (the
    /// receiver changed its solution); the pipeline says so on the status line.</summary>
    int JumpCount { get; }

    /// <summary>The size of the last such jump, m.</summary>
    double LastJumpM { get; }

    /// <summary>True while a single antenna with no IMU can't yet tell whether the
    /// vehicle changed direction (AgOpenGPS isChangingDirection).</summary>
    bool IsChangingDirection { get; }

    /// <summary>True while Dual GPS is on but the latest fix had no dual-antenna
    /// heading ($PANDA), so the single-antenna heading is used (#157).</summary>
    bool IsDualHeadingMissing { get; }

    /// <summary>How far the dual heading (with its offset) was from the direction the antenna
    /// moved at the last check, degrees 0–90 (reversing reads as along it); NaN until
    /// measured, and while the heading doesn't come from the dual antenna.</summary>
    double DualHeadingOffTravelDeg { get; }

    /// <summary>True while the dual heading runs across the direction of travel: its offset
    /// doesn't match how the antennas are mounted, and AutoSteer won't steer with it.</summary>
    bool IsDualHeadingOffTravel { get; }

    /// <summary>True when the missing dual heading should be shown to the operator
    /// (#313): the receiver has a position, and the heading was lost or hasn't come
    /// within a short grace period. Not while the receiver is still starting up.</summary>
    bool IsDualHeadingWarning { get; }

    /// <summary>Update <see cref="IsDualHeadingWarning"/> for the fix just passed to
    /// <see cref="FuseHeading"/>; <paramref name="fixQuality"/> is the GGA quality
    /// (0 = no position).</summary>
    void UpdateDualHeadingWarning(int fixQuality);

    /// <summary>
    /// Discard fix-to-fix history. Call on field close or GPS reconnect.
    /// </summary>
    void Reset();

    /// <summary>
    /// Learn the direction again from the next forward travel (AgOpenGPS "Reset
    /// Direction"): forgets the first heading and the reverse state. Ignored while the
    /// heading comes from the dual antenna. Takes effect on the next fix.
    /// </summary>
    void ResetDirection();

    /// <summary>How the way the vehicle faces was learned (fork only): <see cref="HeadingKnownBy.None"/> until there is
    /// a heading. With one antenna the first metres are taken as forwards unless the heading kept where the vehicle was
    /// parked (<see cref="OfferParkedHeading"/>) or a bend (<see cref="TurnRound"/>, <see cref="BendAgreed"/>) says.</summary>
    HeadingKnownBy KnownBy => HeadingKnownBy.None;

    /// <summary>
    /// The vehicle stands where it was last parked, and faced <paramref name="headingDeg"/> then (fork only): the next
    /// fix takes it as the first heading, so forwards and reverse are known from the first metre. Taken only while no
    /// heading has been learned, or with <paramref name="again"/> also over one that has (the receiver or the IMU
    /// started again while the vehicle stood: an IMU's heading starts from a new zero), and never at a fix that has
    /// the antennas' heading (with Dual GPS on and that heading missing it is taken, as with one antenna). For
    /// the next fix only; on the GPS cycle's thread, before <see cref="FuseHeading"/>.
    /// </summary>
    void OfferParkedHeading(double headingDeg, bool again = false) { }

    /// <summary>The last fix took the heading offered by <see cref="OfferParkedHeading"/> (fork only).</summary>
    bool TookParkedHeading => false;

    /// <summary>
    /// The first metres taken as forwards were forwards (fork only): the vehicle has since driven further and faster
    /// than one backs up, so <see cref="KnownBy"/> goes from <see cref="HeadingKnownBy.FirstMove"/> to
    /// <see cref="HeadingKnownBy.Travel"/>. Nothing changes while it reads as reversing. On the GPS cycle's thread.
    /// </summary>
    void ConfirmFirstMove() { }

    /// <summary>
    /// The vehicle goes the other way than the heading took it to (fork only): a bend said so
    /// (<see cref="HeadingKnownBy.Bend"/>), or it drove further and faster than one backs up while read as reversing
    /// (<see cref="HeadingKnownBy.Travel"/>). The heading is turned round, with the reverse state and the IMU's offset,
    /// from the next fix, and <see cref="KnownBy"/> is <paramref name="by"/>. False, nothing changed, with reverse
    /// detection off, while the heading is the dual antenna's (the last fix had it), or with none yet. On the GPS
    /// cycle's thread, after <see cref="FuseHeading"/>.
    /// </summary>
    bool TurnRound(HeadingKnownBy by = HeadingKnownBy.Bend) => false;

    /// <summary>
    /// Another position source (the simulator switched on or off; fork only): what was learned of the way the vehicle
    /// faces was the other source's, so the first heading is learned again, as at a start, and no position jump is
    /// told for the step between the two. Nothing when the last fix's heading was the dual antenna's
    /// (<see cref="AnotherSource"/> covers that). On the GPS cycle's thread, before <see cref="FuseHeading"/>.
    /// </summary>
    void StartAgain() { }

    /// <summary>
    /// The next fix comes from another position source than the last one (the simulator switched on or off; fork
    /// only): with Dual GPS on, a fix with no antennas' heading does not go on from the heading the other source's
    /// antennas gave (the simulator always gives one), it starts from nothing, as before. Told by the cycle's pose
    /// step whatever the Fork Extras say. On the GPS cycle's thread, before <see cref="FuseHeading"/>.
    /// </summary>
    void AnotherSource() { }

    /// <summary>A bend agreed with the way the heading took the vehicle to go (fork only): <see cref="KnownBy"/> is
    /// <see cref="HeadingKnownBy.Bend"/> from now on. On the GPS cycle's thread.</summary>
    void BendAgreed() { }
}
