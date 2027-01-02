// The Lab starting itself again, and a newer Lab program put in this one's place (see Update.cs).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Path = System.IO.Path;

namespace Ltl
{
    public partial class MainUi
    {
        bool installing;   // (an update's files are being put in place, in the background: no test, warm-up or game starts, no request is done and the window stays open until they are)
        void Restart()
        {
            Runner.Stop(); if (string.IsNullOrEmpty(updateWith)) { Reopen(); return; }
            // (a running program's file can be renamed, not overwritten: it steps aside and the new one takes its name)
            // (only the version before this one is kept: older ones go)
            var with = updateWith; installing = true; Runner.BeginCleanup("the update");
            Reads.Ask("the new program", () => SwapProgram(with), err =>
            {
                installing = false; if (err != null) U.Log(Lab.R("agent-log.txt"), $"{DateTime.Now:s} update failed, restarting as it was: {err}"); Reopen();
            });
        }
        void Reopen()
        {
            // (this very program: another exe in the folder may be an older one)
            try { OpenProgram(ProgramPath); win.Close(); }
            catch (Exception ex) when (updated) { Log("the new version could not be started: " + ex.Message); win.Close(); }   // (WatchUpdate offers the way back)
            catch (Exception ex) { restarting = false; Runner.Cleaning = false; U.Log(Lab.R("agent-log.txt"), $"{DateTime.Now:s} restart failed, the Test Lab goes on as it was: {ex.Message}"); EnsureRunner(false); }   // (never left half-restarted: no refresh, no tests)
        }

        // Puts a newer Test Lab program in this one's place. The new file is copied in full beside it first and checked; only
        // then do two renames in one folder swap them (a running program can be renamed, not overwritten), so a copy that fails
        // part-way (a full disk, a virus scanner holding the file) never leaves a broken program. The one before is kept as
        // .old-<time> until the new one runs. null: done; otherwise why nothing was changed.
        static readonly string ProgramPath = Process.GetCurrentProcess().MainModule.FileName;   // (read before any rename)
        internal static string SwapProgram(string newExe) => SwapProgram(newExe, out _);
        internal static string SwapProgram(string newExe, out string old)
        {
            old = null; var exe = ProgramPath; var folder = Path.GetDirectoryName(exe); var stem = Path.GetFileNameWithoutExtension(exe); var end = Path.GetExtension(exe);   // (none on Linux)
            var next = Path.Combine(folder, stem + ".new" + end);
            try
            {
                ForgetOld();
                File.Copy(newExe, next, true);
                if (Shell.VersionOf(next) == null || new FileInfo(next).Length != new FileInfo(newExe).Length) throw new Exception("the copied program is not whole");
                var kept = Path.Combine(folder, stem + $".old-{DateTime.Now:HHmmss}" + end);
                File.Move(exe, kept);
                try { File.Move(next, exe); } catch { File.Move(kept, exe); throw; }
                old = kept; return null;
            }
            catch (Exception ex) { try { File.Delete(next); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } return ex.Message; }
        }
        // Deletes the programs earlier updates replaced.
        internal static void ForgetOld()
        {
            try { foreach (var o in Directory.GetFiles(Path.GetDirectoryName(ProgramPath), Path.GetFileNameWithoutExtension(ProgramPath) + ".old-*" + Path.GetExtension(ProgramPath))) try { File.Delete(o); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
        }
        // What goes beside the program: its three texts, every licence (those of a part that is new in this version too: their makers
        // ask for it; on Linux they lie beside the program) and Data/App (never Settings.txt, builds, saves or results).
        internal static void CopyParts(string from, string here = null)
        {
            here ??= AppDomain.CurrentDomain.BaseDirectory;
            foreach (var name in PartsOf(from)) { var to = Path.Combine(here, name); Directory.CreateDirectory(Path.GetDirectoryName(to)); File.Copy(Path.Combine(from, name), to, true); }
        }
        // Those files, by their place in the folder (KeepParts keeps the old ones of the same).
        static List<string> PartsOf(string from) => new[] { "CHANGELOG.md", "README.txt", "AGENTS.md" }.Select(n => Path.Combine(from, n)).Where(File.Exists).Concat(Directory.GetFiles(from, "*LICENSE.txt"))
            .Concat(new[] { "font-licenses", Path.Combine("Data", "App") }.Select(d => Path.Combine(from, d)).Where(Directory.Exists).SelectMany(d => Directory.GetFiles(d, "*", SearchOption.AllDirectories))).Select(f => Path.GetRelativePath(from, f)).ToList();
        // At the start: the download an update came from (about 150 MB) is deleted. When this version came from it, its parts are
        // copied once more first: an update cut off after the program was swapped (a power cut) left the version before's.
        // (never in a preview: a download with its number is the finished version, not yet put in place)
        internal static void FinishUpdate()
        {
            if (Environment.GetEnvironmentVariable("LTL_PREVIEW") != null || OtherLab.Borrowed(Lab.Cache)) return;   // (a copy opened beside a Lab in use shares its caches: that download is the other's)
            try
            {
                var dir = Path.Combine(Lab.Cache, "LabUpdate"); var files = Path.Combine(dir, "files");
                if (Directory.Exists(files))
                {
                    var exe = Directory.GetFiles(files, Updates.Program, SearchOption.AllDirectories).FirstOrDefault();
                    if (exe != null && !Report.Preview && Shell.VersionOf(exe)?.ToString(3) == Report.Version) CopyParts(Path.GetDirectoryName(exe));
                    Directory.Delete(files, true);
                }
                var before = Path.Combine(dir, "before"); if (Directory.Exists(before)) Directory.Delete(before, true);   // (what Update.cs kept while it installed)
                foreach (var f in new[] { "update.zip", "update.tar.gz" }) File.Delete(Path.Combine(dir, f));
            }
            catch (DirectoryNotFoundException) { }   // (no update yet)
            catch (Exception e) { Diagnostics.Log("finish an update", e); }   // (kept: the next start tries again)
        }
        // Puts it back: the program kept as .old-* takes its name again (an install that could not finish).
        internal static void UnswapProgram(string old)
        {
            var exe = ProgramPath; var bad = Path.Combine(Path.GetDirectoryName(exe), Path.GetFileNameWithoutExtension(exe) + ".new" + Path.GetExtension(exe)); try { File.Delete(bad); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            File.Move(exe, bad); try { File.Move(old, exe); } catch { File.Move(bad, exe); throw; } try { File.Delete(bad); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
        }
    }
}
