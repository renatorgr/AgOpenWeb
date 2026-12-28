// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Job;
using AgOpenWeb.Services.Fields;
using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>
/// A job's treatment record on the page (fork only): the Treatment frame (103, one JSON object) read by
/// <c>transport.js</c>, the numbers typed and what <c>js/treatment.js</c> works out from them as they are typed, held to
/// the host's own (<see cref="TreatmentRecordService.Worked"/>), and the button and form in Fields and Jobs.
/// </summary>
[TestFixture]
public class TreatmentPageTests
{
    private static TreatmentRecord Record(double? areaHa = null, double? litres = null) =>
        new(new DateTime(2026, 3, 10), "Olives", "Peacock spot", new[]
        {
            new TreatmentProduct("Copper A", "APV 123", "copper", 2.5, "kg/ha", 14, "Agro Lda", "AV-77"),
            new TreatmentProduct("Wetter", "", "", 50, "mL/hL", null),
            new TreatmentProduct("Sulphur", "", "", 300, "g/hL", null),
            new TreatmentProduct("No dose", "", "", null, "L/ha", 30),
        }, 300, areaHa, litres, "R. Silva", "PT-1", "600 L sprayer", "",
        "Quinta X", "08:30", "OLVEU", "65", "1234-5678", 39.5, -8.25);

    private static TreatmentView View(TreatmentRecord r, double ha, double litres) =>
        new("Couto", "Spray 1", "Spraying", new DateTime(2026, 3, 10, 8, 0, 0), false, true, r, ha, litres,
            TreatmentRecordService.Worked(r, ha, litres), TreatmentRecord.DoseUnits, TreatmentRecord.UseType, 39.5, -8.25);

    [Test]
    public void The_frame_carries_the_record_and_the_page_reads_it()
    {
        var said = RunTransport(WireCodec.EncodeTreatment(View(Record(), 2, double.NaN)));
        Assert.That(said, Is.EqualTo("Couto|Spray 1|true|2026-03-10|Copper A:2.5:kg/ha:14:Agro Lda:AV-77,Wetter:50:mL/hL:::,"
            + "Sulphur:300:g/hL:::,No dose::L/ha:30::|2|NaN|6|08:30 OLVEU 65 Quinta X 1234-5678|surfaces|39.5|-8.25"));
    }

