// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Reflection;
using System.Runtime.ExceptionServices;
using AgOpenWeb.Models;
using AgOpenWeb.Services.Interfaces;

namespace AgOpenWeb.FieldJobScenarios.Tests;

/// <summary>
/// How many PGN 239 frames the app has sent to the modules. The harness waits at each fix for the
/// emulated module to have them all, and counts what never came: the app sends one when it changes
/// and every tenth control tick (#802), so how many a fix has is the app's to say, not the harness's.
/// Counted on the harness's thread, which runs the control loop.
/// </summary>
public sealed class MachineFramesSent
{
    public int Count { get; private set; }

    /// <summary>The same service, its PGN 239 frames to the modules counted here.</summary>
    public IUdpCommunicationService Counting(IUdpCommunicationService udp)
    {
        var proxy = DispatchProxy.Create<IUdpCommunicationService, Proxy>();
        ((Proxy)(object)proxy).Set(udp, this);
        return proxy;
    }

    /// <summary>Passes every call on (a class of its own for the interface would need a line for each member).</summary>
    public class Proxy : DispatchProxy
    {
        private IUdpCommunicationService _udp = null!;
        private MachineFramesSent _sent = null!;

        internal void Set(IUdpCommunicationService udp, MachineFramesSent sent) => (_udp, _sent) = (udp, sent);

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method!.Name == nameof(IUdpCommunicationService.SendToModules) && args![0] is byte[] { Length: > 3 } data)
            {
                if (data[3] == PgnNumbers.MACHINE_DATA) _sent.Count++;
                _udp.SendToModules(data);
                return null;
            }
            try { return method.Invoke(_udp, args); }
            catch (TargetInvocationException e) when (e.InnerException != null)
            {
                ExceptionDispatchInfo.Throw(e.InnerException);
                throw;
            }
        }
    }
}
