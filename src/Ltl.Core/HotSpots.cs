// Unclaimed hot spots: the functions that take the most CPU time in a build (its run's "slowest code", from the recording
// after the timed seconds and the build's symbol file), each looked up in every other fork's source that is on this PC:
// different there (one of the two changed it: a lead), the same everywhere (nobody has worked on it yet: unclaimed), or not there.
// Works for any Rust fork laid out as crates\<crate>\src (the function's path names its crate and module).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    public static class HotSpots
    {
        // Every source tree under the Builds folder (a folder with a crates folder and a Cargo.toml), by its path there.
        public static Dictionary<string, string> Trees()
        {
            var res = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Action<string, int> walk = null;
            walk = (d, depth) =>
            {
                if (Directory.Exists(Path.Combine(d, "crates")) && File.Exists(Path.Combine(d, "Cargo.toml"))) { res[d.Substring(Paths.Bare(Lab.Builds).Length + 1)] = d; return; }
                if (depth == 0) return;
                try { foreach (var s in Directory.GetDirectories(d)) { var n = Path.GetFileName(s); if (n == "target" || n.StartsWith(".") || n.StartsWith("target-")) continue; walk(s, depth - 1); } } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            };
            walk(Paths.Bare(Lab.Builds), 4);
            return res;
        }

        // The function's text in a tree, whitespace taken out; null when it is not there. shortcut: the first function of
        // that name in the module's file is taken (two impls with the same method name in one file: the first wins).
        public static string Body(string tree, string fn)
        {
            var seg = fn.Split(new[] { "::" }, StringSplitOptions.None).Where(s => s.Length > 0 && !s.Contains("<") && !s.Contains("$")).ToList();
            if (seg.Count < 2) return null;
            string crate = seg[0].Replace('_', '-'), name = seg[seg.Count - 1];
            var mods = seg.Skip(1).Take(seg.Count - 2).Where(s => !char.IsUpper(s[0])).ToList();
            var src = Path.Combine(tree, "crates", crate, "src"); if (!Directory.Exists(src)) return null;
            for (int n = mods.Count; n >= 0; n--)
            {
                var stem = Path.Combine(new[] { src }.Concat(mods.Take(n)).ToArray());
                foreach (var f in n == 0 ? new[] { Path.Combine(src, "lib.rs"), Path.Combine(src, "main.rs") } : new[] { stem + ".rs", Path.Combine(stem, "mod.rs") })
                {
                    if (!File.Exists(f)) continue;
                    var t = File.ReadAllText(f); var m = Regex.Match(t, @"\bfn\s+" + Regex.Escape(name) + @"\b"); if (!m.Success) continue;
                    int open = t.IndexOf('{', m.Index); if (open < 0) continue; int depth = 0, i = open;
                    for (; i < t.Length; i++) { if (t[i] == '{') depth++; else if (t[i] == '}' && --depth == 0) break; }
                    return Regex.Replace(t.Substring(m.Index, Math.Min(t.Length, i + 1) - m.Index), @"\s+", "");
                }
            }
            return null;
        }
    }
}