    [TestCase(2, 610, null, null)]
    [TestCase(2, 610, 1.5, 450.0)]
    [TestCase(2, double.NaN, null, null)]
    [TestCase(double.NaN, double.NaN, null, 100.0)]
    public void The_page_works_a_record_out_as_the_host_does(double ha, double litres, double? areaTyped, double? litresTyped)
    {
        var r = Record(areaTyped, litresTyped);
        var w = TreatmentRecordService.Worked(r, ha, litres);
        // Six decimals: .NET and JavaScript round a half the other way at the last digit shown (0.1525 to three).
        string N(double? x) => x is { } v && double.IsFinite(v) ? v.ToString("0.000000", CultureInfo.InvariantCulture) : "-";
        var host = string.Join("|", N(w.Hectares), N(w.Litres), N(w.LitresPerHa), string.Join(",", w.Quantities.Select(N)),
            string.Join(",", w.RatesPerHa.Select(N)), w.HarvestFrom!.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        // What the host measured and does not know comes as the text "NaN", as in the frame.
        string M(double x) => double.IsFinite(x) ? x.ToString(CultureInfo.InvariantCulture) : "'NaN'";
        var page = Node(Functions() + $$"""

            const w = treatmentWorked({{JsonSerializer.Serialize(r, options)}}, {{M(ha)}}, {{M(litres)}});
            const n = x => treatmentNum(x) ? x.toFixed(6) : '-';
            process.stdout.write([n(w.ha), n(w.litres), n(w.perHa), w.quantities.map(n).join(','), w.rates.map(n).join(','), w.harvest].join('|'));
            """);
        Assert.That(page, Is.EqualTo(host));
    }

    [Test]
    public void The_page_shows_a_quantity_in_L_or_kg_as_the_host_names_it()
    {
        var units = TreatmentRecord.DoseUnits;
        var page = Node(Functions() + "\nprocess.stdout.write(" + JsonSerializer.Serialize(units) + ".map(treatmentQuantityUnit).join(','));");
        Assert.That(page, Is.EqualTo(string.Join(",", units.Select(TreatmentRecord.QuantityUnitOf))));
    }

    [Test]
    public void A_start_time_an_EPPO_code_and_a_growth_stage_are_held_to_the_form_the_host_keeps()
    {
        string[] times = { "08:30", "8:30", " 23:59 ", "24:00", "8.30", "0830", "", "07:5" };
        string[] eppo = { "OLVEU", "olveu", " vitvi ", "1OLVEU", "OLV", "OLVEUXX", "OLV-E", "" };
        string[] bbch = { "65", "09", "105", "61-69", "6 5", "6", "1234", "61-", "abc", "" };
        string Js(string fn, string[] xs) => $"{JsonSerializer.Serialize(xs)}.map(t => {fn}(t) ?? 'BAD').join('|')";
        var page = Node(Functions() + $"\nprocess.stdout.write([{Js("treatmentTime", times)}, {Js("treatmentEppo", eppo)}, {Js("treatmentBbch", bbch)}].join('\\n'));");
        // The page marks a box that is not right; the host keeps it as nothing. Both keep a right one the same.
        string Host(Func<string, string> clean, string[] xs) =>
            string.Join("|", xs.Select(x => clean(x) is { Length: > 0 } c ? c : x.Trim().Length == 0 ? "" : "BAD"));
        Assert.That(page, Is.EqualTo(string.Join("\n", Host(TreatmentRecord.CleanTime, times),
            Host(TreatmentRecord.CleanEppo, eppo), Host(TreatmentRecord.CleanBbch, bbch))));
        Assert.That(page.Split('\n')[0], Is.EqualTo("08:30|08:30|23:59|BAD|BAD|BAD||BAD"));
    }

    [Test]
    public void The_crops_offered_have_EPPO_codes_the_host_keeps()
    {
        var page = Node(Functions() + "\nconst tr = s => s;\nprocess.stdout.write(treatmentCrops().map(c => c[0]).join(','));");
        var codes = page.Split(',');
        Assert.That(codes, Has.Length.GreaterThan(10));
        Assert.That(codes, Has.All.Matches<string>(c => TreatmentRecord.CleanEppo(c) == c));
        Assert.That(codes, Is.Unique);
    }

    [Test]
    public void A_number_is_read_with_a_point_or_a_comma_and_nothing_else_is_one()
    {
        var said = Node(Functions() + "\nprocess.stdout.write(['1.5', '1,5', ' 12 ', '1 200', ',5', '', 'abc', '1.2.3', '-3', '1e3'].map(t => String(treatmentNumber(t))).join(' '));");
        Assert.That(said, Is.EqualTo("1.5 1.5 12 1200 0.5 null NaN NaN NaN NaN"));
    }

    [Test]
    public void Fields_and_Jobs_has_the_button_and_the_form_asks_and_saves()
    {
        var html = File.ReadAllText(Path.Combine(WwwRoot(), "index.html"));
        var js = File.ReadAllText(Path.Combine(WwwRoot(), "js", "treatment.js"));
        var fields = File.ReadAllText(Path.Combine(WwwRoot(), "js", "fields.js"));
        Assert.Multiple(() =>
        {
            Assert.That(html, Does.Contain("<div id=\"treatment\" class=\"ln-panel sa-panel\">"));
            Assert.That(html.IndexOf("/js/treatment.js", StringComparison.Ordinal),
                Is.GreaterThan(html.IndexOf("/js/fields.js", StringComparison.Ordinal)), "after the Fields and Jobs page's script");
            Assert.That(fields, Does.Contain("document.getElementById('fj-treatment').disabled = !picked"), "only with a job picked");
            Assert.That(js, Does.Contain("transport.send('treatment.get|' + asked.field + '\\t' + asked.job)"));
            Assert.That(js, Does.Contain("transport.send('treatment.save|' + asked.field + '\\t' + asked.job + '\\t' + JSON.stringify(r))"));
            Assert.That(js, Does.Contain("const TREATMENT_MAX_PRODUCTS = " + TreatmentRecord.MaxProducts + ";"));
            Assert.That(html, Does.Contain("id=\"trt-parcels\" class=\"of-input\" type=\"text\" maxlength=\"" + TreatmentRecord.MaxParcels + "\""));
            Assert.That(js, Does.Not.Contain("latitude:"), "the point is the host's: the page never sends one");
            // Every box the script fills is in the page.
            foreach (Match m in Regex.Matches(js, @"\$\('((?:trt|fj)-[a-z]+)'\)|'(trt-[a-z]+)'"))
            {
                string id = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
                if (id.StartsWith("trt-p", StringComparison.Ordinal) && id != "trt-products" || id is "trt-two" or "trt-bad" or "trt-used" or "trt-product") continue; // made by the script
                Assert.That(html, Does.Contain("id=\"" + id + "\""), id);
            }
        });
    }

    private static string Functions()
    {
        var js = File.ReadAllText(Path.Combine(WwwRoot(), "js", "treatment.js"));
        return js[..js.IndexOf("const TreatmentPage", StringComparison.Ordinal)];
    }

    private static string RunTransport(byte[] frame)
    {
        string hello = Convert.ToBase64String(WireCodec.EncodeHello("c1", SwitchedFeature.WebCards));
        var script = new StringBuilder("""
            const sockets = [];
            globalThis.window = { addEventListener() {} };
            globalThis.document = { hidden: false, addEventListener() {} };
            globalThis.location = { protocol: 'http:', host: 'host', reload() {} };
            globalThis.setInterval = () => 0;
            globalThis.setTimeout = () => 0;
            class FakeSocket {
              constructor() { this.readyState = 0; sockets.push(this); }
              send() {}
              close() {}
            }
            FakeSocket.CONNECTING = 0; FakeSocket.OPEN = 1;
            globalThis.WebSocket = FakeSocket;

            """);
        script.AppendLine(File.ReadAllText(Path.Combine(WwwRoot(), "transport.js")));
        script.AppendLine($$"""
            const deliver = (s, b64) => { const b = Buffer.from(b64, 'base64'); s.onmessage({ data: b.buffer.slice(b.byteOffset, b.byteOffset + b.length) }); };
            window.RemoteTransport.create({ onTreatment: v => process.stdout.write([v.field, v.job, v.saved, v.record.date.slice(0, 10),
              v.record.products.map(p => [p.name, p.dose, p.doseUnit, p.safetyDays, p.seller, p.sellerLicence].join(':')).join(','), v.measuredHa, v.measuredLitres, v.doseUnits.length,
              [v.record.startTime, v.record.cropEppo, v.record.bbch, v.record.holder, v.record.parcels].join(' '), v.useType, v.pointLatitude, v.pointLongitude].join('|')) }).start();
            sockets[0].readyState = 1; sockets[0].onopen();
            deliver(sockets[0], '{{hello}}');
            deliver(sockets[0], '{{Convert.ToBase64String(frame)}}');
            """);
        return Node(script.ToString());
    }

    private static string Node(string script)
    {
        var path = Path.Combine(Path.GetTempPath(), "aow-treatment-" + Guid.NewGuid().ToString("N") + ".js");
        File.WriteAllText(path, script);
        try
        {
            var start = new ProcessStartInfo("node") { RedirectStandardOutput = true, RedirectStandardError = true };
            start.ArgumentList.Add(path);
            Process p;
            try { p = Process.Start(start)!; }
            catch (System.ComponentModel.Win32Exception) { Assert.Ignore("node is not installed"); throw; }
            var stdout = p.StandardOutput.ReadToEndAsync();
            var stderr = p.StandardError.ReadToEnd();
            Assert.That(p.WaitForExit(30_000), Is.True, "node did not finish");
            Assert.That(p.ExitCode, Is.Zero, stderr);
            return stdout.Result;
        }
        finally { File.Delete(path); }
    }

    private static string WwwRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "AgOpenWeb.sln"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "Could not locate repo root (AgOpenWeb.sln) from test base dir.");
        return Path.Combine(dir!.FullName, "Shared", "AgOpenWeb.RemoteServer", "wwwroot");
    }
}
