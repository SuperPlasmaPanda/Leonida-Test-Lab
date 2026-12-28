using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    // What one part writes into a queue file, the queue's own check takes and the runner reads as meant. Walked over the code's own
    // lists of keys and tools, so a key added later is walked too. (The Benchmark window's ticks: SelfTest.cs presses them.)
    static class DeepQueueChecks
    {
        static void Must(bool ok, string what) { if (!ok) throw new Exception(what); }

        internal static void Run(Action<string, Action> step)
        {
            step("queue: a preset's own input script goes when another test is picked over it", () =>
            {
                var name = "selftest-" + Guid.NewGuid().ToString("N").Substring(0, 12); var route = Path.Combine(Lab.Data, name + "-route.txt"); File.WriteAllText(route, "route x\n");
                var stores = Path.Combine(Lab.Data, "Benchmark presets", "files"); var had = Directory.Exists(stores) ? Directory.GetDirectories(stores) : new string[0];
                string Script(IEnumerable<string> l) => U.Leaf(U.Key(l, "INPUT_SCRIPT") ?? "");
                try
                {
                    var flight = BenchmarkPreset.Save(name, "series-x", new[] { "ROUTE=" + route }, Lab.Root).Settings; Must(Script(flight) == "menu-input.txt", "a flight's preset: " + Script(flight));
                    Must(BenchmarkPreset.WithDefaults(flight, false).SequenceEqual(flight), "a preset changed as it was queued");
                    var deck = BenchmarkPreset.WithDefaults(flight.Where(l => !l.StartsWith("ROUTE=")), false); Must(U.Key(deck, "INPUT_SCRIPT") == null, "the deck with a flight's script: the camera stands still");
                    var spin = BenchmarkPreset.Save(name, "series-x", new string[0], Lab.Root).Settings; Must(BenchmarkPreset.WithDefaults(spin, false).SequenceEqual(spin), "the deck's preset changed as it was queued");
                    if (Script(spin) == "world-spin.txt") Must(U.Key(BenchmarkPreset.WithDefaults(spin.Concat(new[] { "ROUTE=" + route }), false), "INPUT_SCRIPT") == null, "a flight with the deck's script");
                    Must(Script(BenchmarkPreset.WithDefaults(new[] { "INPUT_SCRIPT=/x/menu-input.txt" }, false)) == "menu-input.txt", "a person's own script was taken out");
                }
                finally
                {
                    File.Delete(route); File.Delete(Path.Combine(Lab.Data, "Benchmark presets", name + ".json"));
                    if (Directory.Exists(stores)) foreach (var d in Directory.GetDirectories(stores).Except(had)) Directory.Delete(d, true);
                }
            });
            step("queue: Benchmark again and the A/B test write files the queue takes, for every key and every set of tools", () =>
            {
                var name = "selftest-" + Guid.NewGuid().ToString("N").Substring(0, 12); string label = name + "-r1", sw = Lab.R(label + "-switches.txt"), tools = Lab.R(label + "-tools.txt"), build = Path.Combine(Lab.Data, name);
                Directory.CreateDirectory(build);
                try
                {
                    // every key a queue file may have, with the first of these values that is taken. (Keys only an old run can have, too)
                    var head = new[] { label, "REPO=" + build };
                    var kept = QueueCheck.Known.Where(k => k != "REPO" && k != "GET" && k != "ADDON" && k != "TRIAL_STOP").Select(k => new[] { "1", "user", "series-x", "keep", "now" }.Select(v => k + "=" + v).FirstOrDefault(l => RunTools.ToolKey.IsMatch(l) || QueueCheck.Problems(head.Append(l).ToList()).Count == 0)).ToList();
                    Must(!kept.Contains(null), "no value found for a key"); var addon = Path.Combine(build, "addon.dll"); File.WriteAllText(addon, "x"); kept.AddRange(new[] { "ADDON=" + addon, "TRIAL_STOP=1" }); kept.AddRange(Engine.Prefixes.Select(p => p + "FRAME_RATE=60"));
                    var sets = new List<string> { "" };
                    foreach (var part in new[] { "Tracy", "Deep", RunTools.Recorder, "PIX", "RGP" }) sets.AddRange(sets.Select(s => RunTools.SetName(new[] { s, part })).ToList());
                    foreach (var set in sets)
                    {
                        File.WriteAllLines(sw, new[] { "REPO=" + build }.Concat(kept).Append("LARP_X=1   (from its launcher)")); File.WriteAllText(tools, "set=" + set + "\r\nnvidia-smi=off (x)\r\n"); RunTools.Forget(label);
                        var again = Setups.AgainLines(new Setup { Key = name, Labels = label, Tools = set }, 2, "again", out var problem); Must(again != null, problem);
                        var bad = QueueCheck.Problems(again); Must(bad.Count == 0, $"after a run with {RunTools.Shown(set)}: " + string.Join("; ", bad));
                        var plan = Runner.PlanOf(again); var parts = set.Split(new[] { " + " }, StringSplitOptions.None);
                        Must((plan.Wpr != "") == parts.Contains(RunTools.Recorder), $"the recording after a run with {RunTools.Shown(set)}: \"{plan.Wpr}\""); Must(again.Contains("RGP=1") == parts.Contains("RGP"), "RGP after " + set);
                        Must(again.Contains("DEEP=1") == parts.Contains("Deep"), "DEEP after " + set); Must(!plan.Smi || again.Contains("DEEP=1"), "the card's readings were off");
                        var lost = QueueCheck.TestOptions.Concat(new[] { "AUTO", "PREBUILT", "LAUNCHER", "ARGS" }).Where(k => !RunTools.ToolKey.IsMatch(k + "=") && !again.Contains(kept.First(l => l.StartsWith(k + "=")))).ToList(); Must(lost.Count == 0, "lost: " + string.Join(", ", lost));
                    }
                }
                finally { File.Delete(sw); File.Delete(tools); RunTools.Forget(label); Directory.Delete(build, true); }
            });
        }
    }
}
