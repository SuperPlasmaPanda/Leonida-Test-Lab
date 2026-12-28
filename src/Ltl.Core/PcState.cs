// The PC's state at the end of a run or Play session, one JSON line each in Results\Internal\pc-state.txt:
// NVIDIA/AMD driver, Windows build, free space on the Lab's drive, the card the game drew on, the newest Windows update.
// Take compares it with the line before and names what changed (a driver or Windows update moves results).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class PcState
    {
        static string File0 => Lab.R("pc-state.txt");
        static readonly string[] watched = { "gpu", "gpu_driver", "windows", "windows_last_update", "system_last_update", "system", "game_gpu", "desktop_gpu" };

        // Reads the state, adds "changed" (what differs from the previous line, "before -> now"), appends it, and returns it.
        public static Dictionary<string, object> Take(string what)
        {
            var s = new Dictionary<string, object> { ["at"] = DateTime.Now.ToString("s"), ["for"] = what, ["lab"] = Report.Version };
            try
            {
                var h = Os.Pc.Hardware();
                foreach (var k in new[] { "gpu", "gpu_driver", "windows", "windows_last_update", "system_last_update", "system", "display", "desktop_gpu" }) if (h.TryGetValue(k, out var v)) s[k] = Convert.ToString(v);
                try { s["game_gpu"] = Os.Cards.Main()?.Name; } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                try { var d = new DriveInfo(Lab.Root); s["free_gb"] = Math.Round(d.AvailableFreeSpace / 1073741824.0, 1); s["drive"] = d.Name.Length > 1 ? Paths.Bare(d.Name) : d.Name; } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                var before = Last();
                if (before != null) s["changed"] = Changes(before, s);
                U.Log(File0, Json.Write(s, false));
            }
            catch (Exception e) { s["error"] = e.Message; }
            return s;
        }
        // The newest line written before this one (null: none yet).
        public static Dictionary<string, object> Last()
        {
            try { var l = U.Tail(File0, 1); return l.Length == 0 ? null : Json.Parse(l[0]) as Dictionary<string, object>; } catch { return null; }
        }
        // Pure: "gpu_driver: 617.14 -> 620.02" for each watched fact that differs (a fact missing on one side is not a change).
        public static List<object> Changes(Dictionary<string, object> a, Dictionary<string, object> b) =>
            watched.Where(k => a.ContainsKey(k) && b.ContainsKey(k) && a[k] != null && b[k] != null && Convert.ToString(a[k]) != Convert.ToString(b[k]))
                .Select(k => (object)$"{k}: {a[k]} -> {b[k]}").ToList();
    }
}
