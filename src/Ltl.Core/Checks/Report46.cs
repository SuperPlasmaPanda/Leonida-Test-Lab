// Regression checks for GitHub issue #46: a build whose program lies deeper than the folder picked (Nerr 6.0: runtime\bin\larp.exe)
// is named after the release, not "runtime", and the name typed for it is shown. Run by --regression (tests\regression.ps1).
using System;
using System.IO;

namespace Ltl
{
    static class Report46Checks
    {
        internal static void Run(Action<string, Action> step) => step("report #46: an added build has the name given to it", () =>
        {
            var root = Lab.R("selftest-46"); string picked = Path.Combine(root, "Nerr 6.0 Standalone"), deep = Path.Combine(picked, "runtime", "bin"), odd = Path.Combine(picked, "files", "game");
            string old = Path.Combine(Lab.Cache, "runtime"), own = Path.Combine(Lab.Cache, "Nerr 6.0 Standalone"); bool mine = !Directory.Exists(old) && !Directory.Exists(own);
            try
            {
                foreach (var d in new[] { deep, odd }) { Directory.CreateDirectory(d); File.WriteAllText(Path.Combine(d, "larp.exe"), ""); }
                if (U.BuildName(deep) != "Nerr 6.0 Standalone") throw new Exception("named " + U.BuildName(deep));
                void Is(string tree, string given, string want) { var got = Runner.ShownFor(picked, tree, given); if (got != want) throw new Exception($"{U.Leaf(tree)}, given \"{given}\": shown as {got ?? "its own"}, not {want ?? "its own"}"); }
                Is(deep, "Nerr 6.0", "Nerr 6.0");
                Is(deep, "Nerr-6.0-Standalone", null);          // (what the window filled in)
                Is(odd, "Nerr 6.0", "Nerr 6.0");                // (a folder name the Lab has never heard of: "game")
                Is(odd, "Nerr-6.0-Standalone", "Nerr-6.0-Standalone");
                Is(deep, "", null);
                // the shaders it made under its old name are kept
                if (!mine) return;
                Directory.CreateDirectory(old); File.WriteAllText(Path.Combine(old, "made"), "");
                if (Engine.CacheName(deep) != "Nerr 6.0 Standalone" || !File.Exists(Path.Combine(own, "made"))) throw new Exception("its shader cache was left behind");
            }
            finally { Directory.Delete(root, true); if (mine) foreach (var d in new[] { old, own }) if (Directory.Exists(d)) Directory.Delete(d, true); }
        });
    }
}
