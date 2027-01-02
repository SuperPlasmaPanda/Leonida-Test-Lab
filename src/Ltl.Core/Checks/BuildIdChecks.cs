// Self-checks for BuildIds.cs and BuildCarry.cs: what a person does with a build's folder never loses what the Lab keeps for it. (Many builds at once, with real programs: tools/build-mix.)
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class BuildIdChecks
    {
        static void Must(bool ok, string what) { if (!ok) throw new Exception(what); }
        internal static void Run(Action<string, Action> step) { step("a Windows build that lacks a file it needs is found before it is started", LacksAFile); Moved(step); OneRemovedAnotherAdded(step); }

        // A made-up Windows program that needs these files: one section, its import table and the names.
        static byte[] Program(params string[] needs)
        {
            var b = new byte[0x600]; void At(int at, params byte[] what) => what.CopyTo(b, at); void N(int at, int n) => At(at, BitConverter.GetBytes(n)); void S(int at, int n) => At(at, BitConverter.GetBytes((ushort)n));
            At(0, (byte)'M', (byte)'Z'); N(0x3c, 0x40); At(0x40, (byte)'P', (byte)'E'); S(0x44, 0x8664); S(0x46, 1); S(0x54, 240); S(0x56, 0x22);   // (64 bit, one section)
            S(0x58, 0x20b); N(0x58 + 32, 0x1000); N(0x58 + 36, 0x200); N(0x58 + 56, 0x2000); N(0x58 + 60, 0x200); S(0x58 + 68, 3); N(0x58 + 108, 16); N(0x58 + 120, 0x1000); N(0x58 + 124, (needs.Length + 1) * 20);
            At(0x148, System.Text.Encoding.ASCII.GetBytes(".rdata")); N(0x150, 0x400); N(0x154, 0x1000); N(0x158, 0x400); N(0x15c, 0x200);
            for (int i = 0; i < needs.Length; i++) { N(0x200 + i * 20 + 12, 0x1200 + i * 0x40); At(0x400 + i * 0x40, System.Text.Encoding.ASCII.GetBytes(needs[i])); }
            return b;
        }
        static void LacksAFile()
        {
            var top = Directory.CreateTempSubdirectory("ltl-needs-").FullName;
            try
            {
                string bin = Path.Combine(top, "build", "bin"), sys = Path.Combine(top, "system"), exe = Path.Combine(bin, "game.exe"); Directory.CreateDirectory(bin); Directory.CreateDirectory(sys);
                File.WriteAllBytes(exe, Program("KERNEL32.dll", "own.dll", "api-ms-win-crt-heap-l1-1-0.dll", "VCRUNTIME140.dll")); File.WriteAllText(Path.Combine(sys, "KERNEL32.dll"), "");
                Must(string.Join(",", NeedsFiles.Of(exe)) == "KERNEL32.dll,own.dll,api-ms-win-crt-heap-l1-1-0.dll,VCRUNTIME140.dll", "read as " + string.Join(",", NeedsFiles.Of(exe)));
                var said = NeedsFiles.Lacks(exe, new[] { sys, "", null }); Must(said != null && said.Contains("own.dll") && !said.Contains("KERNEL32") && !said.Contains("api-ms") && !said.Contains("VCRUNTIME"), "said: " + said);
                File.WriteAllText(Path.Combine(bin, "own.dll"), ""); Must(NeedsFiles.Lacks(exe, new[] { sys }) == null, "a file beside the program was not seen");
                File.WriteAllText(exe, "no program"); Must(NeedsFiles.Lacks(exe, new[] { sys }) == null, "something was said of a file that is no program");
            }
            finally { Directory.Delete(top, true); }
        }

        static void Moved(Action<string, Action> step) => step("a build whose folder is renamed, moved or swapped keeps its ID, name, settings, shaders and results", () =>
        {
            string real = Lab.Root, top = Directory.CreateTempSubdirectory("ltl-ids-").FullName; var quiet = Data.QuietSeconds;
            void Fresh() { BuildIds.Forget(); BuildNames.Forget(); U.ForgetNames(); Data.ForgetPrograms(); }
            try
            {
                Data.QuietSeconds = 0; Lab.Init(Path.Combine(top, "Lab")); Fresh(); Directory.CreateDirectory(Lab.R("launchers"));
                string Add(string at, string text) { var dir = Path.Combine(top, at, "native"); Directory.CreateDirectory(dir); var exe = Path.Combine(dir, "game.exe"); File.WriteAllText(exe, text); File.WriteAllText(Runner.LaunchFile(dir), string.Join("\r\n", "its own defaults", exe, "", dir, "X_PATH=" + dir, "Y_PATH=" + dir.Replace('/', '\\'), "Z_PATH=" + dir.Replace('\\', '/')) + "\r\n"); return exe; }
                string one = Add("games/one", "one"), two = Add("games/two", "two"); BuildIds.Settle(true); string id = BuildIds.IdOf(Path.GetDirectoryName(one)), other = BuildIds.IdOf(Path.GetDirectoryName(two));
                Must(id != null && other != null && id != other, "no ID of its own"); U.SetName("one", "Mine"); Lab.Set("Note:one", "a note"); Lab.Set("Pins", "two|one"); Lab.Set("PlayPick", "one"); Directory.CreateDirectory(Path.Combine(Lab.Cache, "one")); U.Write(PlaySets.FileOf("one"), "A=1\r\n");
                Dictionary<string, object> Result(string exe, string name, string of) => new Dictionary<string, object> { ["benchmark_build"] = name, ["exe"] = exe, ["build_id"] = of };

                // renamed beside where it was: found by itself, the name stays
                Directory.Move(Path.Combine(top, "games", "one"), Path.Combine(top, "games", "one (new)")); Fresh(); BuildIds.Settle(true);
                var now = Data.KnownBuilds().Single(b => b.Exe.Contains("one (new)")); Must(now.Name == "one" && U.PrettyFull(now.Name) == "Mine" && BuildIds.IdOf(now.Dir) == id && now.Settings.Length == 3 && now.Settings.All(l => l.Contains("one (new)")), $"after renaming it is {now.Name}, {string.Join(";", now.Settings)}");
                Must(BuildProgram.NameOf(Result(one, "one", id)) == "one" && BuildProgram.NameOf(Result(one, "one", null)) == "one", "its results have another name");
                Must(BuildProgram.NameOf(Result(one, "native", null)) == "one", "a result from when it was called native");

                // taken into the Lab's own Builds folder: called after the folder there, and everything goes along
                var inside = Path.Combine(Lab.Builds, "uno"); Directory.CreateDirectory(Lab.Builds); Directory.Move(Path.Combine(top, "games", "one (new)"), inside); var exeIn = Path.Combine(inside, "native", "game.exe"); File.WriteAllText(Runner.LaunchFile(inside), string.Join("\r\n", "its own defaults", exeIn, "", inside) + "\r\n"); Fresh(); BuildIds.Settle(true);
                Must(BuildIds.IdOf(inside) == id && U.PrettyFull("uno") == "Mine" && Lab.Get("Note:uno", "") == "a note" && Lab.Get("Note:one", "") == "" && Lab.Get("Pins", "") == "two|uno" && Lab.Get("PlayPick", "") == "uno", "its name, note or pin stayed behind");
                Must(Directory.Exists(Path.Combine(Lab.Cache, "uno")) && !Directory.Exists(Path.Combine(Lab.Cache, "one")) && U.Read(PlaySets.FileOf("uno")).Contains("A=1"), "its shaders or Play settings stayed behind");
                Must(BuildProgram.NameOf(Result(one, "one", id)) == "uno" && BuildProgram.NameOf(Result(one, "one", null)) == "uno" && BuildProgram.NameOf(Result(two, "two", null)) == "two", "its results stayed behind");

                // another build comes to the place it had: its own ID, and the old results are not its
                var third = Add("games/one", "three"); Fresh(); BuildIds.Settle(true); Must(BuildIds.IdOf(Path.GetDirectoryName(third)) is { } its && its != id, "a new build has the ID of the one before it"); Must(BuildProgram.NameOf(Result(one, "one", id)) == "uno", "the old results went to the new build");

                // gone: told once, and what was kept waits for it
                BuildIds.TakeNotices(); Directory.Move(Path.Combine(top, "games", "two"), Path.Combine(top, "away")); Fresh(); BuildIds.Settle(true); Must(BuildIds.TakeNotices().Length == 1, "not told that it is gone"); BuildIds.Settle(true); Must(BuildIds.TakeNotices().Length == 0, "told twice");
                Directory.Move(Path.Combine(top, "away"), Path.Combine(top, "games", "two")); Fresh(); BuildIds.Settle(true); Must(BuildIds.IdOf(Path.GetDirectoryName(two)) == other, "back again, but another build");
                var before = U.Read(BuildIds.File_); Fresh(); Must(BuildIds.Settle(true).Count == 0 && U.Read(BuildIds.File_) == before, "something changed though nothing was moved");
            }
            finally { Data.QuietSeconds = quiet; Lab.Init(real); Fresh(); Directory.Delete(top, true); }
        });

        // Hustler's kind is the player's own game under another name: every version starts by the same program, only the library beside it differs.
        static void OneRemovedAnotherAdded(Action<string, Action> step) => step("a version added after another was removed is a build of its own, also when both start by the same program", () =>
        {
            string real = Lab.Root, top = Directory.CreateTempSubdirectory("ltl-ids-").FullName; var quiet = Data.QuietSeconds;
            void Again() { BuildIds.Forget(); BuildNames.Forget(); U.ForgetNames(); Data.ForgetPrograms(); BuildIds.Settle(true); }
            try
            {
                Data.QuietSeconds = 0; Lab.Init(Path.Combine(top, "Lab")); Directory.CreateDirectory(Lab.R("launchers"));
                string Add(string name, string code)
                {
                    var dir = Path.Combine(Lab.Builds, name); var exe = HustlerChecks.Build(dir); File.AppendAllText(Hustler.Library(exe), code);
                    File.WriteAllText(Runner.LaunchFile(dir), string.Join("\r\n", "its own defaults", exe, "", dir) + "\r\n"); return exe;
                }
                void Gone(string name) { Directory.Delete(Path.Combine(Lab.Builds, name), true); File.Delete(Runner.LaunchFile(Path.Combine(Lab.Builds, name))); }
                var old = Add("hawk-7.1", "first"); Again(); var id = BuildIds.IdOf(Path.GetDirectoryName(old)); Lab.Set("Note:hawk-7.1", "a note"); Directory.CreateDirectory(Path.Combine(Lab.Cache, "hawk-7.1"));
                Gone("hawk-7.1"); var next = Add("hawk-7.2", "second"); Again(); var its = BuildIds.IdOf(Path.GetDirectoryName(next));
                Must(id != null && its != null && id != its, "7.2 has the ID of 7.1"); Must(Lab.Get("Note:hawk-7.1", "") == "a note" && Directory.Exists(Path.Combine(Lab.Cache, "hawk-7.1")) && !Directory.Exists(Path.Combine(Lab.Cache, "hawk-7.2")), "7.1's note or shaders went to 7.2");
                Must(BuildProgram.NameOf(new Dictionary<string, object> { ["benchmark_build"] = "hawk-7.1", ["exe"] = old, ["build_id"] = id }) == "hawk-7.1", "7.1's results count as 7.2's");
                // updated in its folder, then renamed: still that build
                File.AppendAllText(Hustler.Library(next), "a hotfix"); Again(); Directory.Move(Path.Combine(Lab.Builds, "hawk-7.2"), Path.Combine(Lab.Builds, "my-hawk-7.2")); File.Delete(Runner.LaunchFile(Path.Combine(Lab.Builds, "hawk-7.2")));
                var moved = Path.Combine(Lab.Builds, "my-hawk-7.2"); File.WriteAllText(Runner.LaunchFile(moved), string.Join("\r\n", "its own defaults", Path.Combine(moved, "bin", "newgame.exe"), "", moved) + "\r\n"); Again(); Must(BuildIds.IdOf(moved) == its, "renamed after an update, it is another build");
            }
            finally { Data.QuietSeconds = quiet; Lab.Init(real); BuildIds.Forget(); BuildNames.Forget(); U.ForgetNames(); Data.ForgetPrograms(); Directory.Delete(top, true); }
        });
    }
}
