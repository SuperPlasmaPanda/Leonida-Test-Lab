// A build that closes at its start because it doesn't know an option or a setting the Lab gave it: which one, by the build's own words.
// The Lab leaves that one out, starts the build once more, and remembers it for this version of the program.
//   In        the option or setting the last lines refuse; null: nothing says so clearly (a crash, a person who closed it)
//   Remember  kept for the program as it is now (path|size|date), so an update is asked anew
//   For       what this program refused before
//   LeaveOut  taken out of the arguments (with its value) and the settings. Never the game itself and never a folder: a build without
//             the Lab's save folder would take the person's own saves
//   Matters   why a test without it is not like the others; null: it is
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    static class RefusedAtStart
    {
        internal const string Line = "refused at its start: ";   // (in a crash record)
        internal const int StartSeconds = 60;   // (a refusal comes before anything is drawn)
        static string Kept => Path.Combine(Lab.AppDir, "left-out.txt");
        static readonly object keeping = new object();
        static readonly Regex Words = new Regex(@"(?i)\b(unexpected|unrecogni[sz]ed|unknown|unsupported|invalid) (command[- ]line )?(argument|option|flag|switch|parameter|setting|(environment )?variable|value)s?\b|\b(is|are) (no longer (read|supported|accepted|used|a (setting|option))|not (a (known|valid|recogni[sz]ed) \w+|recogni[sz]ed|known|supported|accepted|understood|allowed))\b");
        static readonly Regex OnlyTold = new Regex(@"\b(WARN|WARNING|INFO|DEBUG|TRACE)\b|(?i)\b(ignored|ignoring)\b");   // (the build went on after such a line)
        static readonly Regex Parts = new Regex(@"(?:""[^""]*""|[^\s""])+");
        static string Name(string part) => part.Split('=')[0];
        // The build's own options among the arguments: what stands after "--" is the game's.
        static List<string> Options(string args) => Parts.Matches(args ?? "").Select(m => m.Value).TakeWhile(a => a != "--").Where(a => a.StartsWith("--")).Select(Name).ToList();
        internal static bool Fixed(string name) => name == "--execute" || Regex.IsMatch(name, "(?i)(^|[-_])(DIR|HOME|PATH|FILE|FOLDER|ROOT|SAVE|SAVES)$");

        // given: the names of the settings the Lab passed. code: null when it is not known.
        internal static string In(int? code, double secs, bool drew, IEnumerable<string> last, string args, IEnumerable<string> given)
        {
            if (code == null || code <= 0 || code > 255 || secs > StartSeconds || drew || Os.Name == "Linux" && Crash.Signal(code.Value) != null) return null;
            var names = Options(args).Concat(given ?? new string[0]).Distinct().ToList();
            foreach (var line in SettingsCheck.Plain(last.ToArray()).Reverse().Take(24).Where(l => Words.IsMatch(l) && !OnlyTold.IsMatch(l)))
            {
                // (the first one it names: "X_DATA_DIR is no longer read: X_HOME names the whole folder")
                var said = names.Select(n => (n, at: Regex.Match(line, @"(?<![\w-])" + Regex.Escape(n) + @"(?![\w-])"))).Where(x => x.at.Success).OrderBy(x => x.at.Index).Select(x => x.n).FirstOrDefault();
                if (said != null) return said;
            }
            return null;
        }

        static string KeyOf(string exe) { var f = new FileInfo(exe); return $"{f.FullName}|{f.Length}|{f.LastWriteTimeUtc.Ticks}|"; }
        internal static List<string> For(string exe)
        {
            try { lock (keeping) { if (!File.Exists(exe)) return new List<string>(); var key = KeyOf(exe); return U.Lines(Kept).Where(l => l.StartsWith(key, StringComparison.OrdinalIgnoreCase)).Select(l => l.Substring(key.Length).Trim()).Where(n => n != "" && !Fixed(n)).Distinct().ToList(); } }
            catch (Exception e) { Diagnostics.Log("read what a build refused", e); return new List<string>(); }
        }
        // false: it is not left out, so another start would end the same way (a folder, one left out already, a full disk).
        internal static bool Remember(string exe, string name)
        {
            if (name == null || Fixed(name) || For(exe).Contains(name)) return false;
            try { lock (keeping) { Directory.CreateDirectory(Lab.AppDir); File.AppendAllText(Kept, KeyOf(exe) + name + "\r\n"); return true; } }
            catch (Exception e) { Diagnostics.Log("keep what a build refused", e); return false; }
        }

        internal static string LeaveOut(IEnumerable<string> names, string args, params IDictionary<string, string>[] settings)
        {
            var parts = Parts.Matches(args ?? "").Select(m => m.Value).ToList(); bool cut = false;
            foreach (var n in names.Where(n => !Fixed(n)))
                if (!n.StartsWith("--")) foreach (var s in settings) s.Remove(n);
                else for (int i = 0; i < parts.Count && parts[i] != "--"; i++)
                    if (Name(parts[i]) == n)
                    {
                        // (the word after it is its value, unless that is another option or a file: the game's)
                        bool value = parts[i] == n && i + 1 < parts.Count && !parts[i + 1].StartsWith("-") && !Regex.IsMatch(parts[i + 1], @"[\\/]|(?i)\.exe""?$");
                        parts.RemoveRange(i, value ? 2 : 1); i--; cut = true;
                    }
            return cut ? string.Join(" ", parts) : args ?? "";
        }

        internal static string Matters(IEnumerable<string> names, IEnumerable<string> test)
        {
            var own = (test ?? new string[0]).Select(QueueCheck.Key).Where(k => k != null).ToHashSet();
            foreach (var n in names ?? new string[0])
            {
                string what = RunnerCap(n) ? "the fps limit off" : FrameGenOff.Key(n) ? "frame generation off" : Regex.IsMatch(n, "UPSCAL|DLSS|FSR|XESS|RAY_RECON|(RENDER|RESOLUTION)_SCALE|RESOLUTION$") ? "the upscaler and picture size of every test"
                    : TestBlur.Is(n) ? "motion blur off" : Regex.IsMatch(n, "ROUTE|BENCH|SCRIPT|SEED|DETERMIN") ? "the same cars and people as in every test" : own.Contains(n) ? "a setting this test asked for" : null;
                if (what != null) return $"this build refuses {n}, so the Lab could not give it {what}";
            }
            return null;
        }
        static bool RunnerCap(string n) => Community.CapName(n) || Runner.CapKey(n);
        // The one line a person reads.
        internal static string Said(string name, bool again) => $"This build doesn't know {name}, which the Lab gave it. " + (again ? "The Lab starts it again without it." : Fixed(name) ? "The Lab can't leave that out." : "The Lab leaves it out from the next start on.");
    }
}
