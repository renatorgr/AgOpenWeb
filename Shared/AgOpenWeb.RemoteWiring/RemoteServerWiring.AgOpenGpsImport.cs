// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Globalization;
using System.Linq;
using AgOpenWeb.Services.FromAgOpenGps;

namespace AgOpenWeb.RemoteWiring;

// Fork only: File › Import from AgOpenGPS. Each command goes to AgOpenGpsImportService; the view model is not involved.
// They need control like every command; the profiles among what is ticked are the installer lock's New, Rename and Delete
// part, which the service looks at (the fields come in all the same).
public static partial class RemoteServerWiring
{
    /// <summary>
    /// <c>aogimport.open</c> (the panel opened: AgOpenGPS's folder on this computer is looked for), <c>aogimport.look|folder</c>,
    /// <c>aogimport.run|list;0,3,4</c> (the list's number and the places ticked in it), <c>aogimport.close</c>, and
    /// <c>aogimport.offer</c> (a first start: a screen with nothing else going on would open the panel by itself) (host loop).
    /// </summary>
    internal static void AgOpenGpsImportCommand(AgOpenGpsImportService import, Action<string> tell, string cmd, string arg, bool autoSteerOn)
    {
        if (autoSteerOn && cmd is ("aogimport.open" or "aogimport.look"))
        {
            if (cmd == "aogimport.open") import.Offered(); // the operator knows where it is
            tell("Turn AutoSteer off before importing.");
            return;
        }
        switch (cmd)
        {
            case "aogimport.open": import.Open(); break;
            case "aogimport.offer": import.TakeOffer(); break;
            case "aogimport.look": import.Look(arg); break;
            case "aogimport.close": import.Close(); break;
            case "aogimport.run":
                var parts = arg.Split(';');
                if (parts.Length != 2 || !long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var list)) return;
                var ticked = parts[1].Split(',', StringSplitOptions.RemoveEmptyEntries)
                    .Select(p => int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out var i) ? i : -1).ToList();
                if (import.Import(list, ticked, autoSteerOn) is { } why) tell(why);
                break;
        }
    }
}
