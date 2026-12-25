// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;

namespace AgOpenWeb.Models.Job;

/// <summary>
/// The record of a plant-protection treatment applied in a job (fork only; <c>TreatmentRecordService</c>): what the
/// operator types (the crop, what it is against, the products with their registration and dose, the water planned, who
/// applied it and with what) beside what the app measured (the ground sprayed and the litres the sprayer's module
/// counted, from the job's report). A professional user keeps such a record of every application (in Portugal, Lei
/// n.º 26/2013); a tester's was on paper. Kept in the job's job.json as <c>treatment</c>.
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
    string Notes)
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
                p.SafetyDays is >= 0 and <= 1000 ? p.SafetyDays : null))
            .Where(p => p.Name.Length > 0)
            .Take(MaxProducts)
            .ToArray();
        var r = new TreatmentRecord(Date is { } day ? DateTime.SpecifyKind(day.Date, DateTimeKind.Unspecified) : null, T(Crop, MaxText), T(Target, MaxText), products,
            Number(WaterLha, zeroOk: false), Number(AreaHa, zeroOk: false), Number(Litres, zeroOk: true),
            T(Applicator, MaxText), T(ApplicatorLicence, MaxText), T(Equipment, MaxText), T(Notes, MaxNotes));
        bool empty = products.Length == 0 && r.Crop.Length == 0 && r.Target.Length == 0 && r.Applicator.Length == 0
            && r.Notes.Length == 0;
        return empty ? null : r;
    }

    private static double? Number(double? v, bool zeroOk) =>
        v is { } x && double.IsFinite(x) && (zeroOk ? x >= 0 : x > 0) && x <= MaxNumber ? x : null;

    /// <summary>How much of a product was used: its dose times the ground sprayed (a dose per hectare) or times the
    /// spray's litres (a dose per hectolitre), in the dose's own quantity unit (L, kg, mL or g); null when it can't be
    /// told (no dose, or no area or litres known).</summary>
    public static double? QuantityOf(TreatmentProduct p, double sprayedHa, double sprayLitres)
    {
        if (p.Dose is not { } dose) return null;
        double q = p.DoseUnit switch
        {
            "L/ha" or "kg/ha" or "mL/ha" or "g/ha" => dose * sprayedHa,
            "mL/hL" or "g/hL" => dose * sprayLitres / 100,
            _ => double.NaN,
        };
        return double.IsFinite(q) && q >= 0 ? q : null;
    }

    /// <summary>The quantity unit of a dose unit: "L/ha" gives "L".</summary>
    public static string QuantityUnitOf(string doseUnit) => doseUnit.Split('/')[0];
}

/// <summary>One product in the tank: its name, its registration (in Portugal the APV number), its active substance, the
/// dose (null: not given) and its unit (<see cref="TreatmentRecord.DoseUnits"/>), and its safety interval in days (null:
/// not given).</summary>
public sealed record TreatmentProduct(
    string Name,
    string Registration,
    string ActiveSubstance,
    double? Dose,
    string DoseUnit,
    int? SafetyDays);
