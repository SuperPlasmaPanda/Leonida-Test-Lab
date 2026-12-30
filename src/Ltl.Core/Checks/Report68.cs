// Regression checks for GitHub issue #68: builds side by side in one folder, each in a folder named after its program, are builds of
// their own; a release that has its program in such a folder is still named after the release.
using System;
using System.Collections.Generic;
using System.IO;

namespace Ltl
{
    static class Report68Checks
    {
        internal static void Run(Action<string, Action> step) => step("report #68: builds side by side in one folder each have their own name", () =>
        {
            var root = Lab.R("selftest-68"); var kept = Lab.R("build-names.txt"); var before = File.Exists(kept) ? File.ReadAllText(kept) : null; var known = new List<KnownBuild>();
            string Game(params string[] at) { var d = Path.Combine(root, Path.Combine(at)); Directory.CreateDirectory(d); var exe = Path.Combine(d, at[^1] == "bin" ? "larp.exe" : at[^1] + ".exe"); File.WriteAllText(exe, ""); return d; }
            void Named(string picked, string tree, string want, bool own)
            {
                var got = BuildNames.For(picked, tree, () => known, out var folder); if (got != want || folder != null != own) throw new Exception($"{Path.GetRelativePath(root, picked)}: named {got} ({folder ?? "not kept"}), not {want}");
            }
            try
            {
                // a release with its program in a folder of the program's name, alone: the release's name
                string release = Path.Combine(root, "Nice 1.2"), inside = Game("Nice 1.2", "Larp", "bin"); Named(Path.Combine(release, "Larp"), inside, "Nice 1.2", false); Named(release, inside, "Nice 1.2", false);
                // the first build of a folder has its name (as 4.0 gave it); the next one doesn't take it away
                string beer = Game("GTAVI", "beer"), rtx = Path.Combine(root, "GTAVI", "larp-rtx"); Named(beer, beer, "GTAVI", false);
                known.Add(new KnownBuild { Name = "GTAVI", Dir = beer, Exe = Path.Combine(beer, "beer.exe") });
                Game("GTAVI", "larp-rtx"); Named(rtx, rtx, "larp-rtx", true); Named(beer, beer, "GTAVI", false);
                // two unknown to the Lab so far, side by side: each its own from the start
                string larp = Game("Games", "larp"); Game("Games", "victory"); Named(larp, larp, "larp", true);
                // another one of the same name elsewhere
                string other = Game("More", "larp"); Game("More", "victory"); known.Add(new KnownBuild { Name = "larp", Dir = Path.Combine(root, "x", "larp"), Exe = "x" }); Directory.CreateDirectory(Path.Combine(root, "x", "larp"));
                Named(other, other, "More-larp", true);
                // written down, it is the build's name everywhere, also for what lies in it
                File.WriteAllText(kept, rtx + "|larp-rtx\r\n"); BuildNames.Forget();
                if (U.BuildName(Path.Combine(rtx, "bin")) != "larp-rtx" || U.BuildName(beer) != "GTAVI" || U.BuildName(rtx + "2") != "larp-rtx2") throw new Exception("kept: " + U.BuildName(rtx) + ", " + U.BuildName(beer) + ", " + U.BuildName(rtx + "2"));
            }
            finally { if (before == null) File.Delete(kept); else File.WriteAllText(kept, before); BuildNames.Forget(); Directory.Delete(root, true); }
        });
    }
}
