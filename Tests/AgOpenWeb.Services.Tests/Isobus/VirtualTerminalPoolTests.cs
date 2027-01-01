// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using AgOpenWeb.IntegrationTests;
using AgOpenWeb.VirtualTerminal;
using Microsoft.Extensions.Logging;
using SharpIsoTerm;
using SharpIsoTerm.Interop;

namespace AgOpenWeb.Services.Tests.Isobus;

/// <summary>
/// The VT cards' terminal, with the SharpIsoTerm package the app is built with, takes an implement's screens: a set with
/// a graphics context in it (object type 36) is taken, where SharpIsoTerm before 0.1.5 refused all of them once they were
/// sent, and so is one with an animation (44) or with an object that takes the place of one of another type, refused
/// before 0.1.6; of a set it refuses the app's log, and so a bug report, says which object it was and why. The
/// implement is the library's own pretend one, on its second channel: every frame of either goes to the other.
/// </summary>
[TestFixture, NonParallelizable] // the library allows one stack per process
public class VirtualTerminalPoolTests
{
    private const ushort Mask = 1000, Added = 60000, Alarm = 5086;

    // Object 60000 as a graphics context: 100 x 50, its viewport at 0,0, its canvas 100 x 50, zoom 1.0, cursor at 0,0,
    // black on white, no font, line or fill attributes, 8 bit colour.
    private static readonly byte[] GraphicsContext =
        [0x60, 0xEA, 36, 100, 0, 50, 0, 0, 0, 0, 0, 100, 0, 50, 0, 0, 0, 0x80, 0x3F, 0, 0, 0, 0, 0, 1,
            0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 2, 0, 0];

    // Object 60000 as an animation: 100 x 50, a picture every 100 ms, no pictures and no macros.
    private static readonly byte[] Animation = [0x60, 0xEA, 44, 100, 0, 50, 0, 100, 0, 0, 1, 0, 0, 0, 0, 0, 0];

    // Object 60000 as a colour palette with no colours. The library doesn't read this type.
    private static readonly byte[] ColourPalette = [0x60, 0xEA, 45, 0, 0, 0];

    // Object 60000 as a number variable, then as an object pointer to nothing: the second takes its place.
    private static readonly byte[] ReplacedByAnotherType = [0x60, 0xEA, 21, 0, 0, 0, 0, 0x60, 0xEA, 27, 0xFF, 0xFF];

    // An alarm with no soft keys, as all 94 of an Amazone sprayer's: background 1, low priority, no sound, nothing in it.
    private static readonly byte[] AlarmMask = [Alarm & 0xFF, Alarm >> 8, 2, 1, 0xFF, 0xFF, 2, 3, 0, 0];

    /// <summary>The least an implement sends: its working set (object 0) and one empty data mask, and the object
    /// added.</summary>
    private static byte[] ScreensWith(byte[] added, bool selectable = true) =>
    [
        0, 0, 0, 1, (byte)(selectable ? 1 : 0), Mask & 0xFF, Mask >> 8, 0, 0, 0, // the working set: shows the mask, nothing in it
        Mask & 0xFF, Mask >> 8, 1, 1, 0xFF, 0xFF, 0, 0, // the mask: no soft keys, nothing in it
        .. added,
    ];

