// What a Play session leaves behind, beside its game log (Results\Internal\play\<build>-<time>.log): a folder of the same
// name with
//   settings.txt          exactly what was handed to the game
//   settings-check.json   what the game's log shows of it (SettingsCheck)
//   crash.txt             when it did not close normally: what Windows knows (Crash.Collect, as for a benchmark)
//   session.json          when, how long, how it ended, the shader cache before and after, the PC's state (PcState)
// Only the newest 5 sessions of each build are kept. Called when the game closes, off the window's thread. Never throws.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class PlayRecord
    {
        public const int Keep = 5;
        // The folder of a session's record: its log's path without .log.
        public static string DirOf(string logFile) => Path.Combine(Path.GetDirectoryName(logFile), Path.GetFileNameWithoutExtension(logFile));
        public static bool NormalEnd(int code) => code == 0 || code == 1 || code == -1;
        public static long SizeOf(string dir) { try { return Directory.Exists(dir) ? new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) : 0; } catch { return -1; } }

        public static SettingsCheck.Result Save(string build, string logFile, IList<string> settings, DateTime started, int secs, int code, string end, string exe, string tree, string cacheDir, long cacheBefore)
        {
            try
            {
                var dir = DirOf(logFile); Directory.CreateDirectory(dir);
                File.WriteAllLines(Path.Combine(dir, "settings.txt"), settings);
                var check = SettingsCheck.Save(dir, settings, logFile, build, 3);   // (the log's first three lines are the Lab's own)
                if (!NormalEnd(code)) Crash.Collect(Path.Combine(dir, "crash.txt"), build, exe, tree, started, new[] { logFile }, null, 0, code);
                BugReport.FromCheck(check, build, exe); BugReport.FromCrash(Path.Combine(dir, "crash.txt"), build, exe);   // (only when the person turned bug reports on)
                Stats.FromPlay(dir, build, settings, secs, code, check);   // (only when the person turned anonymous stats on)
                long after = SizeOf(cacheDir);
                U.Write(Path.Combine(dir, "session.json"), Json.Write(new Dictionary<string, object>
                {
                    ["build"] = build, ["started"] = started.ToString("s"), ["seconds"] = secs, ["exit_code"] = code, ["end"] = end, ["normal_end"] = NormalEnd(code),
                    ["build_fingerprint"] = BuildPrint.Of(exe), ["settings_ok"] = check?.Ok, ["settings_why"] = check?.Why,
                    ["shader_cache"] = cacheDir == null ? null : new Dictionary<string, object> { ["mb_before"] = cacheBefore < 0 ? (object)null : Math.Round(cacheBefore / 1048576.0, 1), ["mb_after"] = after < 0 ? (object)null : Math.Round(after / 1048576.0, 1) },
                    ["pc"] = PcState.Take("play " + build),
                }));
                Trim(Path.GetDirectoryName(logFile), build);
                return check;
            }
            catch (Exception e) { Diagnostics.Log("play record", e, build); return null; }
        }
        // Keeps the newest Keep logs (and their record folders) of one build.
        public static void Trim(string playDir, string build)
        {
            try
            {
                var rx = new System.Text.RegularExpressions.Regex("^" + System.Text.RegularExpressions.Regex.Escape(build) + @"-\d{8}-\d{6}\.log$");
                foreach (var old in new DirectoryInfo(playDir).GetFiles("*.log").Where(f => rx.IsMatch(f.Name)).OrderByDescending(f => f.Name).Skip(Keep))
                {
                    try { old.Delete(); } catch { }
                    try { var d = DirOf(old.FullName); if (Directory.Exists(d)) Directory.Delete(d, true); } catch { }
                }
                // (other logs there, the runtimes' and preloads', the newest 12)
                foreach (var old in new DirectoryInfo(playDir).GetFiles("*.log").Where(f => !System.Text.RegularExpressions.Regex.IsMatch(f.Name, @"-\d{8}-\d{6}\.log$")).OrderByDescending(f => f.LastWriteTimeUtc).Skip(12)) { try { old.Delete(); } catch { } }
            }
            catch { }
        }
    }
}
