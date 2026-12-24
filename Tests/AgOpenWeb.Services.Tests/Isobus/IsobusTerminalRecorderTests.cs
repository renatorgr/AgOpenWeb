// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.IO.Compression;
using AgOpenWeb.Services.Isobus;

namespace AgOpenWeb.Services.Tests.Isobus;

/// <summary>
/// The implement's conversation with the VT cards' terminals in a bug report (fork only): what is kept and what is not,
/// both ways, in the order it came, the oldest let go first, and an implement's whole upload put together again from the
/// report alone, which is what it is for.
/// </summary>
[TestFixture]
public class IsobusTerminalRecorderTests
{
    private const uint Implement = 0x80, Terminal = 0x26;

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 12, 24, 15, 0, 4, 7, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static uint Id(uint format, uint to, uint from, uint priority = 6) => priority << 26 | format << 16 | to << 8 | from;

    private static (string[] Log, string Readme) Report(IsobusTerminalRecorder recorder)
    {
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true)) recorder.AddToReport(zip);
        using var read = new ZipArchive(memory, ZipArchiveMode.Read);
        string Text(string name)
        {
            using var r = new StreamReader(read.GetEntry(name)!.Open());
            return r.ReadToEnd();
        }
        if (read.Entries.Count == 0) return ([], "");
        return (Text(IsobusTerminalRecorder.LogEntry).Split('\n', StringSplitOptions.RemoveEmptyEntries),
            Text(IsobusTerminalRecorder.ReadmeEntry));
    }

    [Test]
    public void Nothing_heard_leaves_nothing_in_the_report()
    {
        var (log, readme) = Report(new IsobusTerminalRecorder());
        Assert.That(log, Is.Empty);
        Assert.That(readme, Is.Empty);
    }

    [Test]
    public void Both_ways_are_kept_in_order_as_candump_writes_them()
    {
        var clock = new Clock();
        var recorder = new IsobusTerminalRecorder(clock);
        recorder.Received(0, Id(0xE7, Terminal, Implement, 5), [0xC0, 0xFF, 0x10, 0, 0, 0, 0xFF, 0xFF], true);
        clock.Now = clock.Now.AddTicks(1234560);
        recorder.Sent(1, Id(0xE6, Implement, Terminal, 5), [0xC0, 5, 0], true);

        var (log, readme) = Report(recorder);
        Assert.Multiple(() =>
        {
            Assert.That(log, Is.EqualTo(new[]
            {
                "(1798124404.007000) can0 14E72680#C0FF10000000FFFF R",
                "(1798124404.130456) can1 14E68026#C00500 T",
            }));
            Assert.That(readme, Does.Contain("2 frames (1 R, 1 T), 2026-12-24 15:00:04 to 2026-12-24 15:00:04 UTC."));
            Assert.That(readme, Does.Not.Contain("let go"));
        });
    }

    [TestCase(0x18E68026u, true, true, TestName = "The_terminal_to_the_implement_is_kept")]
    [TestCase(0x18E6FF26u, true, true, TestName = "The_terminals_status_is_kept")]
    [TestCase(0x18E72680u, true, true, TestName = "The_implement_to_the_terminal_is_kept")]
    [TestCase(0x1CEC2680u, true, true, TestName = "The_transport_handshake_is_kept")]
    [TestCase(0x1CEB2680u, true, true, TestName = "The_transport_data_is_kept")]
    [TestCase(0x1CC82680u, true, true, TestName = "The_long_transport_handshake_is_kept")]
    [TestCase(0x1CC72680u, true, true, TestName = "The_long_transport_data_is_kept")]
    [TestCase(0x18EEFF80u, true, true, TestName = "An_address_claim_is_kept")]
    [TestCase(0x18EA2680u, true, true, TestName = "A_request_is_kept")]
    [TestCase(0x18E82680u, true, true, TestName = "An_acknowledge_is_kept")]
    [TestCase(0x1CFE0D80u, true, true, TestName = "The_working_set_master_is_kept")]
    [TestCase(0x1CFE0C80u, true, true, TestName = "The_working_set_member_is_kept")]
    [TestCase(0x18FE0F26u, true, true, TestName = "The_language_is_kept")]
    [TestCase(0x0CF00400u, true, false, TestName = "The_engine_is_not")]
    [TestCase(0x0CFE4680u, true, false, TestName = "The_ground_speed_is_not")]
    [TestCase(0x0DF8011Cu, true, false, TestName = "The_position_is_not")]
    [TestCase(0x0CCBF780u, true, false, TestName = "Process_data_is_not")]
    [TestCase(0x1CECFF00u, true, false, TestName = "A_transfer_to_everyone_is_not")]
    [TestCase(0x1CEBFF00u, true, false, TestName = "A_transfer_to_everyones_data_is_not")]
    [TestCase(0x0E7u, false, false, TestName = "An_11_bit_frame_is_not")]
    public void Only_the_terminals_conversation_is_kept(uint id, bool extended, bool kept)
    {
        var recorder = new IsobusTerminalRecorder();
        recorder.Received(0, id, [1, 2, 3], extended);
        Assert.That(Report(recorder).Log, Has.Length.EqualTo(kept ? 1 : 0));
    }

    [Test]
    public void The_oldest_go_first_once_it_is_full()
    {
        const int block = IsobusTerminalRecorder.BlockFrames;
        var recorder = new IsobusTerminalRecorder(null, 2 * block);
        for (int i = 0; i < 3 * block + 1; i++)
            recorder.Received(0, Id(0xE7, Terminal, Implement), BitConverter.GetBytes(i), true);

        var (log, readme) = Report(recorder);
        static int Number(string line) => BitConverter.ToInt32(Convert.FromHexString(line.Split('#')[1].Split(' ')[0]));
        Assert.Multiple(() =>
        {
            Assert.That(log, Has.Length.EqualTo(block + 1), "one whole block and the frame in the new one");
            Assert.That(Number(log[0]), Is.EqualTo(2 * block));
            Assert.That(Number(log[^1]), Is.EqualTo(3 * block));
            Assert.That(readme, Does.Contain($"{2 * block} older frames were let go"));
        });
    }

    [Test]
    public void An_implements_whole_upload_is_put_together_again_from_the_report()
    {
        var pool = new byte[200_003];
        new Random(24).NextBytes(pool);
        pool[0] = 0x11; // the transfer's first byte: an object pool
        var recorder = new IsobusTerminalRecorder();
        recorder.Received(0, Id(0xC8, Terminal, Implement, 7), [20, .. BitConverter.GetBytes(pool.Length), 0x00, 0xE7, 0x00], true);
        int packets = (pool.Length + 6) / 7;
        for (int done = 0; done < packets; done += 16)
        {
            int now = Math.Min(16, packets - done);
            byte[] next = [.. BitConverter.GetBytes(done).AsSpan(0, 3)];
            recorder.Sent(0, Id(0xC8, Implement, Terminal, 7), [21, (byte)now, .. next, 0x00, 0xE7, 0x00], true);
            recorder.Received(0, Id(0xC8, Terminal, Implement, 7), [22, (byte)now, .. next, 0x00, 0xE7, 0x00], true);
            for (int p = 0; p < now; p++)
            {
                // The tractor's engine talks in between, as on a real bus.
                recorder.Received(0, 0x0CF00400, new byte[8], true);
                var data = new byte[8];
                Array.Fill(data, (byte)0xFF);
                data[0] = (byte)(p + 1);
                pool.AsSpan((done + p) * 7, Math.Min(7, pool.Length - (done + p) * 7)).CopyTo(data.AsSpan(1));
                recorder.Received(0, Id(0xC7, Terminal, Implement, 7), data, true);
            }
        }

        var again = Array.Empty<byte>();
        int from = 0;
        foreach (var line in Report(recorder).Log)
        {
            var parts = line.Split(' ', '#');
            if (parts[^1] != "R") continue;
            uint id = uint.Parse(parts[2], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            var data = Convert.FromHexString(parts[3]);
            if ((id >> 16 & 0xFF) == 0xC8 && data[0] == 20) again = new byte[BitConverter.ToInt32(data, 1)];
            else if ((id >> 16 & 0xFF) == 0xC8 && data[0] == 22) from = data[2] | data[3] << 8 | data[4] << 16;
            else if ((id >> 16 & 0xFF) == 0xC7)
            {
                int at = (from + data[0] - 1) * 7;
                data.AsSpan(1, Math.Min(7, again.Length - at)).CopyTo(again.AsSpan(at));
            }
        }
        Assert.That(again, Is.EqualTo(pool));
    }

    [Test]
    public void A_report_made_while_frames_come_holds_whole_lines_only()
    {
        var recorder = new IsobusTerminalRecorder(null, 2 * IsobusTerminalRecorder.BlockFrames);
        using var stop = new CancellationTokenSource();
        var link = Task.Run(() =>
        {
            for (int i = 0; !stop.IsCancellationRequested; i++)
                recorder.Received(0, Id(0xE7, Terminal, Implement), BitConverter.GetBytes((long)i), true);
        });
        try
        {
            for (int r = 0; r < 5; r++)
            {
                long last = -1;
                foreach (var line in Report(recorder).Log)
                {
                    Assert.That(line, Does.Match(@"^\(\d+\.\d{6}\) can0 18E72680#[0-9A-F]{16} R$"));
                    long number = BitConverter.ToInt64(Convert.FromHexString(line.Split('#')[1].Split(' ')[0]));
                    if (last >= 0 && number != last + 1) Assert.Fail($"{number} after {last}");
                    last = number;
                }
            }
        }
        finally { stop.Cancel(); link.Wait(); }
    }
}
