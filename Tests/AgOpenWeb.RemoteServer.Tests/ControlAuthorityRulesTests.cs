// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Reflection;
using AgOpenWeb.RemoteServer;
using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>
/// The control seat's rules on their own. A mutation run (1 January 2027: small faults put in the code one at a time) found
/// that no test noticed some of them broken: a screen that only looks keeping the operator's seat alive, and a kept seat
/// that never lapses.
/// </summary>
public class ControlAuthorityRulesTests
{
    private readonly Guid _cab = Guid.NewGuid(), _phone = Guid.NewGuid();

    private ControlAuthority Working()
    {
        var a = new ControlAuthority();
        a.SetScreen(_cab, "cab");
        a.SetScreen(_phone, "phone");
        Assert.That(a.Acquire(_cab, "Browser"), Is.True);
        return a;
    }

    /// <summary>The operator's tablet goes silent while a phone goes on looking: the deadman must still let the work go.</summary>
    [Test]
    public async Task A_screen_that_only_looks_does_not_keep_the_operators_seat()
    {
        var a = Working();
        for (int i = 0; i < 17; i++) { await Task.Delay(100); a.Refresh(_phone); }

        Assert.Multiple(() =>
        {
            Assert.That(a.HoldsFresh(_cab), Is.False, "1.7 s without the operator's own presence");
            Assert.That(a.SweepStale(), Is.True);
        });
    }

    [Test]
    public async Task The_operators_own_presence_keeps_it()
    {
        var a = Working();
        for (int i = 0; i < 17; i++) { await Task.Delay(100); a.Refresh(_cab); }

        Assert.Multiple(() =>
        {
            Assert.That(a.SweepStale(), Is.False);
            Assert.That(a.HoldsFresh(_cab), Is.True);
        });
    }

    [Test]
    public void Only_the_holder_lets_go_and_the_host_is_told_it_was_on_purpose()
    {
        var a = Working();
        var told = new List<bool>();
        var lost = new List<string>();
        a.Changed += st => told.Add(st.Held);
        a.Revoked += lost.Add;

        a.Release(_phone);
        Assert.That(a.IsHolder(_cab), Is.True);
        Assert.That(told, Is.Empty, "nothing changed");

        a.Release(_cab);
        Assert.Multiple(() =>
        {
            Assert.That(told, Is.EqualTo(new[] { false }));
            Assert.That(lost, Is.Empty, "no failsafe for a seat let go on purpose");
        });
    }

    /// <summary>The seat is kept 90 s at most: with a host that never frees it, nobody could take control again.</summary>
    [Test]
    public void A_kept_seat_nobody_frees_lapses()
    {
        var a = Working();
        ControlStateDto? freed = null;
        a.SeatFreed += st => freed = st;
        a.Drop(_cab);
        Assert.That(a.SweepStale(), Is.False);
        Assert.That(a.KeptFor, Is.EqualTo("cab"), "not before its time");

        var at = typeof(ControlAuthority).GetField("_keptAt", BindingFlags.NonPublic | BindingFlags.Instance)!;
        at.SetValue(a, (long)at.GetValue(a)! - 91_000);
        Assert.That(a.SweepStale(), Is.False, "nobody held it");

        Assert.Multiple(() =>
        {
            Assert.That(freed, Is.Not.Null, "the screens are told");
            Assert.That(a.KeptFor, Is.Null);
            Assert.That(a.Acquire(_phone, "Browser"), Is.True);
        });
    }

    [Test]
    public void A_screen_says_it_took_the_seat_only_when_it_did()
    {
        var a = Working();
        Assert.That(a.SetScreen(_phone, "phone"), Is.False, "the cab holds it");
        a.Drop(_cab);

        Assert.Multiple(() =>
        {
            Assert.That(a.SetScreen(_phone, "phone"), Is.False, "kept for the cab");
            Assert.That(a.SetScreen(_phone, ""), Is.False);
            Assert.That(a.KeptFor, Is.EqualTo("cab"));
        });
    }
}
