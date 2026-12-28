// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace AgOpenWeb.Models.Job;

/// <summary>
/// The record of a plant-protection treatment applied in a job (fork only; <c>TreatmentRecordService</c>): what the
/// operator types (the crop, what it is against, the products with their registration and dose, the water planned, who
/// applied it and with what) beside what the app measured (the ground sprayed and the litres the sprayer's module
/// counted, from the job's report). A professional user keeps such a record of every application (in Portugal, Lei
/// n.º 26/2013); a tester's was on paper. Kept in the job's job.json as <c>treatment</c>. What Implementing Regulation
/// (EU) 2023/564 asks of a treatment of surfaces, and Portugal's DGAV model with it, is all here: the start time, the
/// crop's EPPO code and BBCH stage, where (the parcel numbers, and a point inside the field's boundary the app works
/// out), and each product's rate per hectare in L or kg (<see cref="RateOf"/>).
/// </summary>
/// <param name="Date">The day it was applied (local); none: the job's start.</param>
/// <param name="Crop">The crop treated.</param>
/// <param name="Target">What it is against (pest, disease, weed) or what for.</param>
/// <param name="Products">The products in the tank (<see cref="MaxProducts"/> at most).</param>
/// <param name="WaterLha">The spray volume planned, L/ha (null: not given).</param>
/// <param name="AreaHa">The ground treated, typed in by the operator (null: as the job's map measured it).</param>
/// <param name="Litres">The spray used, typed in by the operator (null: as the sprayer's module counted it).</param>
/// <param name="Applicator">Who applied it.</param>
/// <param name="ApplicatorLicence">Their applicator's card number.</param>
/// <param name="Equipment">The sprayer it was applied with.</param>
/// <param name="Notes">Anything else (the weather, the wind).</param>
/// <param name="Holder">The farm or company whose record it is (the DGAV model's producer).</param>
/// <param name="StartTime">The time it started, "HH:mm" local ("": not given; a save on the job's day gives the job's
/// start).</param>
/// <param name="CropEppo">The crop's EPPO code (OLVEU for olives), upper case ("": not given).</param>
/// <param name="Bbch">The crop's stage on the BBCH scale, two or three digits or a range (61-65; "": not given).</param>
/// <param name="Parcels">The parcel numbers of the area aid application (in Portugal iSIP's parcelário), as typed.</param>
/// <param name="Latitude">A point inside the field's boundary, WGS84 degrees: put in by the app when it saves (from the
/// field's boundary, <see cref="Base.InteriorPoint"/>), never taken from a screen; null with no boundary.</param>
/// <param name="Longitude">That point's longitude.</param>
public sealed record TreatmentRecord(
    DateTime? Date,
    string Crop,
    string Target,
    IReadOnlyList<TreatmentProduct> Products,
    double? WaterLha,
    double? AreaHa,
    double? Litres,
    string Applicator,
    string ApplicatorLicence,
    string Equipment,
    string Notes,
    string Holder = "",
    string StartTime = "",
    string CropEppo = "",
    string Bbch = "",
    string Parcels = "",
    double? Latitude = null,
    double? Longitude = null)
{
    /// <summary>The most products in one record.</summary>
    public const int MaxProducts = 6;

    /// <summary>The longest name kept, characters.</summary>
    public const int MaxText = 80;

    /// <summary>The longest notes kept, characters.</summary>
    public const int MaxNotes = 500;

    /// <summary>The largest dose, volume or area taken (a number typed wrong is left out).</summary>
    public const double MaxNumber = 100_000;

    /// <summary>The units a dose is given in: per hectare, or per hectolitre of spray.</summary>
    public static readonly IReadOnlyList<string> DoseUnits = new[] { "L/ha", "kg/ha", "mL/ha", "g/ha", "mL/hL", "g/hL" };

    /// <summary>The longest parcel numbers kept, characters.</summary>
    public const int MaxParcels = 200;

    /// <summary>The type of use (Regulation (EU) 2023/564's annex: surfaces, closed spaces, seeds): a job sprays a field.</summary>
    public const string UseType = "surfaces";

    private static readonly Regex TimeRule = new(@"^([01][0-9]|2[0-3]):[0-5][0-9]$", RegexOptions.CultureInvariant);
    private static readonly Regex EppoRule = new(@"^[0-9A-Z]{5,6}$", RegexOptions.CultureInvariant);
    private static readonly Regex BbchRule = new(@"^[0-9]{2,3}(-[0-9]{2,3})?$", RegexOptions.CultureInvariant);

    /// <summary>A start time as kept: "HH:mm" (a single-digit hour is given its 0), else "".</summary>
    public static string CleanTime(string? s)
    {
        s = (s ?? "").Trim();
        if (s.Length == 4 && s[1] == ':') s = "0" + s;
        return TimeRule.IsMatch(s) ? s : "";
    }

    /// <summary>An EPPO code as kept: upper case, 5 or 6 letters or digits, else "".</summary>
    public static string CleanEppo(string? s)
    {
        s = (s ?? "").Trim().ToUpperInvariant();
        return EppoRule.IsMatch(s) ? s : "";
    }

    /// <summary>A BBCH stage as kept: two or three digits, or a range of them, else "".</summary>
    public static string CleanBbch(string? s)
    {
        s = (s ?? "").Replace(" ", "").Trim();
        return BbchRule.IsMatch(s) ? s : "";
    }

    /// <summary>This record held to the limits (lengths, the products, finite numbers, the units known): what a screen
    /// sent is never kept as it came. Null when it holds nothing at all.</summary>
    public TreatmentRecord? Cleaned()
    {
        static string T(string? s, int max)
        {
            s = (s ?? "").Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ').Trim();
            return s.Length > max ? s[..max] : s;
        }
        var products = (Products ?? Array.Empty<TreatmentProduct>())
            .Where(p => p != null)
            .Select(p => new TreatmentProduct(T(p.Name, MaxText), T(p.Registration, MaxText), T(p.ActiveSubstance, MaxText),
                Number(p.Dose, zeroOk: true), DoseUnits.Contains(p.DoseUnit) ? p.DoseUnit : DoseUnits[0],
                p.SafetyDays is >= 0 and <= 1000 ? p.SafetyDays : null, T(p.Seller, MaxText), T(p.SellerLicence, MaxText)))
            .Where(p => p.Name.Length > 0)
            .Take(MaxProducts)
            .ToArray();
        bool placed = Latitude is { } lat && Longitude is { } lon && double.IsFinite(lat) && double.IsFinite(lon)
            && Math.Abs(lat) <= 90 && Math.Abs(lon) <= 180;
        var r = new TreatmentRecord(Date is { } day ? DateTime.SpecifyKind(day.Date, DateTimeKind.Unspecified) : null, T(Crop, MaxText), T(Target, MaxText), products,
            Number(WaterLha, zeroOk: false), Number(AreaHa, zeroOk: false), Number(Litres, zeroOk: true),
            T(Applicator, MaxText), T(ApplicatorLicence, MaxText), T(Equipment, MaxText), T(Notes, MaxNotes),
            T(Holder, MaxText), CleanTime(StartTime), CleanEppo(CropEppo), CleanBbch(Bbch), T(Parcels, MaxParcels),
            placed ? Latitude : null, placed ? Longitude : null);
        bool empty = products.Length == 0 && r.Crop.Length == 0 && r.Target.Length == 0 && r.Applicator.Length == 0
            && r.Notes.Length == 0;
        return empty ? null : r;
    }

    private static double? Number(double? v, bool zeroOk) =>
        v is { } x && double.IsFinite(x) && (zeroOk ? x >= 0 : x > 0) && x <= MaxNumber ? x : null;

    /// <summary>How much of a product was used, in L or kg (<see cref="QuantityUnitOf"/>): its dose times the ground
    /// sprayed (a dose per hectare) or times the spray's litres (a dose per hectolitre), mL and g taken as thousandths;
    /// null when it can't be told (no dose, or no area or litres known).</summary>
    public static double? QuantityOf(TreatmentProduct p, double sprayedHa, double sprayLitres)
    {
        if (p.Dose is not { } dose) return null;
        double q = p.DoseUnit switch
        {
            "L/ha" or "kg/ha" or "mL/ha" or "g/ha" => dose * sprayedHa,
            "mL/hL" or "g/hL" => dose * sprayLitres / 100,
            _ => double.NaN,
        } * Thousandths(p.DoseUnit);
        return double.IsFinite(q) && q >= 0 ? q : null;
    }

    /// <summary>A product's rate per hectare in L/ha or kg/ha (<see cref="RateUnitOf"/>), as the regulation asks for a
    /// treatment of surfaces: a dose per hectare as it is (mL and g taken as thousandths), a dose per hectolitre times
    /// the spray per hectare (<paramref name="sprayLitresPerHa"/>: the one applied, else the one planned); null when it
    /// can't be told.</summary>
    public static double? RateOf(TreatmentProduct p, double sprayLitresPerHa)
    {
        if (p.Dose is not { } dose) return null;
        double r = p.DoseUnit switch
        {
            "L/ha" or "kg/ha" or "mL/ha" or "g/ha" => dose,
            "mL/hL" or "g/hL" => dose * sprayLitresPerHa / 100,
            _ => double.NaN,
        } * Thousandths(p.DoseUnit);
        return double.IsFinite(r) && r >= 0 ? r : null;
    }

    private static double Thousandths(string doseUnit) => doseUnit.StartsWith("mL", StringComparison.Ordinal)
        || doseUnit.StartsWith("g/", StringComparison.Ordinal) ? 0.001 : 1;

    /// <summary>The quantity unit of a dose unit, L or kg: "mL/hL" gives "L", "g/ha" gives "kg".</summary>
    public static string QuantityUnitOf(string doseUnit) =>
        doseUnit.StartsWith("kg", StringComparison.Ordinal) || doseUnit.StartsWith("g/", StringComparison.Ordinal) ? "kg" : "L";

    /// <summary>The rate unit of a dose unit, L/ha or kg/ha.</summary>
    public static string RateUnitOf(string doseUnit) => QuantityUnitOf(doseUnit) + "/ha";
}

/// <summary>One product in the tank: its name, its registration (in Portugal the APV number), its active substance, the
/// dose (null: not given) and its unit (<see cref="TreatmentRecord.DoseUnits"/>), its safety interval in days (null:
/// not given), and where it was bought: the shop and its licence number (the DGAV model asks for both).</summary>
public sealed record TreatmentProduct(
    string Name,
    string Registration,
    string ActiveSubstance,
    double? Dose,
    string DoseUnit,
    int? SafetyDays,
    string Seller = "",
    string SellerLicence = "");
