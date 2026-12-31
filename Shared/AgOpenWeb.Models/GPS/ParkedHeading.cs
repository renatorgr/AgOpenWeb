// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;

namespace AgOpenWeb.Models.GPS;

/// <summary>
/// How the way the vehicle faces was learned (fork only). With one antenna the heading comes from the way the antenna
/// moves, which is the way the vehicle faces only going forwards: something has to say which way it went.
/// </summary>
public enum HeadingKnownBy : byte
{
    /// <summary>No heading yet.</summary>
    None = 0,
    /// <summary>The first metres driven were taken as forwards, as AgOpenGPS does: right only when they were.</summary>
    FirstMove = 1,
    /// <summary>The heading kept where the vehicle stood when it was last parked, it standing on that spot again.</summary>
    Parked = 2,
    /// <summary>The vehicle has driven further and faster than one backs up (<see cref="ForwardTravel"/>): read as going
    /// forwards all that way, the first metres taken as forwards were forwards; read as reversing all that way, the
    /// heading was the wrong way round and was turned round.</summary>
    Travel = 3,
    /// <summary>Reset Direction: the operator tapped the vehicle and drove forwards.</summary>
    Operator = 4,
    /// <summary>The dual antenna's heading, which knows the way the vehicle faces.</summary>
    Dual = 5,
    /// <summary>A bend: the side the wheels were turned to and the way the vehicle turned agreed with the heading, or
    /// put it right (<see cref="BendDirection"/>).</summary>
    Bend = 6,
}

/// <summary>
/// Travel that can only be forwards (fork only): nobody backs up <see cref="DistanceM"/> without a stop at over
/// <see cref="MinSpeedKmh"/>. One count for the fixes the heading reads as going forwards (a first move taken as forwards
/// was forwards) and one for those it reads as reversing (the heading is the wrong way round). For a rig with no wheel
/// angle heard, where no bend can say (<see cref="BendDirection"/>), and as a net under the bend. Pure; fed once a fix
/// on the GPS cycle's thread.
/// </summary>
public sealed class ForwardTravel
{
    /// <summary>The way driven without slowing under <see cref="MinSpeedKmh"/> that shows it, metres.</summary>
    public const double DistanceM = 100;

    /// <summary>Slower than this the count starts again, km/h.</summary>
    public const double MinSpeedKmh = 7;

    /// <summary>A step between two fixes longer than this is a jump, not travel, metres: the count starts again.</summary>
    public const double MaxStepM = 5;

    private bool _has;
    private double _e, _n, _driven;

    /// <summary>One fix: the antenna's place (metres in the local plane), the speed (km/h, any sign) and whether the
    /// fix <paramref name="counts"/> (the heading reads the way this count is for). True once <see cref="DistanceM"/>
    /// were driven at speed with every fix counting; the count then starts again.</summary>
    public bool Add(double easting, double northing, double speedKmh, bool counts)
    {
        if (!counts || !(Math.Abs(speedKmh) >= MinSpeedKmh) || !double.IsFinite(easting) || !double.IsFinite(northing))
        {
            Clear();
            return false;
        }
        if (_has)
        {
            double de = easting - _e, dn = northing - _n;
            double step = Math.Sqrt(de * de + dn * dn);
            if (!(step <= MaxStepM)) _driven = 0;
            else _driven += step;
        }
        _e = easting; _n = northing; _has = true;
        if (_driven < DistanceM) return false;
        Clear();
        return true;
    }

    /// <summary>Start the count again.</summary>
    public void Clear()
    {
        _has = false;
        _driven = 0;
    }
}

