// What a Play session leaves behind, beside its game log (Results\Internal\play\<build>-<time>.log): a folder of the same
// name with
//   settings.txt          exactly what was handed to the game
//   settings-check.json   what the game's log shows of it (SettingsCheck)
//   timeline.csv          one line a second while it was played: fps, memory, the card (PlayTimeline)
//   crash.txt             when it did not close normally: what Windows knows (Crash.Collect, as for a benchmark)
//   noticed.json          where what happened differs from what the Lab asked for (Noticed)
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
        // How a game ended, from its exit code: 1 and -1 are a close from outside (Task Manager, the Lab's stop) or the game's
        // own error exit. Linux: a program ended by a signal exits with 128 + the signal; asked to stop (SIGHUP 129, SIGINT
        // 130, SIGTERM 143) is a close from outside too; SIGKILL (137) can be Linux's out-of-memory killer, so it is not.
        // Windows: 0xC000013A is Ctrl+C, or its console window closed.
        public static bool NormalEnd(int code) => NormalEnd(code, Os.Name);
        internal static bool NormalEnd(int code, string system) => code == 0 || code == 1 || code == -1 || (system == "Linux" && (code == 129 || code == 130 || code == 143) || system == "Windows" && code == unchecked((int)0xC000013A));
        // The words after "with exit code N" in a session's ending.
        public static string Why(int code) => Why(code, Os.Name);
        internal static string Why(int code, string system)
        {
            if (code == 0) return "closed normally";
            if (code == 1 || code == -1) return "closed from outside, or by an error";
            if (NormalEnd(code, system)) return "closed from outside";
            var sign = system == "Linux" ? Crash.Signal(code) : $"0x{code:x8}";
            var words = sign == null ? null : Crash.CodeWords(sign);
            if (words != null && !words.StartsWith("crashed (")) return "the game " + words;
            return "not a normal close";
        }
        // The same with the game's own log: a build that called off its own start says why.
        public static string Why(int code, string logFile, int lines) => Crash.CalledOffLine(code, Crash.Tail(logFile, lines)) is string off ? $"{Crash.CalledOff}: {off}" : Why(code);
        // Not a crash: it closed normally, or the build called off its own start (end: the words of its ending).
        public static bool NoCrash(int code, string end, string system = null) => NormalEnd(code, system ?? Os.Name) || (end ?? "").Contains(Crash.CalledOff);
        // Crashes against the time played, as a player would say it; null: no crash, or nothing played. The rate needs two hours:
        // one crash in the first ten minutes is not "60 per 10 hours".
        public static string CrashRate(int crashes, long seconds)
        {
            if (crashes == 0 || seconds <= 0) return null;
            double h = seconds / 3600.0; var said = $"{crashes} crash{(crashes == 1 ? "" : "es")} in {(h < 1 ? $"{Math.Max(1, seconds / 60)} min" : U.F(h, h < 10 ? "0.0" : "0") + " h")}";
            return h < 2 ? said : said + $" ({U.F(10 * crashes / h, "0.0")} per 10 h)";
        }
        public static long SizeOf(string dir) { try { return Directory.Exists(dir) ? new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) : 0; } catch { return -1; } }

        // The graphics driver's own shader folder; -1: not told.
        public static long DriverCache() { try { return Os.Cards.Main() is Card c && Os.Cards.DriverCacheDirs(c).Length > 0 ? Os.Cards.DriverCacheBytes(c) : -1; } catch (Exception skipped) { Diagnostics.Skipped(skipped); return -1; } }

        public static SettingsCheck.Result Save(string build, string logFile, IList<string> settings, DateTime started, int secs, int code, string end, string exe, string tree, string cacheDir, long cacheBefore, long driverBefore = -1, string refused = null, bool again = false)
        {
            try
            {
                var dir = DirOf(logFile); Directory.CreateDirectory(dir);
                File.WriteAllLines(Path.Combine(dir, "settings.txt"), settings);
                var check = SettingsCheck.Save(dir, settings, logFile, build, 3, () => Os.Cards.ShaderHeap(exe)?.StartsWith("ok") == true);   // (the log's first three lines are the Lab's own)
                var played = PlayTimeline.Rows(dir);
                if (!NormalEnd(code)) Crash.Collect(Path.Combine(dir, "crash.txt"), build, exe, tree, started, new[] { logFile }, PlayTimeline.Sample(played), PlayTimeline.CommitPct(played), code, (refused == null ? new string[0] : new[] { RefusedAtStart.Line + refused }).Concat(PlayTimeline.Lines(played)));
                BugReport.FromCheck(check, build, exe, play: true); BugReport.FromCrash(Path.Combine(dir, "crash.txt"), build, exe, settings, logFile);   // (only when the person turned bug reports on)
                Stats.FromPlay(dir, build, settings, secs, code, end, check);   // (only when the person turned anonymous stats on)
                long after = SizeOf(cacheDir), driverAfter = driverBefore < 0 ? -1 : DriverCache();
                Dictionary<string, object> grew(long was, long now) => new Dictionary<string, object> { ["mb_before"] = was < 0 ? (object)null : Math.Round(was / 1048576.0, 1), ["mb_after"] = now < 0 ? (object)null : Math.Round(now / 1048576.0, 1) };
                U.Write(Path.Combine(dir, "session.json"), Json.Write(new Dictionary<string, object>
                {
                    ["build"] = build, ["started"] = started.ToString("s"), ["seconds"] = secs, ["exit_code"] = code, ["end"] = end, ["normal_end"] = NormalEnd(code), ["played"] = PlayTimeline.Said(played), ["last_two_minutes"] = PlayTimeline.Said(PlayTimeline.Last(played)),
                    ["build_fingerprint"] = BuildPrint.Of(exe), ["settings_ok"] = check?.Ok, ["settings_why"] = check?.Why,
                    ["shader_cache"] = cacheDir == null ? null : grew(cacheBefore, after), ["driver_cache"] = driverBefore < 0 ? null : grew(driverBefore, driverAfter),
                    ["pc"] = PcState.Take("play " + build),
                }));
                Noticed.OfPlay(dir, build, settings, logFile, check, refused, again);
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
                    try { old.Delete(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                    try { var d = DirOf(old.FullName); if (Directory.Exists(d)) Directory.Delete(d, true); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                }
                // (other logs there, the runtimes' and preloads', the newest 12)
                foreach (var old in new DirectoryInfo(playDir).GetFiles("*.log").Where(f => !System.Text.RegularExpressions.Regex.IsMatch(f.Name, @"-\d{8}-\d{6}\.log$")).OrderByDescending(f => f.LastWriteTimeUtc).Skip(12)) { try { old.Delete(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
            }
            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
        }
    }
}
