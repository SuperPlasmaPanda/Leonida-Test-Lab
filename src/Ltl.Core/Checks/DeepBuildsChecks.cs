using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    // Builds, their packs, settings and presets.
    static class DeepBuildsChecks
    {
        internal static void Run(Action<string, Action> step)
        {
            static void Must(bool ok, string what) { if (!ok) throw new Exception(what); }
            step("build packs: every block of the list is one pack, and reads like that pack's own file", () =>
            {
                string dir = null; for (var d = AppDomain.CurrentDomain.BaseDirectory; d != null && dir == null; d = Path.GetDirectoryName(d)) if (File.Exists(Path.Combine(d, "packs", "index.txt"))) dir = Path.Combine(d, "packs");
                if (dir == null) return;   // (not beside its source: nothing to compare)
                var list = Regex.Split(File.ReadAllText(Path.Combine(dir, "index.txt")), @"(?m)^\s*---\s*$").Select(b => Packs.Parse(b, anySystem: true)).ToList();
                Must(list.All(e => e != null), "a block of the list does not read as a pack");
                foreach (var f in Directory.GetFiles(dir, "*.txt").Where(f => Path.GetFileName(f) != "index.txt"))
                {
                    var own = Packs.Parse(File.ReadAllText(f), anySystem: true); var said = list.Where(e => e.Name == own.Name).ToList();
                    Must(said.Count == 1 && said[0].Exe == own.Exe && said[0].Env == own.Env && said[0].Run == own.Run && said[0].Detect.SequenceEqual(own.Detect), own.Name + " is not in the list as its own file has it");
                }
            });
            step("frame generation: a test that asks for it in the settings file or as an argument means it", () =>
            {
                string put(string line) => string.Join(" ", FrameGenOff.Put("NEW_", w => w == "NEW_FRAME_GENERATION", new[] { "TIMED=30", line }, new Dictionary<string, string>()));
                foreach (var l in new[] { "INI=hdr = off; frame_generation = 2x", "INI=frame_generation=3x", "ARGS=--console series-x --frame-generation 2x" }) Must(put(l) == "", "overruled: " + l);
                foreach (var l in new[] { "INI=frame_generation = off", "INI=frame_generator = fsr", "INI=hdr = off", "ARGS=--console series-x", "ARGS=--frame-generation off" }) Must(put(l) == "NEW_FRAME_GENERATION=off", "not kept off: " + l);
            });
        }
    }
}