/// <summary>
/// Where the vehicle stood when it was last parked and the way it faced (fork only), kept in the data folder
/// (<c>ParkedHeading.json</c>) so the next start on the same spot knows forwards from reverse from the first metre. The
/// heading of an IMU can't be kept: a BNO085 (game rotation vector) and a TM171 (magnetometer off) start from a new zero
/// at every power-up. The place and the true heading can. Pure: the rule only; the service keeps the file.
/// </summary>
/// <param name="Latitude">Where the receiver's antenna stood, degrees.</param>
/// <param name="Longitude">Where the receiver's antenna stood, degrees.</param>
/// <param name="HeadingDeg">The way the vehicle faced, degrees clockwise from north (0 to 360).</param>
/// <param name="KnownBy">How that heading was known when it was kept: only a <see cref="Trusted"/> one is used.</param>
/// <param name="FixQuality">The receiver's fix quality then (4 RTK fixed, 5 RTK float).</param>
/// <param name="SavedUtc">When it was kept.</param>
public sealed record ParkedHeading(double Latitude, double Longitude, double HeadingDeg, HeadingKnownBy KnownBy,
    int FixQuality, DateTime SavedUtc)
{
    /// <summary>The vehicle profile it was kept with: one tablet goes from tractor to tractor, and another one parked on
    /// the same spot may face the other way. "" when not known (a file from before it was kept): taken as this one.</summary>
    public string Vehicle { get; init; } = "";

    /// <summary>Whether it is this vehicle profile's.</summary>
    public bool IsOf(string? vehicle) => Vehicle.Length == 0 || string.Equals(Vehicle, vehicle, StringComparison.OrdinalIgnoreCase);

    /// <summary>The same spot with RTK fixed now and when it was kept, metres. A tractor can't turn round in
    /// less than its own length or so: standing within this of where it was parked, it faces the way it faced then
    /// unless it was driven away with the app off and parked back on the spot the other way round (the first bend
    /// puts that right, or Reset Direction).</summary>
    public const double SameSpotRtkM = 1.0;

    /// <summary>The same spot when either fix was not RTK fixed, metres: a receiver on its own wanders a metre or two
    /// between one day and the next, corrections take a while to come after the power-up, and RTK float just after it
    /// can still be a metre or two out.</summary>
    public const double SameSpotM = 3.0;

    /// <summary>A heading worth using at the next start: one the operator or a dual antenna gave, one kept from the
    /// start before, or a first move shown to be forwards by a bend or by the travel since. A first move only taken as
    /// forwards is not (it may have been a reverse out of the shed).</summary>
    public bool Trusted => IsTrusted(KnownBy);

    /// <summary>Whether a heading known this way is worth using at the next start (<see cref="Trusted"/>).</summary>
    public static bool IsTrusted(HeadingKnownBy by) =>
        by is HeadingKnownBy.Parked or HeadingKnownBy.Travel or HeadingKnownBy.Bend or HeadingKnownBy.Operator
            or HeadingKnownBy.Dual;

    /// <summary>A place on the earth and a heading that are numbers: what the file gave can be used.</summary>
    public bool IsUsable =>
        double.IsFinite(Latitude) && Math.Abs(Latitude) <= 90 && double.IsFinite(Longitude) && Math.Abs(Longitude) <= 180
        && double.IsFinite(HeadingDeg) && !(Latitude == 0 && Longitude == 0);

    /// <summary>RTK fixed (GGA quality 4). Float (5) is not: just after the power-up it has not settled yet.</summary>
    public static bool IsRtkFixed(int fixQuality) => fixQuality == 4;

    /// <summary>How near is the same spot, metres, with the receiver's fix quality now (<see cref="SameSpotRtkM"/>,
    /// <see cref="SameSpotM"/>).</summary>
    public double SameSpotWithinM(int fixQualityNow) =>
        IsRtkFixed(FixQuality) && IsRtkFixed(fixQualityNow) ? SameSpotRtkM : SameSpotM;

    /// <summary>How far a place is from where the antenna stood, metres (flat over a few kilometres; across ±180°
    /// of longitude too). No number for a place that is none.</summary>
    public double DistanceM(double latitude, double longitude) => Metres(Latitude, Longitude, latitude, longitude);

    /// <summary>The distance between two places, metres (flat over a few kilometres; across ±180° of longitude too).
    /// No number when a place is none.</summary>
    public static double Metres(double latitude1, double longitude1, double latitude2, double longitude2)
    {
        if (!double.IsFinite(latitude1) || !double.IsFinite(longitude1) || !double.IsFinite(latitude2)
            || !double.IsFinite(longitude2)) return double.NaN;
        const double R = 6_371_008.8; // mean earth radius, m
        double dLat = (latitude2 - latitude1) * Math.PI / 180;
        double dLon = (longitude2 - longitude1) % 360;
        if (dLon > 180) dLon -= 360;
        else if (dLon < -180) dLon += 360;
        dLon *= Math.PI / 180 * Math.Cos((latitude1 + latitude2) / 2 * Math.PI / 180);
        return R * Math.Sqrt(dLat * dLat + dLon * dLon);
    }

    /// <summary>The heading brought into 0 to 360 degrees.</summary>
    public static double Normalize(double headingDeg)
    {
        double h = headingDeg % 360;
        return h < 0 ? h + 360 : h;
    }
}
