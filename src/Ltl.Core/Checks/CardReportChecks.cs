// What a bug report says about the graphics card (CardReport.cs), with made-up failures of a card this PC does not have.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Ltl
{
    static class CardReportChecks
    {
        static void Must(bool so, string what) { if (!so) throw new Exception(what); }

        internal static void Run(Action<string, Action> step)
        {
            step("the card in a bug report: a run on an AMD card that went wrong is told whole", () =>
            {
                const string label = "selftestamd-1.0"; var files = Lab.R(label); var dir = Path.Combine(Lab.Data, "selftest-card"); Directory.CreateDirectory(dir);
                var made = new[] { "-gpu.csv", "-gpu.err", "-timer.log", "-tools.txt", "-gpu-crash.txt", "-ztrx.log" }.Select(x => files + x).ToList();
                try
                {
                    U.Write(files + "-gpu.csv", CardFacts.Columns + "\r\n" + string.Join("\r\n", Enumerable.Range(0, 5).Select(i => CardFacts.Row(new DateTime(2026, 12, 26), new CardReading { PowerW = 200 + i, CoreMhz = 2400 }, new Card { VramMb = 16384 }))));
                    U.Write(files + "-gpu.err", "2026-12-26T01:02:03 System.EntryPointNotFoundException: ADL2_New_QueryPMLogData_Get");
                    U.Write(files + "-timer.log", $"the Lab reads at level {HookReader.Detail}\nno timestamp heap (0x80070057)\ncard crash breadcrumbs: not available\n" + string.Join("\n", Enumerable.Range(1, 500).Select(i => $"frames {i}, list resets 1, timed 0, run 0, read back 0")));
                    U.Write(files + "-tools.txt", "overlay=on\ncard-timer=on"); U.Write(files + "-gpu-crash.txt", "the card was lost: DXGI_ERROR_DEVICE_HUNG");
                    U.Write(Path.Combine(dir, "settings-check.json"), Json.Write(new Dictionary<string, object> { ["items"] = new List<object> { new Dictionary<string, object> { ["name"] = "Upscaler", ["asked"] = new List<object> { "FSR 4" }, ["log_says"] = "FSR 3.1", ["ok"] = false } } }));
                    // (the refusal stands at the start of a long log: its last 60 lines never show it)
                    U.Write(files + "-ztrx.log", "[gpu] adapter AMD Radeon RX 9070 XT, feature level 12_2\n[fsr] FSR 4 failed: amdxcffx64.dll not found, FSR 3.1 instead\nsigned in as Tester Name\n" + string.Join("\n", Enumerable.Range(0, 5000).Select(i => $"[pso] pipeline {i} made in {i % 40} ms")) + "\n[world] a door opened");
                    var t = string.Join("\n", CardReport.Game("Last game", dir, files, files + "-gpu.csv", new[] { "X_GAMERTAG=Radeon" }, files + "-ztrx.log"));
                    foreach (var x in new[] { "asked FSR 4 | Upscaler: FSR 3.1 (NOT as asked)", "power.draw [W] 200 to 204", "fan.speed [%] none", "ADL2_New_QueryPMLogData_Get", "gave no times: the graphics card's driver gave it no room", "would leave no trail", "frames 500,", "DEVICE_HUNG", "amdxcffx64.dll not found", "feature level 12_2" }) Must(t.Contains(x), $"\"{x}\" is missing: {t}");
                    Must(!t.Contains("frames 499,") && !t.Contains("a door") && t.Split("[pso]").Length == 2, "the same line again and again, or what is not about the card: " + t);
                    Must(!t.Contains("AMD Radeon") && t.Contains("AMD <name>"), "a player's name stays out: " + t);
                    Must(string.Join("\n", CardReport.Game("x", dir, Lab.R("selftestnone"), null, new string[0])).Contains("wrote no log"), "a missing timer log is told");
                }
                finally { foreach (var f in made) File.Delete(f); Directory.Delete(dir, true); }
            });
            step("the card in a bug report: of too many lines the ones about trouble stay", () =>
            {
                var l = CardReport.OfTheCard(Enumerable.Range(0, 300).Select(i => $"gpu word{(char)('a' + i % 26)}{(char)('a' + i / 26)} fine").Concat(Enumerable.Range(0, 300).Select(i => $"driver call{(char)('a' + i % 26)}{(char)('a' + i / 26)} failed"))).ToList();
                Must(l.Count == 40 && l.Count(x => x.EndsWith("failed")) == 20, $"{l.Count} lines, {l.Count(x => x.EndsWith("failed"))} of trouble");
            });
            step("the card in a bug report: readings that never come are noted once, and stay after the Lab is closed", () =>
            {
                var c = new Card { Name = "Selftest card", Vendor = "amd", Bus = 77 }; var before = U.Lines(CardNotes.File0).Length; string[] mine() => U.Lines(CardNotes.File0).Skip(before).ToArray();
                try
                {
                    for (int i = 0; i < 5; i++) CardNotes.Missing(c, new CardReading { Temp = 50, CoreMhz = 2000 });
                    Must(mine().Length == 1 && mine()[0].Contains("no reading of power, memory clock, how busy it is, memory in use, fan"), string.Join(" | ", mine()));
                    for (int i = 0; i < 5; i++) CardNotes.Missing(c, new CardReading()); Must(mine().Length == 2, "readings lost later are news: " + string.Join(" | ", mine()));
                }
                finally { U.Write(CardNotes.File0, string.Join("\r\n", U.Lines(CardNotes.File0).Take(before)) + (before > 0 ? "\r\n" : "")); }
            });
            step("the card in a bug report: it comes first, whole, and the relay's limits hold", () =>
            {
                var logs = BugReport.RecentLogs(null, "x"); Must(logs.Count <= BugReport.LogsMax && logs[0].Key == CardReport.Name && logs[0].Value.Contains("What the driver says"), $"{logs.Count} logs, first: {logs.FirstOrDefault().Key}: {logs.FirstOrDefault().Value}");
                var big = new List<KeyValuePair<string, string>> { new(CardReport.Name, "first line\n" + new string('c', 14000)) }; for (int i = 1; i < BugReport.LogsMax; i++) big.Add(new("log " + i, new string('x', BugReport.LogMax)));
                var r = BugReport.MakeUser(true, "t", new string('m', BugReport.MessageMax), null, null, big); var card = Json.S(Json.L(r, "logs").First(), "text");
                Must(Encoding.UTF8.GetByteCount(Json.Write(r)) <= BugReport.BytesMax && card.StartsWith("first line") && card.Length > 14000, "shortened: " + card.Length);
            });
        }
    }
}
