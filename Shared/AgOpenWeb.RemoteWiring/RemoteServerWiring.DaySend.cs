// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Services.DaySend;

namespace AgOpenWeb.RemoteWiring;

// Fork only: the day's work sent to the shared folder (the Fork Extras page's box). Its commands go to DaySendService;
// the view model is not involved. They need control like every command (an observer sees the box and changes nothing).
public static partial class RemoteServerWiring
{
    /// <summary>The send's state for the page (its snapshot, made on the host loop).</summary>
    internal static void WireDaySend(AgOpenWeb.RemoteServer.RemoteServerHost server, DaySendService? daySend)
    {
        if (daySend is null) return;
        server.DaySendProvider = () => { var s = daySend.Snapshot; return (s.Version, s.Json); };
    }

    /// <summary><c>daysend.now</c> sends today's work now; <c>daysend.auto|1</c> or <c>|0</c> sends it by itself when a
    /// field is closed, or not. On the host loop.</summary>
    internal static void DaySendCommand(DaySendService daySend, string cmd, string arg)
    {
        switch (cmd)
        {
            case "daysend.now":
                daySend.SendNow();
                break;
            case "daysend.auto":
                if (arg is "1" or "0") daySend.SetAuto(arg == "1");
                break;
        }
    }
}
