// The way back after an update (WayBack.cs), gone through with small files in place of the programs.
using System;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class WayBackChecks
    {
        internal static void Run(Action<string, Action> step)
        {
            void Is(string got, string want, string what) { if (got != want) throw new Exception($"{what}: {got} instead of {want}"); }
            // A Lab folder of its own, just updated to 99.0 from this version, or (kept false) from one that keeps nothing.
            void InLab(bool kept, Action<string, string> go)
            {
                var root = Path.Combine(Path.GetTempPath(), "ltl-way-back-" + Guid.NewGuid().ToString("N")); string here = WayBack.Here, was = Lab.Root;
                try
                {
                    Directory.CreateDirectory(root); Lab.Init(root); U.ForgetNames(); WayBack.Here = root; var main = Path.Combine(root, Updates.Program);
                    U.Write(Path.Combine(root, "Settings.txt"), "A=old\r\n"); U.SetName("one", "Old name"); Directory.CreateDirectory(Lab.R("launchers")); U.Write(Path.Combine(Lab.R("launchers"), "x.txt"), "old");
                    U.Write(main, "new program"); U.Write(Path.Combine(root, "tool.txt"), "new"); U.Write(Path.Combine(root, "extra.txt"), "new");
                    if (kept) { string old = main + ".old", files = Path.Combine(root, "files"); U.Write(old, "old program"); Directory.CreateDirectory(files); U.Write(Path.Combine(files, "tool.txt"), "old"); U.Write(Path.Combine(files, WayBack.Brought), "extra.txt\r\n"); WayBack.Keep(old, main, files, "99.0.0"); }
                    go(root, main);
                }
                finally { WayBack.Here = here; Lab.Init(was); U.ForgetNames(); if (Directory.Exists(root)) Directory.Delete(root, true); }
            }
            string Text(string f) => File.Exists(f) ? U.Read(f).Trim() : "none";
            // (what the newer version did to the lists at its start)
            void Changed(string root) { Lab.Set("A", "new"); U.SetName("one", "New name"); U.Write(Path.Combine(Lab.R("launchers"), "y.txt"), "new"); U.Write(Lab.R("build-ids.json"), "{}"); }
            string All(string root, string main) { U.ForgetNames(); return string.Join(" ", Text(main), Text(Path.Combine(root, "tool.txt")), Text(Path.Combine(root, "extra.txt")), Lab.Get("A", ""), U.Names()["one"], Text(Path.Combine(Lab.R("launchers"), "y.txt")), Text(Lab.R("build-ids.json"))); }

            step("a version that never opened is gone back from whole: the program, its files, and the lists as they were", () => InLab(true, (root, main) =>
            {
                Is(Path.GetFileName(WayBack.MainOf(WayBack.Program)), Updates.Program, "the name the kept program takes"); if (!WayBack.Whole) throw new Exception("not whole"); Changed(root);
                Is(WayBack.Swap(main) ?? "done", "done", "the swap"); if (WayBack.Program != null) throw new Exception("the kept program is still beside it");
                Is(WayBack.Starting("99.0.0").ToString(), "False", "its start asks"); Is(All(root, main), "old program old none old Old name none none", "after it");
                Is(Lab.Get("WentBackFrom", ""), "99.0.0", "gone back from"); if (!Text(Path.Combine(Lab.R("before-going-back"), "Internal", "display-names.txt")).Contains("New name")) throw new Exception("what was there is not set aside"); if (Directory.Exists(WayBack.Folder)) throw new Exception("still kept");
            }));
            step("a version that opened keeps its lists when it is gone back from", () => InLab(true, (root, main) =>
            {
                Changed(root); File.WriteAllText(Path.Combine(WayBack.Folder, "opened.txt"), ""); WayBack.Swap(main); WayBack.Starting("99.0.0"); Is(All(root, main), "old program old none new New name new {}", "after it");
            }));
            step("the program in use taken by a virus scanner: the one kept still takes its name", () => InLab(true, (root, main) => { File.Delete(main); Is(WayBack.Swap(main) ?? "done", "done", "the swap"); Is(Text(main), "old program", "the program"); }));
            step("an update by a version that keeps nothing: known by its number, asks after a start that didn't open", () => InLab(false, (root, main) =>
            {
                Is(WayBack.Starting("1.0.0").ToString(), "False", "the first start"); Is(WayBack.To, "1.0.0", "the version to go back to"); if (WayBack.Whole) throw new Exception("said to be whole");
                Is(WayBack.Starting(Report.Version).ToString(), "True", "the start after one that didn't open"); Changed(root); WayBack.End(); U.ForgetNames(); Is(Lab.Get("A", "") + " " + U.Names()["one"], "old Old name", "the lists");
            }));
            step("the first start of all, and one of the same version, keep nothing to go back to", () => InLab(false, (root, main) => { foreach (var seen in new[] { "", Report.Version, "99.0.0" }) { WayBack.Starting(seen); if (WayBack.To != null || Directory.Exists(WayBack.Folder)) throw new Exception("after " + seen); } }));
            step("the next update keeps the version before it in place of the older one", () => InLab(true, (root, main) =>
            {
                string old = main + ".old", files = Path.Combine(root, "files"); U.Write(old, "third"); Directory.CreateDirectory(files); U.Write(WayBack.NameFor(main, "0.9.0"), "stale"); WayBack.Keep(old, main, files, "99.1.0");
                Is(string.Join(",", Directory.GetFiles(root).Where(f => WayBack.MainOf(f) != null).Select(Text)), "third", "the programs kept"); Is(WayBack.After, "99.1.0", "the version after it");
            }));
        }
    }
}
