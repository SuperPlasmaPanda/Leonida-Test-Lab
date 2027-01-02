// A Lab whose builds were mixed up puts itself right, once, when the window opens (Max, 30 Dec 2026). Until 4.0.1 a build took the name of
// the folder its program lies in, "native" for Coroq and for Vodka Continued, or of a folder that holds several builds (public issues 75 and
// 68). All of them were then one name: a build added gave the others its own, and the one before seemed to be gone.
//   Once       every build gets its own name, and what the Lab kept under the old one goes to it where only one build had that name. Where
//              several had it nobody can tell whose it was: it stays as it is, and the events say so
//   Replaced   the entries of a program that couldn't start go, once the build's own tool has made one that can (SetUp.cs)
// The results are not written to: BuildProgram.NameOf gives each its build by its program's path. A build's folder is only read. The
// Lab's own lists are copied to Results\Internal\before-repair first.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    static class MixedUp
    {
        static readonly string[] Lists = { "display-names.txt", "build-names.txt", "hidden-builds.txt", "archived.txt", "build-ids.json", "selected-build.txt" };
        static string Saved => Lab.R("before-repair");
        internal static string Done => Lab.R("builds-put-right.txt");   // (what it did, for a bug report)
        static string Records => Lab.R("launchers");

        // A build the Lab knows by its last start: that record, its program and the program's folder.
        sealed class Entry { public string File, Exe, Dir, Root; public List<string> Before; public DateTime Made; }
        static List<Entry> Entries()
        {
            var all = new List<Entry>(); if (!Directory.Exists(Records)) return all;
            foreach (var f in Directory.GetFiles(Records, "*.txt"))
            {
                var c = U.Lines(f); if (c.Length < 4 || !File.Exists(c[1])) continue;
                var dir = c[3].TrimEnd('\\', '/'); if (dir == "" || !Directory.Exists(dir)) dir = Path.GetDirectoryName(c[1]);
                if (Paths.In(dir, Lab.Builds)) continue;   // (named by its folder there, always)
                all.Add(new Entry { File = f, Exe = c[1], Dir = dir, Before = U.NamesBefore(dir), Root = U.NameFolder(dir, null), Made = File.GetCreationTimeUtc(f) });
            }
            return all.OrderBy(e => e.Made).ThenBy(e => e.Dir, StringComparer.OrdinalIgnoreCase).ToList();
        }
        static string Letters(string s) => string.Concat(s.Where(char.IsLetterOrDigit)).ToLowerInvariant();
        // Did the Lab ever keep something under this name? (No version called every build by each of the names it might have had.)
        static bool Used(string name) => U.Names().ContainsKey(name) || HiddenBuild.Has(HiddenBuild.All(), name) || File.Exists(PlaySets.FileOf(name)) || BuildCarry.PerBuild.Any(k => Lab.Get(k + name, "") != "") || Directory.Exists(Path.Combine(Lab.Cache, name)) || U.Lines(Lab.R("runner-events.txt")).Any(l => l.Contains("added: " + name + " (", StringComparison.OrdinalIgnoreCase));
        static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        // When the Lab opens: the names of before put right once, then every time what has changed since (BuildIds.cs).
        internal static void AtStart() { Once(); BuildIds.Settle(atStart: true); }
        // Answers what it did, for the events. Nothing to put right: nothing is copied or written.
        internal static List<string> Once()
        {
            var did = new List<string>(); if (Lab.Get("NamesPutRight", "") != "") return did;
            try { Repair(did); Lab.Set("NamesPutRight", Report.Version); }
            catch (Exception e) { Diagnostics.Log("put the builds' names right", e); }   // (tried again at the next start)
            foreach (var l in did) { Runner.Event("builds put right: " + l); U.Log(Done, $"{DateTime.Now:s} {l}"); } return did;
        }
        internal static void Repair(List<string> did)
        {
            var all = Entries(); bool kept = false; void Keep() { if (!kept && !Directory.Exists(Saved)) CopyLists(Saved); kept = true; }

            // 0. a build whose record was written over by another's: "fork 2" and "fork\2" had one file until 4.0.1. What was found when it was added is in builds-found.txt
            foreach (var exe in U.Lines(Lab.R("builds-found.txt")).Select(l => Regex.Match(l, @": program (.+?), [^,]+, launcher ")).Where(m => m.Success).Select(m => m.Groups[1].Value).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!File.Exists(exe) || Paths.In(exe, Lab.Builds) || all.Any(e => Same(e.Exe, exe))) continue; var dir = Path.GetDirectoryName(exe);
                if (new[] { dir, U.NameFolder(dir, null) }.Distinct().Select(Runner.LaunchFile).FirstOrDefault(f => !File.Exists(f)) is not string record || !new[] { dir, U.NameFolder(dir, null) }.Any(d => Path.GetFileName(Runner.LaunchFile(d)).Contains('~') || File.Exists(Runner.LaunchFileOf(d)) && Runner.LaunchFileOf(d) != Runner.LaunchFile(d))) continue;
                Keep(); U.Write(record, string.Join("\r\n", "its own defaults", exe, "", dir) + "\r\n"); did.Add($"{Path.GetFileName(U.NameFolder(dir, null))} was gone from the list and is back ({exe})"); all = Entries();
            }

            // 1. a helper of the build's that was kept as its game program (vodka-native.exe): the program made beside it is the one
            foreach (var e in all.Where(e => Runner.NoGame(e.Exe)).ToList())
                if (Directory.GetFiles(Path.GetDirectoryName(e.Exe), "*.exe").FirstOrDefault(f => Hustler.Library(f) != null) is string game)
                { Keep(); var c = U.Lines(e.File); did.Add($"{Path.GetFileName(e.Exe)} is a helper and not the game, so {Path.GetFileName(game)} is started"); c[0] = "its own defaults"; c[1] = e.Exe = game; c[2] = ""; U.Write(e.File, string.Join("\r\n", c.Take(4)) + "\r\n"); }

            // 2. builds that would still share a name, or be called after the folder several of them lie in: each is named after its own
            var done = new List<KnownBuild>();
            foreach (var e in all)
            {
                var above = U.NameFolder(e.Dir, U.ProgramsIn(e.Dir)); bool beside = all.Any(o => o != e && !Paths.In(o.Dir, e.Root) && !Same(o.Root, e.Root) && Paths.In(o.Dir, above));
                if (BuildNames.For(e.Root, e.Dir, () => done, out var folder, beside) != null && folder != null) { Keep(); BuildNames.Keep(e.Root, e.Dir, () => done, beside); }
                done.Add(new KnownBuild { Name = U.BuildName(e.Dir), Dir = e.Dir, Exe = e.Exe });
            }

            // 3. what the Lab kept under a name of before
            foreach (var g in all.SelectMany(e => e.Before.Where(n => !Same(n, U.BuildName(e.Dir)) && Used(n))).GroupBy(n => n, StringComparer.OrdinalIgnoreCase).ToList())
            {
                var had = all.Where(e => e.Before.Contains(g.Key, StringComparer.OrdinalIgnoreCase)).Select(e => U.BuildName(e.Dir)).Distinct(StringComparer.OrdinalIgnoreCase).ToList(); Keep();
                did.Add(had.Count == 1 ? $"\"{g.Key}\" is {had[0]}" : $"\"{g.Key}\" was the name of {string.Join(" and ", had)}: each has its own now");
                bool inUse = all.Any(e => Same(U.BuildName(e.Dir), g.Key)) || Directory.Exists(Path.Combine(Lab.Builds, g.Key)); string shown = U.Names().TryGetValue(g.Key, out var s) ? s : null, plays = PlaySets.FileOf(g.Key);
                if (had.Count == 1 && !inUse)
                {
                    if (shown != null && !U.Names().ContainsKey(had[0]) && !Same(shown, had[0])) U.SetName(had[0], shown);
                    HiddenBuild.Renamed(g.Key, had[0]);
                    if (File.Exists(plays) && !File.Exists(PlaySets.FileOf(had[0]))) File.Copy(plays, PlaySets.FileOf(had[0]));
                    foreach (var key in BuildCarry.PerBuild) if (Lab.Get(key + g.Key, "") is { Length: > 0 } its && Lab.Get(key + had[0], "") == "") Lab.Set(key + had[0], its);
                    continue;
                }
                // (the name shown for all of them was the one typed for one: known where that build's own name has it in it. The line of before stays, and names nothing now)
                if (shown != null)
                {
                    var its = had.Where(h => !Same(h, g.Key) && (Letters(h).StartsWith(Letters(shown)) || Letters(shown).StartsWith(Letters(h)))).ToList();
                    if (Letters(shown) != "" && its.Count == 1) { if (!U.Names().ContainsKey(its[0]) && !Same(shown, its[0])) U.SetName(its[0], shown); if (inUse) U.SetName(g.Key, ""); }
                    else if (had.Contains(g.Key, StringComparer.OrdinalIgnoreCase) && Letters(g.Key) != "" && Letters(shown).Contains(Letters(g.Key))) { }   // (a name for the one that is still called so)
                    else { if (inUse) U.SetName(g.Key, ""); did.Add($"the name \"{shown}\" was shown for all of them, and nobody can tell which one it was meant for: rename that build if you want it back"); }
                }
                if (inUse) continue;   // (a build that has that name by right keeps what was kept for it)
                if (HiddenBuild.Has(HiddenBuild.All(), g.Key)) { HiddenBuild.Back(g.Key); did.Add("one of them was removed or hidden, and that hid the others too: all are shown again"); }
                if (File.Exists(plays)) did.Add($"the Play settings saved for \"{g.Key}\" are kept, but nobody can tell which of them they were for. Set them again on the build's Play page");
            }

            // 4. a program that can't start, of a build with a tool that makes one that can: asked for as if its folder were added again
            foreach (var root in all.Where(e => Hustler.Lacks(e.Exe) != null && SetUp.CanMake(e.Exe)).Select(e => e.Root).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var name = Data.Clean(U.BuildName(root)); if (Data.BeingAdded(root)) continue;
                Data.Enqueue($"0-add-{DateTime.Now:yyyyMMddHHmmssfff}.txt", new[] { $"add-{name}-{DateTime.Now:MMddHHmmss}", $"WHY=Gets the build {name} ready with its own tool: it couldn't start before", "REPO=" + root, "AUTO=1", "LAUNCHER=capture", "PREPARE=1", "ARGS=--console series-x", "COMPILE=0" });
                did.Add($"{name} lacks parts it can't start without. The Lab asks whether it may get it ready");
            }
        }

        // The records of the programs in this folder, which a whole one stands for from now on.
        internal static void Replaced(string dir)
        {
            foreach (var f in Entries().Where(e => Same(Paths.Bare(Path.GetDirectoryName(e.Exe)), Paths.Bare(dir))).Select(e => e.File).ToList())
            { var to = Path.Combine(Saved, "launchers"); Directory.CreateDirectory(to); File.Move(f, Path.Combine(to, Path.GetFileName(f)), true); }
        }

        // (the repair makes its copy once: one that was cut short keeps the first, which is the Lab as it was)
        internal static void CopyLists(string to)
        {
            var tmp = to + ".new"; if (Directory.Exists(tmp)) Directory.Delete(tmp, true); Directory.CreateDirectory(Path.Combine(tmp, "launchers"));
            foreach (var f in Lists.Select(Lab.R).Append(Lab.CfgFile).Where(File.Exists)) File.Copy(f, Path.Combine(tmp, Path.GetFileName(f)));
            if (Directory.Exists(Records)) foreach (var f in Directory.GetFiles(Records)) File.Copy(f, Path.Combine(tmp, "launchers", Path.GetFileName(f)));
            if (Directory.Exists(to)) Directory.Delete(to, true); Directory.Move(tmp, to);
        }
    }
}