    private sealed class Lines : ILogger<VirtualTerminalService>
    {
        public readonly ConcurrentQueue<(LogLevel Level, string Text)> All = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? e, Func<TState, Exception?, string> text) =>
            All.Enqueue((level, text(state, e)));
    }

    /// <summary>The object refused (null: the screens were taken) and what the app's log says of it.</summary>
    private static async Task<(int? Refused, (LogLevel Level, string Text)[] Log)> Upload(byte[] screens,
        Func<string, bool>? lineAfter = null)
    {
        var folder = Directory.CreateTempSubdirectory("vt-pool-").FullName;
        try
        {
            var log = new Lines();
            using var service = new VirtualTerminalService(new TestSettingsService(folder), log);
            var stack = service.NewStack((channel, id, data, extended) => Hear(1 - channel, id, data, extended),
                () => true, 1, store: new MemoryPoolStore());
            var done = new TaskCompletionSource<int?>(TaskCreationOptions.RunContinuationsAsynchronously);
            stack.Terminals[0].PoolLoaded += (_, _) => done.TrySetResult(null);
            stack.Terminals[0].PoolRejected += (_, objectId) => done.TrySetResult(objectId);
            try
            {
                stack.Start();
                Assert.That(await stack.Terminals[0].InvokeAsync(() => AddImplement(screens)), Is.Zero, "the pretend implement");
                int? refused = await done.Task.WaitAsync(TimeSpan.FromSeconds(30));
                // A line that comes after the screens are taken: waited for, 10 s at most.
                for (int i = 0; lineAfter is not null && i < 100 && !log.All.Any(l => lineAfter(l.Text)); i++)
                    await Task.Delay(100);
                return (refused, log.All.ToArray());
            }
            finally { stack.Stop(); }
        }
        catch (DllNotFoundException e)
        {
            Assert.Ignore("No native library for this computer: " + e.Message);
            throw;
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    private static unsafe void Hear(int channel, uint id, ReadOnlySpan<byte> data, bool extended)
    {
        fixed (byte* p = data) IsoShim.isoshim_receive(channel, id, p, data.Length, extended ? 1 : 0);
    }

    private static unsafe int AddImplement(byte[] screens)
    {
        fixed (byte* p = screens) return IsoShim.isoshim_test_implement(0, p, screens.Length);
    }

    [Test]
    public async Task Screens_with_a_graphics_context_are_taken()
    {
        var (refused, log) = await Upload(ScreensWith(GraphicsContext));

        Assert.That(refused, Is.Null, string.Join('\n', log.Select(l => l.Text)));
        Assert.That(log, Has.Some.Matches<(LogLevel Level, string Text)>(l =>
            l.Level == LogLevel.Information && l.Text.EndsWith("taken, 3 objects")));
    }

    /// <summary>An Amazone sprayer's screens replace some of their own objects by ones of another type, and were all
    /// refused for it (fork #830, #832).</summary>
    [Test]
    public async Task Screens_with_an_object_replaced_by_one_of_another_type_are_taken()
    {
        var (refused, log) = await Upload(ScreensWith(ReplacedByAnotherType));

        Assert.That(refused, Is.Null, string.Join('\n', log.Select(l => l.Text)));
    }

    [Test]
    public async Task Screens_with_an_animation_are_taken()
    {
        var (refused, log) = await Upload(ScreensWith(Animation));

        Assert.That(refused, Is.Null, string.Join('\n', log.Select(l => l.Text)));
    }

    /// <summary>The terminal says its language and units (the Language Command, PGN 65039) once it has its address: the
    /// same sprayer sent its real screens only after it was told, and was never answered (fork #830, #832).</summary>
    [Test]
    public void The_terminal_tells_the_implements_its_language()
    {
        var folder = Directory.CreateTempSubdirectory("vt-language-").FullName;
        try
        {
            var sent = new ConcurrentQueue<(uint Id, byte[] Data)>();
            using var service = new VirtualTerminalService(new TestSettingsService(folder), new Lines());
            var stack = service.NewStack((_, id, data, _) => sent.Enqueue((id, data.ToArray())), () => true, 1,
                store: new MemoryPoolStore());
            try
            {
                stack.Start();
                Assert.That(() => sent.Any(f => (f.Id >> 8 & 0xFFFF) == 0xFE0F && f.Data[0] == 'e' && f.Data[1] == 'n'),
                    Is.True.After(10_000, 50));
            }
            finally { stack.Stop(); }
        }
        catch (DllNotFoundException e)
        {
            Assert.Ignore("No native library for this computer: " + e.Message);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    /// <summary>The terminal's ACK key tells the implement's alarm it was seen: a soft key with no object and key code 0,
    /// its parent the alarm mask, pressed and then released, the release also once the implement has taken the alarm
    /// away on the press. With no alarm on the screen nothing is sent. Without it a tester could not close a message of
    /// his sprayer's (31 Dec 2026).</summary>
    [Test]
    public async Task The_ACK_key_answers_the_alarm_on_the_screen()
    {
        var folder = Directory.CreateTempSubdirectory("vt-ack-").FullName;
        try
        {
            var keys = new ConcurrentQueue<string>();
            using var service = new VirtualTerminalService(new TestSettingsService(folder), new Lines());
            var stack = service.NewStack((channel, id, data, extended) =>
            {
                if (channel == 0 && (id >> 16 & 0xFF) == 0xE6 && data[0] == 0) keys.Enqueue(Convert.ToHexString(data)); // a soft key's message
                Hear(1 - channel, id, data, extended);
            }, () => true, 1, store: new MemoryPoolStore());
            var vt = stack.Terminals[0];
            var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            vt.PoolLoaded += (_, _) => loaded.TrySetResult();
            int alarms = 0;
            vt.AlarmsChanged += list => Volatile.Write(ref alarms, list.Count);
            try
            {
                stack.Start();
                Assert.That(await vt.InvokeAsync(() => AddImplement(ScreensWith(AlarmMask))), Is.Zero, "the pretend implement");
                await loaded.Task.WaitAsync(TimeSpan.FromSeconds(30));
                var repeater = new VirtualTerminalService.KeyRepeater(stack, (task, _) => task.GetAwaiter().GetResult());
                (int, VirtualTerminalService.VtKey, ushort) ack = (0, VirtualTerminalService.VtKey.AlarmAck, 0);

                repeater.Press(ack);
                repeater.Release(ack, aborted: false);
                Assert.That(keys, Is.Empty, "no alarm on the screen");

                await vt.InvokeAsync(() => IsoShim.isoshim_test_show(0, Alarm));
                Assert.That(() => Volatile.Read(ref alarms), Is.EqualTo(1).After(10_000, 20));
                repeater.Press(ack);
                await vt.InvokeAsync(() => IsoShim.isoshim_test_show(0, Mask));
                Assert.That(() => Volatile.Read(ref alarms), Is.Zero.After(10_000, 20));
                repeater.Release(ack, aborted: false);

                Assert.That(() => keys.LastOrDefault(), Is.EqualTo("0000FFFFDE1300FF").After(10_000, 20));
                Assert.That(keys.First(), Is.EqualTo("0001FFFFDE1300FF"));
                Assert.That(keys.Where(k => !k.StartsWith("0002")), Has.Exactly(2).Items, "pressed and released once, held between");
            }
            finally { stack.Stop(); }
        }
        catch (DllNotFoundException e)
        {
            Assert.Ignore("No native library for this computer: " + e.Message);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Test]
    public async Task The_log_says_which_object_was_refused_and_why()
    {
        var (refused, log) = await Upload(ScreensWith(ColourPalette));

        Assert.That(refused, Is.EqualTo(Added));
        string all = string.Join('\n', log.Select(l => $"{l.Level}: {l.Text}"));
        // The library's own line, with the error codes, and the app's, with the terminal.
        Assert.That(log, Has.Some.Matches<(LogLevel Level, string Text)>(l =>
            l.Level == LogLevel.Error && l.Text.Contains($"object {Added}") && l.Text.Contains("errors 0x")), all);
        Assert.That(log, Has.Some.Matches<(LogLevel Level, string Text)>(l =>
            l.Level == LogLevel.Warning && l.Text.EndsWith($"refused at object {Added}")), all);
    }

    /// <summary>Screens loaded that the implement does not let be shown (its working set not selectable) are said in
    /// the log, once: the card says "No implement" otherwise, and a report said nothing of why (fork #830, #832: a
    /// sprayer that waited for the terminal's answer on the language).</summary>
    [Test]
    public async Task Screens_the_implement_does_not_let_be_shown_are_said_in_the_log_once()
    {
        const string Said = "does not let them be shown (not selectable)";
        var (refused, log) = await Upload(ScreensWith(GraphicsContext, selectable: false), text => text.EndsWith(Said));

        string all = string.Join('\n', log.Select(l => $"{l.Level}: {l.Text}"));
        Assert.That(refused, Is.Null, all);
        Assert.That(log.Count(l => l.Level == LogLevel.Warning && l.Text.StartsWith("VT 1: screens of implement 0x")
            && l.Text.EndsWith(Said)), Is.EqualTo(1), all);
    }

    [Test]
    public async Task Screens_the_implement_lets_be_shown_are_not_said_as_hidden()
    {
        var (_, log) = await Upload(ScreensWith(GraphicsContext), text => text.Contains("not selectable"));

        Assert.That(log, Has.None.Matches<(LogLevel Level, string Text)>(l => l.Text.Contains("not selectable")));
    }

    /// <summary>The library's "info" lines say what an implement asked for and sent. As Debug they would share the log's
    /// last 2000 lines with every other Debug line; as Information they are still there when a report is made.</summary>
    [Test]
    public async Task What_the_implement_asked_for_is_in_the_log()
    {
        var (_, log) = await Upload(ScreensWith(GraphicsContext));

        Assert.That(log, Has.Some.Matches<(LogLevel Level, string Text)>(l =>
            l.Level == LogLevel.Information && l.Text.Contains("[VT Server]")), string.Join('\n', log.Select(l => $"{l.Level}: {l.Text}")));
        Assert.That(log.Length, Is.LessThan(40), "a dozen lines for each implement, not a stream");
    }
}
