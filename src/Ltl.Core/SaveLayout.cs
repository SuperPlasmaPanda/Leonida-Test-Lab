// The Lab's saves, given to a build that keeps saves in a layout of its own.
//
// The Lab's "Benchmark save" and "My save" have the layout of the VIctory family: 7952987A/saves (the game's containers) and
// 7952987A/storage (the game's own files, such as its settings). A build with another layout names, in its pack, its own command
// that turns such saves into its layout (saves_convert), and where in its save folder both belong (saves_into, storage_into).
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class SaveLayout
    {
        // Adds the build's own layout beside the Lab's in this save folder. What is already there in the build's layout stays: a person's
        // newer saves are never replaced. Answers null when it is done or not needed, otherwise why not.
        internal static string Make(Engine eng, string exe, string folder)
        {
            if (eng == null || eng.SavesConvert == "") return null;
            var from = Path.Combine(folder, "7952987A"); var into = Path.Combine(folder, eng.SavesInto); var storage = Path.Combine(folder, eng.StorageInto);
            try
            {
                if (Directory.Exists(Path.Combine(from, "saves")) && !Filled(into))
                {
                    var made = into + ".converting"; if (Directory.Exists(made)) Directory.Delete(made, true); if (Directory.Exists(into)) Directory.Delete(into, true);
                    var command = eng.SavesConvert.Replace("{saves}", Path.Combine(from, "saves")).Replace("{into}", made);
                    var said = Run(exe, command, out bool ended); if (!ended) return "the build's own save converter did not finish: " + said;
                    if (!Filled(made)) return "the build's own save converter made nothing" + (said == "" ? "" : ": " + said);
                    Directory.Move(made, into);
                }
                if (eng.StorageInto != "" && Directory.Exists(Path.Combine(from, "storage")) && !Filled(storage)) U.CopyDir(Path.Combine(from, "storage"), storage);
                return null;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is System.ComponentModel.Win32Exception) { return e.Message; }
        }
        static bool Filled(string folder) => Directory.Exists(folder) && Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Any();
        // (its words, on one line, for the log)
        static string Run(string exe, string arguments, out bool ended)
        {
            ended = false;
            using (var p = Process.Start(new ProcessStartInfo(exe, arguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Path.GetDirectoryName(exe) }))
            {
                var o = p.StandardOutput.ReadToEndAsync(); var e = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(60000)) { try { p.Kill(true); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { } return "it did not end within a minute"; }
                ended = true;
                var words = (o.Result + " " + e.Result).Replace('\0', ' ').Replace("\r", "").Replace('\n', ' ').Trim(); return (p.ExitCode == 0 ? "" : "code " + p.ExitCode + ", ") + (words.Length > 300 ? words.Substring(words.Length - 300) : words);
            }
        }
    }
}
