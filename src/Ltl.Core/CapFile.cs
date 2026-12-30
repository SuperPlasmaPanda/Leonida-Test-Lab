// A build that takes its frame cap only from a settings file of its own (COROQ_GRAPHICS_FILE names it). Its FRAME_RATE setting is another
// thing: Coroq 1.6.1 given 1000 there stayed at 60 fps while its log said unlocked. So it gets no FRAME_RATE from the Lab. The cap goes into a copy of the
// player's file in the build's cache folder, and the game is told to read that copy. The player's own file is only read.
//   Is     whether a build is of this kind
//   Give   takes FRAME_RATE out of the settings and names the copy instead; what it returns writes the copy (null: nothing to write)
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ltl
{
    static class CapFile
    {
        internal static bool Is(string env, Func<string, bool> has) => !string.IsNullOrEmpty(env) && has(env + "GRAPHICS_FILE");

        // test: always without a cap, from a new copy each time. Play: only when a cap or Off is picked, else the game's own menu decides.
        // players: the player's file, for the checks (else where such a game keeps it: %APPDATA%\<its name>\graphics.json).
        internal static Action Give(string env, Func<string, bool> has, IDictionary<string, string> set, string cache, bool test, string players = null)
        {
            if (!Is(env, has)) return null; string rate = env + "FRAME_RATE", file = env + "GRAPHICS_FILE";
            set.TryGetValue(rate, out var asked); set.Remove(rate); asked = (asked ?? "").Trim();
            if (set.TryGetValue(file, out var named) && named != "") return null;   // (a file somebody named themselves counts as it is)
            int cap = 0; if (asked == "" ? !test : !Community.NoCap(asked) && !int.TryParse(asked, out cap)) return null;
            var name = env.TrimEnd('_').ToLowerInvariant(); players ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), name, "graphics.json");
            var copy = Path.Combine(cache, "settings", test ? "test-graphics.json" : "play-graphics.json"); set[file] = copy;
            if (Community.NoCap(asked)) cap = 0;
            return () =>
            {
                // (what is changed in the game's menu goes into Play's copy and stays, until the player's own file is newer)
                bool own = File.Exists(players), keep = !test && File.Exists(copy) && !(own && File.GetLastWriteTimeUtc(players) > File.GetLastWriteTimeUtc(copy));
                var all = Read(keep ? copy : own ? players : null) ?? new JsonObject();
                if (!all.ContainsKey("format") && has(name + "-graphics")) { all["format"] = name + "-graphics"; all["version"] = 1; }
                all["frame_rate_cap"] = cap;
                if (test) { if (has("frame_rate_vrr")) all["frame_rate_vrr"] = false; if (has("background_frame_cap")) all["background_frame_cap"] = 0; }   // (two more caps of such a file)
                Directory.CreateDirectory(Path.GetDirectoryName(copy)); File.WriteAllText(copy, all.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            };
        }
        static JsonObject Read(string file)
        {
            if (file == null) return null; try { return JsonNode.Parse(File.ReadAllText(file)) as JsonObject; } catch (JsonException e) { Diagnostics.Skipped(e); return null; }
        }
    }
}
