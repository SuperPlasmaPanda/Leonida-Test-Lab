// Rules for single builds (BuildRules.cs): what is refused, when a new file is taken into use, what a build is given, and that runs
// with other rules are not averaged together.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Ltl
{
    static class BuildRulesChecks
    {
        internal static void Run(Action<string, Action> step)
        {
            void Must(bool ok, string what) { if (!ok) throw new Exception(what); }
            const string head = "format=1\nnumber=7\n", block = "---\nbuild=ruled\nprefix=RULED_\nholds=RULED_LIGHTS\n";
            string Refused(string text) { try { RuleBook.Read(text, "4.1.0"); return null; } catch (FormatException e) { return e.Message; } }

            step("rules for builds: the file that comes with the Lab is good, and one wrong line refuses a whole file", () =>
            {
                RuleBook.Read(BuildRules.ShippedText(), Report.Version); RuleBook.Read(BuildRules.ShippedText(), "999.0");
                foreach (var good in new[] { "uncapped=none", "uncapped=RULED_FRAME_RATE=1000\nuncapped=RULED_VSYNC=0", "leave_out=--console", "leave_out=RULED_NEW_THING", "shaders=RULED_CACHE_DIR", "data_home=RULED_HOME\nuncapped_file=ruled-settings.ini fps_cap=uncapped", "test=RULED_LIGHTS=off", "play=RULED_LIGHTS=0.5\nlacks=other words" })
                    Must(Refused(head + block + good + "\n") == null, good + ": " + Refused(head + block + good + "\n"));
                foreach (var bad in new[] { "step=cargo . build", "run=evil.exe", "exe=../evil.exe", "exe=C:\\evil.exe", "test=RULED_LIGHTS=../x", "test=RULED_LIGHTS=C:\\x", "test=RULED_LIGHTS=/tmp/x", "test=RULED_LIGHTS=x.dll", "test=RULED_LIGHTS=https://x.y", "test=RULED_LIGHTS=a b", "test=RULED_LIGHTS=",
                    "test=PATH=x", "test=LD_PRELOAD=x", "test=OTHER_LIGHTS=1", "test=RULED_PLUGIN=x", "test=RULED_DATA_DIR=x", "test=RULED_HOME=x", "test=RULED_UPSCALER=fsr", "test=RULED_FRAME_GENERATION=on", "test=RULED_RENDER_SCALE=0.3", "test=RULED_RESOLUTION=640x480", "test=RULED_FRAME_RATE=30", "play=RULED_SAVE_SLOT=1",
                    "uncapped=RULED_LIGHTS=1", "uncapped=none\nuncapped=RULED_VSYNC=0", "uncapped=RULED_VSYNC=0\nuncapped=none", "leave_out=--execute", "leave_out=--config", "leave_out=--data-dir", "leave_out=-x", "leave_out=RULED_DATA_DIR", "leave_out=RULED_SAVE", "shaders=RULED_LIGHTS", "shaders=PATH", "data_home=RULED_LIGHTS",
                    "uncapped_file=ruled.ini fps_cap=no", "data_home=RULED_HOME\nuncapped_file=../ruled.ini fps_cap=no", "data_home=RULED_HOME\nuncapped_file=ruled.ini save_path=x", "test=RULED_LIGHTS=1\nnew_thing=1", "test=RULED_LIGHTS=1\nprefix=OTHER_", "test=RULED_LIGHTS=\u00e9", "just words", "# only a note" })
                    Must(Refused(head + block + bad + "\n") != null, "taken: " + bad);
                foreach (var bad in new[] { null, "", "format=2\nnumber=1\n", "number=1\n", "format=1\n", "format=1\nnumber=0\n", "format=1\nnumber=1\nnumber=2\n", "<html>404</html>", head + "---\nprefix=RULED_\n", head + "---\nbuild=ruled\nprefix=RULED_\ntest=RULED_LIGHTS=1\n", head + "---\n---\n", head + "#" + new string('x', RuleBook.MaxBytes) })
                    Must(Refused(bad) != null, "taken: " + (bad ?? "nothing").Substring(0, Math.Min(40, (bad ?? "").Length)));
                // (a block for a newer Lab, with a line this one does not know, is passed over; the others count)
                var both = head + "---\nlab=4.2\nbuild=newer\nsomething_new=1\n" + block + "uncapped=none\n"; Must(RuleBook.Read(both, "4.1.0").Rules.Single().Build == "ruled", "a block for a newer Lab"); 
                try { RuleBook.Read(both, "4.2.0"); throw new Exception("taken by the Lab it is for"); } catch (FormatException) { }
            });

            step("rules for builds: GitHub's file is taken into use only while nothing runs, and a bad one or none leaves the last good one", () =>
            {
                var said = new List<string>(); bool idle = false; void Settle() => BuildRules.Settle(() => idle, said.Add); var was = Lab.Get(BuildRules.Setting, "1");
                try
                {
                    BuildRules.Turn(false); idle = true; Settle(); idle = false; Must(BuildRules.State().Contains("turned off"), BuildRules.State()); Lab.Set(BuildRules.Setting, "1");
                    var one = "format=1\nnumber=900001\n" + block + "uncapped=none\n"; BuildRules.Take(() => one, said.Add);
                    Settle(); Must(!BuildRules.State().Contains("900001"), "changed while a test ran");
                    if (Report.Preview) return;   // (a preview keeps to its own)
                    idle = true; Settle(); Must(BuildRules.State().Contains("900001") && BuildRules.State().Contains("ruled"), "not taken: " + BuildRules.State());
                    BuildRules.Take(() => one.Replace("900001", "900002") + "run=x\n", said.Add); Settle(); Must(BuildRules.State().Contains("900001") && said.Last().Contains("refused"), "a bad file: " + BuildRules.State());
                    BuildRules.Take(() => throw new Exception("offline"), said.Add); Settle(); Must(BuildRules.State().Contains("900001"), "no internet: " + BuildRules.State());
                    BuildRules.Take(() => one.Replace("900001", "900000"), said.Add); Settle(); Must(BuildRules.State().Contains("900000"), "a high number can't be taken back: " + BuildRules.State());
                    File.WriteAllText(BuildRules.Kept, "broken"); BuildRules.Turn(true); Settle(); Must(!BuildRules.State().Contains("GitHub"), "a broken file on this PC: " + BuildRules.State());
                }
                finally { try { File.Delete(BuildRules.Kept); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } Lab.Set(BuildRules.Setting, "0"); BuildRules.Turn(false); BuildRules.Settle(() => true, s => { }); Lab.Set(BuildRules.Setting, was); }
            });

            step("rules for builds: a build gets what its rules say, the test's own lines and the save stay, and the run says what changed", () =>
            {
                var root = Path.Combine(Lab.Scratch, "selftest-build-rules"); if (Directory.Exists(root)) Directory.Delete(root, true); Directory.CreateDirectory(root);
                try
                {
                    string program(string name, string words) { var f = Path.Combine(root, name); File.WriteAllBytes(f, Encoding.ASCII.GetBytes("MZ\0" + words + "\0").Concat(new byte[1 << 10]).ToArray()); return f; }
                    var exe = program("ruled", "RULED_LIGHTS"); var other = program("other", "nothing of it"); var kind = new Engine { Name = "ruled", Env = "RULED_", VictoryKin = true };
                    var book = RuleBook.Read(head + block + "uncapped=none\ntest=RULED_LIGHTS=off\ntest=RULED_FOG=1\nleave_out=--console\nleave_out=RULED_NEW_THING\nshaders=RULED_CACHE_DIR\ndata_home=RULED_HOME\nuncapped_file=ruled.ini fps_cap=uncapped\n", "4.1.0");
                    Must(new RulesHere(book, kind, other).Rules.Count == 0 && new RulesHere(book, Engine.Victory, exe).Rules.Count == 0 && new RulesHere(book, kind, other).Told() == null, "given to another build");

                    var rules = new RulesHere(book, kind, exe); Must(rules.Rules.Count == 1 && rules.NoCap.Count == 0, "not found for its build");
                    var save = Path.Combine(root, "save"); Directory.CreateDirectory(Path.Combine(save, "7952987A")); File.WriteAllText(Path.Combine(save, "7952987A", "x"), "1");
                    var env = new Dictionary<string, string> { ["RULED_DATA_DIR"] = save, ["RULED_NEW_THING"] = "1", ["RULED_FOG"] = "0" };
                    // (its launcher's cap, under either name, goes too)
                    Dictionary<string, string> launched() => new Dictionary<string, string> { ["RULED_FRAME_RATE"] = "60", ["VICTORY_FRAME_CAP"] = "60" }; var before = launched(); var after = launched(); Runner.CapsGiven("RULED_", exe, before, null); Runner.CapsGiven("RULED_", exe, after, rules.NoCap);
                    Must(before["RULED_FRAME_RATE"] == "1000" && after.Count == 0, "the cap: " + string.Join(" ", after)); after = launched(); Runner.CapsGiven("RULED_", exe, after, new List<string> { "RULED_MAX_FPS=999" }); Must(string.Join(" ", after) == "[RULED_MAX_FPS, 999]", "its own cap setting: " + string.Join(" ", after));
                    before = new Dictionary<string, string> { ["RULED_FRAME_RATE"] = "60" }; after = new Dictionary<string, string>(before); Runner.CapsGiven("RULED_", exe, before, null); Runner.CapsGiven("RULED_", exe, after, rules.NoCap); rules.Capped(before, after);
                    rules.PutTest(env, new[] { "VICTORY_FOG=0" }, new string[0]); rules.Folders(env, Path.Combine(root, "cache"), save); rules.Without(env);
                    var args = string.Join(" ", rules.Without(new[] { "--strict", "--console", "series-x", "--execute" }));
                    Must(args == "--strict --execute", args); Must(env["RULED_FOG"] == "0", "over the test's own line"); Must(env["RULED_LIGHTS"] == "off" && !env.ContainsKey("RULED_NEW_THING") && !env.ContainsKey("RULED_DATA_DIR"), string.Join(" ", env));
                    Must(env["RULED_CACHE_DIR"] == Path.Combine(root, "cache", "ruled") && File.Exists(Path.Combine(env["RULED_HOME"], "saves", "7952987A", "x")) && env["RULED_HOME"].StartsWith(save) && File.ReadAllText(Path.Combine(env["RULED_HOME"], "ruled.ini")).Contains("fps_cap = uncapped"), "its folders: " + string.Join(" ", env));
                    var play = new Dictionary<string, string> { ["RULED_DATA_DIR"] = save }; rules.Folders(play, root); Must(!play.ContainsKey("RULED_HOME") && !play.ContainsKey("RULED_DATA_DIR"), "Play was given a test's save");

                    var used = (string[])rules.Told()["used"]; Must(string.Join("; ", used) == "leave_out=--console; leave_out=RULED_NEW_THING; test=RULED_LIGHTS=off; uncapped=RULED_FRAME_RATE=; uncapped_file=ruled.ini fps_cap=uncapped", string.Join("; ", used));
                    var report = Json.Parse(Json.Write(new Dictionary<string, object> { ["build_rules"] = rules.Told() })); var with = new SpinKind(44, true, false, RulesHere.PrintOf(report)); var without = new SpinKind(44, true);
                    Must(with != without && with.AnyRules == without && SpinLength.LikeNewest(new[] { without, with, with }, r => r).Count == 2, "averaged with runs without the rule");
                    // (rules that change nothing leave the results as they were)
                    var same = new RulesHere(book, kind, exe); same.Capped(env, env); same.PutTest(new Dictionary<string, string> { ["RULED_LIGHTS"] = "off", ["RULED_FOG"] = "1" }, new string[0], new string[0]); Must(same.Told() == null, "said to have changed something");
                }
                finally { try { Directory.Delete(root, true); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
            });
        }
    }
}
