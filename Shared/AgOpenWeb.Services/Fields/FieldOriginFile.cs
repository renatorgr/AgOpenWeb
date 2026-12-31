// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Globalization;
using System.IO;
using AgOpenWeb.Models;

namespace AgOpenWeb.Services.Fields;

/// <summary>
/// <c>field.origin</c>: the field's origin as it was when the field was made ("lat,lon"), written once and never
/// again, for a field whose own file has none.
/// </summary>
public static class FieldOriginFile
{
    public const string FileName = "field.origin";

    /// <summary>The origin the field was made with; null with no file, or one that is no place.</summary>
    public static Position? Read(string fieldDirectory)
    {
        try
        {
            var path = Path.Combine(fieldDirectory, FileName);
            if (!File.Exists(path)) return null;
            var parts = File.ReadAllText(path).Trim().Split(',');
            return parts.Length == 2
                && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double lat)
                && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double lon)
                && (lat != 0 || lon != 0) && lat is >= -90 and <= 90 && lon is >= -180 and <= 180
                ? new Position { Latitude = lat, Longitude = lon }
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }
}
