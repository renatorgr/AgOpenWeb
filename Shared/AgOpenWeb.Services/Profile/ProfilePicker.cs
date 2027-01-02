// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Services.Interfaces;
using Microsoft.Extensions.Logging;

namespace AgOpenWeb.Services.Profile;

/// <summary>
/// The Vehicle &amp; Tool picker (the web client's profile hub): load a vehicle and tool pair,
/// New (the live settings under a new name, which becomes the one in use; a tool made for an
/// implement of the picker's list starts with the app's own first values instead, with that
/// implement's picture and type), Delete, Rename and Reset. Every refusal says why: the picker used to drop a delete of the profile in use, a
/// rename onto another profile or a load of a missing one without a word, write
/// <c>Puma 180/CVX</c> into a sub-folder and <c>../x</c> outside the Vehicles folder, and New
/// kept the old profile in use, so the next measurements went into it.
/// </summary>
public static class ProfilePicker
{
    /// <summary>
    /// Runs one of the picker's <c>profile.*</c> commands (arguments tab-separated). Returns
    /// what the operator must be told when it is refused or changes more than asked, or null.
    /// With a <paramref name="log"/>, a pair loaded is written there with the command and the
    /// pair before it: Configure Tool… loaded the seed drill in place of the boom a hand test had
    /// just loaded, and the bug report said so only by the per-implement toast (6 Dec 2026). A
    /// tool profile that does not read is said there and to the operator, with the tool still in use.
    /// </summary>
    public static string? Apply(ConfigurationStore store, IConfigurationService cfg, string cmd, string arg,
        ILogger? log = null)
    {
        var a = arg.Split('\t');
        string kind = a.Length > 0 && a[0] == "tool" ? "tool" : "vehicle";
        IReadOnlyList<string> Existing(string k) => k == "tool" ? cfg.GetAvailableToolProfiles() : cfg.GetAvailableProfiles();
        // A profile the picker lists, by its exact name; anything else (a name typed by
        // hand, a path) is not opened, deleted or renamed.
        string? Missing(string k, string name) =>
            Existing(k).Contains(name, StringComparer.Ordinal) ? null : $"There is no {k} profile named '{name}'";
        // The pair in use may not be saved yet (a first start): it stays loadable.
        string? Unknown(string k, string name) =>
            name == (k == "tool" ? store.ActiveToolProfileName : store.ActiveVehicleProfileName) ? null : Missing(k, name);
        string? Load(string vehicle, string tool)
        {
            if ((Unknown("vehicle", vehicle) ?? Unknown("tool", tool)) is { } missing) return missing;
            string wasVehicle = store.ActiveVehicleProfileName, wasTool = store.ActiveToolProfileName;
            // A file another program holds is whole: the pair in use stays until it can be read.
            if (cfg.ProbeProfiles(vehicle, tool)?.Files.FirstOrDefault(f => f.Held) is { } busy)
                return $"Another program has the file open: {busy.Label}. Nothing was changed: load it again in a moment";
            // One in use that was not read as the app started is not written over: loading it again is what reads it.
            string? notKept = null;
            try { cfg.SaveProfiles(wasVehicle, wasTool); }
            catch (ProfileNotReadException ex)
            {
                log?.LogWarning("[Profile] {Command}: {Vehicle} / {Tool} not saved, {Why}", cmd, wasVehicle, wasTool, ex.Message);
                notKept = $"What was changed in '{wasVehicle}' / '{wasTool}' since AgOpenWeb started was not kept: another program had its file open";
            }
            if (!cfg.LoadProfiles(vehicle, tool)) return $"The vehicle profile '{vehicle}' could not be read";
            // The pair in use now, as the store has it, is what the log says (Sourcery on fork #598): the tool is
            // read best-effort (ConfigurationService.LoadProfiles), so a tool file that does not read leaves the tool
            // before it in use, and the log said the one asked for was loaded. The operator is told too. Whether it
            // read is the load's own answer (Sourcery on fork #618): asked for the tool already in use, its name is
            // the one asked for either way, with its settings from before the load. A vehicle profile of the older
            // combined kind (v1, AgOpenGPS XML) sets the tool as it is read, so after it the tool settings in use are
            // its own, under the name from before (Sourcery on fork #618's third round: they were said to be the tool's
            // before the load).
            string? note = notKept;
            string nowVehicle = store.ActiveVehicleProfileName, nowTool = store.ActiveToolProfileName;
            if (cfg.LastToolSettingsFromVehicle)
            {
                log?.LogWarning("[Profile] {Command}: the tool profile {Tool} could not be read; the tool settings in use are the ones in the vehicle profile {Vehicle} (an older combined profile), named {NowTool} (was {WasVehicle} / {WasTool})",
                    cmd, tool, nowVehicle, nowTool, wasVehicle, wasTool);
                Tell($"The tool profile '{tool}' could not be read: the tool settings in use are the ones in the vehicle profile '{nowVehicle}'");
            }
            else if (cfg.LastToolProfileNotRead || nowTool != tool)
            {
                log?.LogWarning("[Profile] {Command}: the tool profile {Tool} could not be read; {Vehicle} / {NowTool} in use (was {WasVehicle} / {WasTool})",
                    cmd, tool, nowVehicle, nowTool, wasVehicle, wasTool);
                Tell(nowTool == tool
                    ? $"The tool profile '{tool}' could not be read: its settings in use are kept"
                    : $"The tool profile '{tool}' could not be read: '{nowTool}' is still in use");
            }
            else
                log?.LogInformation("[Profile] {Command}: {Vehicle} / {Tool} loaded (was {WasVehicle} / {WasTool})",
                    cmd, nowVehicle, nowTool, wasVehicle, wasTool);
            // A file damaged on the disk, or held by another program: what is in use instead is told, the AutoSteer
            // settings above all.
            if (cfg.LastRecovery is { } recovery)
                foreach (var f in recovery.Damaged)
                {
                    bool copy = f.Outcome == Storage.LoadOutcome.RecoveredFromBackup;
                    if (!copy && f.Kind == ProfileKind.Tool) continue; // told above: the tool's settings in use are kept
                    // A vehicle with no copy did not load at all, but from an older file of the same name.
                    string instead = f.Kind == ProfileKind.Vehicle ? "the settings of an older file are" : "the defaults are";
                    var told = (f.Held, copy) switch
                    {
                        (true, true) => $"Another program holds the file: {f.Label}. An older copy is in use: load it again in a moment",
                        (true, false) => $"Another program holds the file: {f.Label}. Load it again before you steer: {instead} in use",
                        (false, true) => $"Damaged on the disk: {f.Label}. The last good copy is in use",
                        _ => $"Damaged on the disk: {f.Label}. There is no good copy: {instead} in use, set them again before you steer",
                    };
                    log?.LogWarning("[Profile] {Command}: {Told}", cmd, told);
                    Tell(told);
                }
            // A combine takes only a front implement, its header (#111): the type picker keeps
            // to that, so a load does too.
            if (store.Vehicle.Type == VehicleType.Harvester && !store.Tool.IsToolFrontFixed)
            {
                OwnImplement.ChooseVehicle(store, VehicleType.Harvester);
                Tell("Implement set to front: a combine takes only a front implement");
            }
            return note;

            void Tell(string text) => note = note is null ? text : note + ". " + text;
        }

        switch (cmd)
        {
            case "profile.load": // <vehicle>\t<tool> — save the outgoing pair, then load
                return a.Length == 2 ? Load(a[0], a[1]) : null;
            // <kind>\t<name>: the live settings under a new name, which becomes the active one. A tool made for an
            // implement chosen in the picker's list has two more, <picture>\t<type> (fork only): the implement's
            // picture (ToolPicture) and the tool type it is drawn for. It takes nothing from the tool in use.
            case "profile.new":
            {
                bool ofImplement = kind == "tool" && a.Length == 4;
                if (a.Length != 2 && !ofImplement) return null;
                string name = a[1].Trim();
                if (ProfileNames.WhyNot(name) is { } bad) return bad;
                if (ProfileNames.Twin(Existing(kind), name) is { } twin)
                    return $"There is already a {kind} profile named '{twin}'";
                var picture = ToolPicture.None;
                if (ofImplement)
                {
                    if (!int.TryParse(a[2], NumberStyles.None, CultureInfo.InvariantCulture, out int id)
                        || !Enum.IsDefined((ToolPicture)id) || (ToolPicture)id == ToolPicture.None)
                        return "There is no such implement";
                    if (VehicleToolLimits.Check("tool.type", a[3], store) is { } notAType) return notAType;
                    if (store.Vehicle.Type == VehicleType.Harvester && !a[3].Equals("front", StringComparison.OrdinalIgnoreCase))
                        return "A combine takes only a front implement (its header)";
                    picture = (ToolPicture)id;
                }
                // What the disk refused is told (Sourcery on fork #781): thrown, only the log had it. Refused before the
                // new name is in use, nothing has changed; after it, the new profile is in use with its settings and goes
                // to the disk with the next save, at the latest as AgOpenWeb closes.
                try { Make(); }
                catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
                {
                    log?.LogError(ex, "[Profile] {Command}: the disk refused the new {Kind} profile {Name}", cmd, kind, name);
                    bool inUse = name == (kind == "vehicle" ? store.ActiveVehicleProfileName : store.ActiveToolProfileName);
                    return inUse ? $"The {kind} profile '{name}' is in use but not saved yet: the disk refused it. Save it again."
                        : $"No {kind} profile made: the disk refused to save the ones in use";
                }
                return null;

                void Make()
                {
                    if (kind == "vehicle")
                    {
                        cfg.SaveProfilesAs(name, store.ActiveToolProfileName);
                        return;
                    }
                    // Made for an implement chosen in the list, it is another implement, and starts with the app's
                    // own first values and that one's picture and type (fork only): a rake made with a side mower
                    // in use kept the mower's 2.8 m offset, seen only because the picture stood beside the
                    // tractor (12-26); 10 cm would have put every pass 10 cm off with nothing to show it. What
                    // was changed in the tool in use and not saved is saved in it first, as when another is loaded.
                    // By its name alone it is a copy of the tool in use, as in AgOpenGPS (how a second set-up of
                    // one implement is made), without the picture drawn for the one before: a manure spreader made
                    // new with the seed drill in use was drawn as the seed drill, both being trailed (12-21).
                    if (ofImplement)
                    {
                        cfg.SaveProfiles(store.ActiveVehicleProfileName, store.ActiveToolProfileName);
                        ToolProfileService.SetFirstValues(store);
                        store.Tool.SetToolType(a[3]);
                    }
                    store.Tool.Picture = picture;
                    store.Tool.ImportedPicture = "";
                    cfg.SaveProfilesAs(store.ActiveVehicleProfileName, name);
                }
            }
            case "profile.delete": // <kind>\t<name>
            {
                if (a.Length != 2) return null;
                if (Missing(kind, a[1]) is { } missing) return missing;
                string active = kind == "vehicle" ? store.ActiveVehicleProfileName : store.ActiveToolProfileName;
                if (string.Equals(a[1], active, StringComparison.OrdinalIgnoreCase))
                    return $"The {kind} profile in use can't be deleted: load another one first";
                bool deleted = kind == "vehicle" ? cfg.DeleteVehicleProfile(a[1]) : cfg.DeleteToolProfile(a[1]);
                return deleted ? null : $"The {kind} profile '{a[1]}' could not be deleted";
            }
            case "profile.rename": // <kind>\t<old>\t<new>
            {
                if (a.Length != 3) return null;
                string name = a[2].Trim();
                if (Missing(kind, a[1]) is { } missing) return missing;
                if (ProfileNames.WhyNot(name) is { } bad) return bad;
                // A case-only rename of the same profile is fine; another profile's name is not.
                if (ProfileNames.Twin(Existing(kind).Where(n => n != a[1]), name) is { } twin)
                    return $"There is already a {kind} profile named '{twin}'";
                // What the disk refused is said (Sourcery on fork #513): a vehicle's AutoSteer file
                // that could not follow it read as a name already taken.
                try
                {
                    bool renamed = kind == "vehicle" ? cfg.RenameVehicleProfile(a[1], name) : cfg.RenameToolProfile(a[1], name);
                    return renamed ? null : $"The {kind} profile '{a[1]}' could not be renamed";
                }
                catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
                {
                    return $"The {kind} profile '{a[1]}' could not be renamed: {ex.Message}";
                }
            }
            case "profile.reset": // <kind> — reset only that column's Default profile (#111)
                cfg.CreateProfile("Default", vehicle: a[0] != "tool", tool: a[0] != "vehicle");
                return null;
            case "profile.configureVehicle": // <name> — make it active before the dialog opens
                return string.Equals(arg, store.ActiveVehicleProfileName, StringComparison.OrdinalIgnoreCase)
                    ? null : Load(arg, store.ActiveToolProfileName);
            case "profile.configureTool": // <name>
                return string.Equals(arg, store.ActiveToolProfileName, StringComparison.OrdinalIgnoreCase)
                    ? null : Load(store.ActiveVehicleProfileName, arg);
        }
        return null;
    }
}
