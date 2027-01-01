// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text;

namespace AgOpenWeb.VehicleToolScenarios.Tests;

/// <summary>
/// The random careless user (<see cref="RandomRound"/>): mistakes and failures drawn at random, met with the rules nothing may
/// break (<see cref="RandomWorld"/>). In real time, about a minute a round. By the environment:
/// AGOPENWEB_RANDOM_FIRST the first round (1), AGOPENWEB_RANDOM_ROUNDS how many (2), AGOPENWEB_RANDOM_KEEP the events of it to
/// keep, by their numbers ("0,3"; "none"): a round that breaks a rule is cut down to the fewest events that still break it,
/// unless AGOPENWEB_RANDOM_CUT is 0. AGOPENWEB_RANDOM_TRACE=1 writes every round down, broken or not.
/// </summary>
[TestFixture]
[Category("RandomUser")]
public class RandomCarelessTests
{
    private static int Env(string name, int otherwise) =>
        int.TryParse(Environment.GetEnvironmentVariable(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : otherwise;

    private string _folder = "";

    [Test]
    public async Task What_the_random_careless_user_does_breaks_no_rule()
    {
        int first = Env("AGOPENWEB_RANDOM_FIRST", 1), rounds = Env("AGOPENWEB_RANDOM_ROUNDS", 2);
        string? k = Environment.GetEnvironmentVariable("AGOPENWEB_RANDOM_KEEP");
        HashSet<int>? keep = string.IsNullOrEmpty(k) ? null
            : k == "none" ? new HashSet<int>() : k.Split(',').Select(s => int.Parse(s, CultureInfo.InvariantCulture)).ToHashSet();
        bool cut = keep == null && Env("AGOPENWEB_RANDOM_CUT", 1) != 0;

        _folder = Path.Combine(Path.GetTempPath(), "aow-random-" + Guid.NewGuid().ToString("N")[..8]);
        string reports = Environment.GetEnvironmentVariable("AGOPENWEB_RANDOM_REPORT") is { Length: > 0 } r ? r : Path.Combine(TestContext.CurrentContext.WorkDirectory, "random-user");
        Directory.CreateDirectory(reports);
        int broken = 0;
        var table = new StringBuilder();
        for (int n = first; n < first + rounds; n++)
        {
            var round = await PlayAsync(n, keep);
            string line = F($"round {n}: {round.SetUp}, {round.Events.Count} events: {(round.World.Broken.Count == 0 ? "no rule broken" : string.Join(", ", round.World.Broken.Keys))}, {round.World.Said.Count} things told");
            TestContext.Progress.WriteLine(line);
            await File.AppendAllTextAsync(Path.Combine(reports, F($"progress-{first}.txt")), line + "\n");
            if (Env("AGOPENWEB_RANDOM_TRACE", 0) != 0) await WriteAsync(reports, round, "-trace");
            if (round.World.Broken.Count == 0) continue;
            broken++;
            table.AppendLine(line);
            await WriteAsync(reports, round, "");
            if (cut)
            {
                var (fewest, times) = await CutAsync(round);
                var left = await PlayAsync(n, fewest);
                string ids = fewest.Count == 0 ? "none" : string.Join(",", fewest.Order());
                table.AppendLine(F($"  cut down to events {ids} in {times} runs: {string.Join("; ", round.Events.Where((_, i) => fewest.Contains(i)))}"));
                table.AppendLine(F($"  again: AGOPENWEB_RANDOM_FIRST={n} AGOPENWEB_RANDOM_ROUNDS=1 AGOPENWEB_RANDOM_KEEP={ids}"));
                await WriteAsync(reports, left, "-cut");
            }
            foreach (var (rule, where) in round.World.Broken) table.AppendLine("  " + rule + ": " + where.Split('\n')[0]);
        }
        try { Directory.Delete(_folder, true); } catch (IOException) { }
        await File.WriteAllTextAsync(Path.Combine(reports, F($"rounds-{first}.txt")), F($"Rounds {first} to {first + rounds - 1}: {broken} broke a rule.\n") + table);
        Assert.That(broken, Is.Zero, table.ToString());
    }

    private async Task<RandomRound> PlayAsync(int number, IReadOnlySet<int>? keep)
    {
        var round = new RandomRound(number);
        string folder = Path.Combine(_folder, Guid.NewGuid().ToString("N")[..8]);
        try { await round.RunAsync(folder, keep); }
        finally { if (round.World != null) await round.World.DisposeAsync(); }
        return round;
    }

    /// <summary>Events left out while the first rule broken stays broken: half of them at once, then a quarter, down to one by
    /// one; <see cref="MostCutRuns"/> runs at most, as each takes as long as it does on the tractor.</summary>
    private async Task<(HashSet<int> Fewest, int Times)> CutAsync(RandomRound round)
    {
        string rule = round.World.Broken.Keys.First();
        var now = Enumerable.Range(0, round.Events.Count).ToList();
        int times = 0;
        for (int chunk = Math.Max(1, now.Count / 2); ; chunk = Math.Max(1, chunk / 2))
        {
            bool less = false;
            for (int at = 0; at < now.Count && times < MostCutRuns;)
            {
                var without = now.Take(at).Concat(now.Skip(at + chunk)).ToList();
                times++;
                if ((await PlayAsync(round.Number, without.ToHashSet())).World.Broken.ContainsKey(rule)) { now = without; less = true; }
                else at += chunk;
            }
            if (times >= MostCutRuns || chunk == 1 && !less) return (now.ToHashSet(), times);
        }
    }
    private const int MostCutRuns = 40;

    private static async Task WriteAsync(string folder, RandomRound round, string part)
    {
        var s = new StringBuilder();
        s.AppendLine(F($"Round {round.Number}: {round.SetUp}"));
        foreach (string e in round.Events) s.AppendLine("  " + e);
        s.AppendLine().AppendLine("Broken:");
        foreach (var (rule, where) in round.World.Broken) s.AppendLine("  " + rule + ": " + where);
        s.AppendLine().AppendLine("What the operator was told:");
        foreach (string t in round.World.Said) s.AppendLine("  " + t);
        s.AppendLine();
        foreach (string t in round.World.Trace) s.AppendLine(t);
        await File.WriteAllTextAsync(Path.Combine(folder, F($"round-{round.Number}{part}.txt")), s.ToString());
    }

    private static string F(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);
}
