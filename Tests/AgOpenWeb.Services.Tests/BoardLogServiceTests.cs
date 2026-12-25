// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Net.Sockets;
using System.Text;
using AgOpenWeb.Models.Boards;
using AgOpenWeb.Models.Timing;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Logging;
using AgOpenWeb.Services.Threading;
using Microsoft.Extensions.Logging;
using NSubstitute;

namespace AgOpenWeb.Services.Tests;

/// <summary>
/// The boards' own log lines in the app's log (fork only; <see cref="BoardLogService"/>): written once each with the
/// board's name and time, a board started again and lines lost said, and nothing the network sends breaks the log.
/// </summary>
[TestFixture]
public class BoardLogServiceTests
{
    private sealed class Written : ILogger<BoardLogService>
    {
        public readonly List<string> Lines = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? ex, Func<TState, Exception?, string> format)
        {
            lock (Lines) Lines.Add(format(state, ex));
        }
    }

    private static readonly IPAddress Tractor = IPAddress.Parse("192.168.5.126");
    private TestClock _clock = null!;
    private Written _log = null!;
    private BoardLogService _svc = null!;
    private DateTime _day;

    [SetUp]
    public void SetUp()
    {
        _clock = new TestClock();
        _log = new Written();
        _day = new DateTime(2026, 12, 25, 8, 0, 0);
        _svc = Make(0);
    }

    [TearDown] public void TearDown() => _svc.Dispose();

    private BoardLogService Make(int port)
    {
        var timers = Substitute.For<IUiTimerFactory>();
        timers.Create().Returns(_ => Substitute.For<IUiTimer>());
        var network = Substitute.For<ILocalNetworkInfoProvider>();
        network.LoopbackOnly.Returns(true);
        return new BoardLogService(new InlineUiDispatcher(), timers, _log, network, _clock) { ListenPort = port, Now = () => _day };
    }

    private static byte[] Datagram(uint number, uint now, uint at, string text, string name = "AiO tractor") =>
        Encoding.UTF8.GetBytes(FormattableString.Invariant($"AOWLOG\t1\t{name}\t{number}\t{now}\t{at}\t{text}"));

    private void After(double seconds) { _clock.Advance(TimeSpan.FromSeconds(seconds)); _day = _day.AddSeconds(seconds); }

    [Test]
    public void A_line_is_written_with_the_boards_name_and_an_old_one_with_its_own_time()
    {
        _svc.Take(Datagram(1, 65_000, 5_000, "[boot] AiO_WEB started"), Tractor);
        _svc.Take(Datagram(2, 65_025, 64_900, "[status] GPS: RTK fixed"), Tractor);
        Assert.That(_log.Lines, Is.EqualTo(new[]
        {
            "[Board] AiO tractor at 192.168.5.126: its log from line 1",
            "[Board] AiO tractor (at 07:59:00): [boot] AiO_WEB started",
            "[Board] AiO tractor: [status] GPS: RTK fixed",
        }));
    }

    [Test]
    public void Lines_sent_again_are_written_once_and_ones_that_did_not_come_are_said()
    {
        for (uint i = 1; i <= 3; i++) _svc.Take(Datagram(i, 10_000 + i, 10_000, "line " + i), Tractor);
        After(60); // AgOpenWeb was not heard by the board, and is again: it sends what it still has
        for (uint i = 2; i <= 3; i++) _svc.Take(Datagram(i, 70_000 + i, 10_000, "line " + i), Tractor);
        _svc.Take(Datagram(7, 70_010, 70_000, "line 7"), Tractor);
        Assert.Multiple(() =>
        {
            Assert.That(_log.Lines.Count(l => l.EndsWith("line 2")), Is.EqualTo(1));
            Assert.That(_log.Lines[^2], Is.EqualTo("[Board] AiO tractor: 3 lines did not come"));
            Assert.That(_log.Lines[^1], Is.EqualTo("[Board] AiO tractor: line 7"));
        });
    }

    [Test]
    public void A_board_that_started_again_is_said_and_its_first_lines_are_written()
    {
        for (uint i = 1; i <= 5; i++) _svc.Take(Datagram(i, 3_600_000 + i, 3_600_000, "before"), Tractor);
        After(20);
        _svc.Take(Datagram(1, 9_000, 1_000, "[boot] power dip"), Tractor);
        Assert.That(_log.Lines[^2..], Is.EqualTo(new[]
        {
            "[Board] AiO tractor at 192.168.5.126: the board started again at 08:00:11",
            "[Board] AiO tractor (at 08:00:12): [boot] power dip",
        }));
    }

    [Test]
    public void Two_boards_keep_their_own_numbers()
    {
        _svc.Take(Datagram(4, 5_000, 5_000, "tractor"), Tractor);
        _svc.Take(Datagram(1, 5_000, 5_000, "sprayer", "Sprayer"), IPAddress.Parse("192.168.5.123"));
        _svc.Take(Datagram(5, 5_025, 5_025, "tractor on"), Tractor);
        Assert.That(_log.Lines.Where(l => l.Contains("did not come") || l.Contains("again")), Is.Empty);
        Assert.That(_log.Lines, Does.Contain("[Board] Sprayer: sprayer"));
    }

    [TestCase("hello")]
    [TestCase("AOWLOG\t2\tAiO\t1\t5\t5\ttext")]
    [TestCase("AOWLOG\t1\t\t1\t5\t5\ttext")]
    [TestCase("AOWLOG\t1\tAiO\t0\t5\t5\ttext")]
    [TestCase("AOWLOG\t1\tAiO\t-1\t5\t5\ttext")]
    [TestCase("AOWLOG\t1\tAiO\t1\t5\ttext and no more")]
    public void Anything_else_on_the_port_is_nothing(string datagram)
    {
        _svc.Take(Encoding.UTF8.GetBytes(datagram), Tractor);
        Assert.That(_log.Lines, Is.Empty);
    }

    [Test]
    public void A_line_can_t_add_lines_of_its_own_nor_be_longer_than_a_boards()
    {
        Assert.That(BoardLogLine.TryParse(Datagram(1, 5, 5, "a\r\n[AutoSteer] on\u001b[31m" + new string('x', 400)), out var line), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(line.Text, Does.StartWith("a  [AutoSteer] on [31m"));
            Assert.That(line.Text, Has.Length.EqualTo(BoardLogLine.MaxText));
        });
    }

    [Test]
    public void A_flood_is_held_and_said_and_so_are_too_many_boards()
    {
        for (uint i = 1; i <= 1000; i++) _svc.Take(Datagram(i, 5_000, 5_000, "flood"), Tractor);
        Assert.That(_log.Lines.Count(l => l.EndsWith("flood")), Is.EqualTo(BoardLogService.MaxLinesPerSecond));
        After(1.1);
        _svc.Take(Datagram(1001, 6_100, 6_100, "after"), Tractor);
        Assert.That(_log.Lines, Does.Contain($"[Board] 800 lines left out: more than {BoardLogService.MaxLinesPerSecond} came in a second"));
        for (int i = 0; i < 50; i++) _svc.Take(Datagram(1, 5, 5, "x", "Board " + i), Tractor);
        Assert.That(_log.Lines.Count(l => l.Contains("its log from line")), Is.EqualTo(BoardLogService.MaxBoards));
    }

    [Test]
    public void The_port_is_opened_heard_and_let_go()
    {
        _svc.Start();
        int port = _svc.OpenPort;
        using (var second = Make(port))
        {
            second.Start(); // a second AgOpenWeb on this computer
            Assert.That(second.OpenPort, Is.Zero);
            Assert.That(_log.Lines.Single(), Does.Contain("could not be opened"));
        }
        using var board = new UdpClient();
        board.Send(Datagram(1, 10, 10, "over the network"), new IPEndPoint(IPAddress.Loopback, port));
        Assert.That(() => { lock (_log.Lines) return _log.Lines.Contains("[Board] AiO tractor: over the network"); }, Is.True.After(5000, 20));
        _svc.Stop();
        Assert.That(_svc.OpenPort, Is.Zero);
    }
}
