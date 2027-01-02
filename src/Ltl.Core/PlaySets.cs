// The settings a person's Play of a build takes from files: their own picks (Data\PlaySettings\<build>.txt) and what the build's own
// launcher keeps in the options.ini beside it. Shown and changed by the window's Play settings (Ui\PlaySettings.cs).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    static class PlaySets
    {
        public static string FileOf(string build) => Path.Combine(Lab.Data, "PlaySettings", Regex.Replace(build ?? "", @"[\\/:*?""<>|]", "_") + ".txt");
        // The player's own play settings for a build (Play mode's PLAY SETTINGS; empty value: not passed).
        public static Dictionary<string, string> Of(string build)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            // (a new version with no Play settings of its own starts from the newest earlier version's: vodka-0.7.0 from
            //  vodka-0.5.5, so the frame cap and the rest picked once carry on; the save and tool folders stay its own)
            var file = FileOf(build); bool inherited = false;
            if (!File.Exists(file) && Earlier(build) is string older) { file = older; inherited = true; }
            // (only the player's own picks carry over: the common settings, as the frame cap, resolution and upscaler. A build's
            //  inner switches belong to that version: a new one, or one whose numbering started again on a new base (bandaid
            //  1.0.7, then 0.0.4), sets its own, and an old version's would be written over them)
            foreach (var l in inherited ? Carried(file) : U.Lines(file).ToList()) { var kv = l.Trim().Split(new[] { '=' }, 2); if (kv.Length == 2 && kv[0] != "" && !kv[0].StartsWith("#")) d[kv[0].Trim()] = kv[1].Trim(); }
            return d;
        }
        // The lines of a build's Play settings that another version of it takes: the player's own picks, as said above.
        public static List<string> Carried(string file) => U.Lines(file).Where(l => l.Contains('=') && !l.TrimStart().StartsWith("#") && !Regex.IsMatch(l, @"^\s*\w+_(DATA_DIR|DLSS_PATH|FSR_PATH|SHADER_REPLACE|CACHE_DIR)\s*=") && SettingsInfo.IsCommon(l.Split('=')[0].Trim())).ToList();
        // The Play settings of another version of a build (the newest file), or null.
        public static string Earlier(string build)
        {
            var file = FileOf(build); var dir = Path.GetDirectoryName(file); var mine = U.Pretty(build ?? "")[0]; if (!Directory.Exists(dir)) return null;
            return new DirectoryInfo(dir).GetFiles("*.txt").Where(f => !f.Name.Equals(Path.GetFileName(file), StringComparison.OrdinalIgnoreCase) && string.Equals(U.Pretty(Path.GetFileNameWithoutExtension(f.Name))[0], mine, StringComparison.OrdinalIgnoreCase)).OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault()?.FullName;
        }
        // What a Larp or Popstar build's own launcher keeps in the options.ini beside it. Play passes these too (GameStart.cs), below
        // the build's saved settings and the player's own: shown and counted as the build's own.
        public static string OptionsIni(KnownBuild k) => (Engine.OfExe(k.Exe) ?? Engine.Victory).Env != "LARP_" ? null : new[] { Path.Combine(k.Dir, "options.ini"), Path.Combine(Path.GetDirectoryName(k.Exe) ?? k.Dir, "..", "options.ini") }.FirstOrDefault(File.Exists);
        public static List<string> FromLauncher(KnownBuild k)
        {
            var known = new[] { "frame_rate", "upscaler", "resolution", "rr_model", "stream_budget", "upscaler_scale" }; var file = OptionsIni(k);
            return LauncherSettings.Of(k).Concat((file == null ? new string[0] : U.Lines(file)).Select(l => l.Split(';')[0].Split('#')[0].Split(new[] { '=' }, 2))
                .Where(p => p.Length == 2 && known.Contains(p[0].Trim().ToLowerInvariant()) && p[1].Trim() != "" && !p[1].Trim().Equals("default", StringComparison.OrdinalIgnoreCase))
                .Select(p => "LARP_" + p[0].Trim().ToUpperInvariant() + "=" + p[1].Trim()).Reverse()).ToList();   // (written twice: the first counts)
        }
    }
}
