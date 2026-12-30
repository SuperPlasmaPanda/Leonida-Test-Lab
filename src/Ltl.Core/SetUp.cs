// A build of the Hustler family whose download holds neither its game program nor the parts it draws with, only a tool of its own that
// gets all of them ready: it makes the program from the player's own game, fetches Microsoft's and NVIDIA's files from their makers, and
// makes the shader pack (Vodka Continued's Native). Such a tool keeps what it made in %LOCALAPPDATA%. Known by what the tool can do, never by a name.
//   Tool       that tool, beside the one that makes the program; null: the build has none
//   ProgramIn  the program the Lab had made for a build of its Builds folder
//   Ready      what is there already: made for the Lab before, or by the build's own launcher (copied, nothing is downloaded)
//   Make       runs the tool, with a folder of the Lab's as its %LOCALAPPDATA%
// The build's own folder is only read. What was made goes to Data\Builds\<build>\made, so the build is played and tested from there.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    static class SetUp
    {
        const string Folder = "made", Note = "program.txt";
        internal const int RoomGb = 12;   // (its pack, the files it fetches and what it makes them from)

        static readonly Dictionary<string, string> tools = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        internal static string Tool(string maker)
        {
            var dir = Path.GetDirectoryName(maker);
            foreach (var f in Directory.GetFiles(dir, "*.exe").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                var fi = new FileInfo(f); if (f.Equals(maker, StringComparison.OrdinalIgnoreCase) || fi.Length >= 64 << 20) continue;
                var key = $"{fi.FullName}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}"; string known; lock (tools) if (!tools.TryGetValue(key, out known)) tools[key] = known = Does(File.ReadAllBytes(f)) ? "yes" : "";
                if (known != "") return f;
            }
            return null;
        }
        internal static bool Does(byte[] program)
        {
            var text = new ProgramText(program); return text.Which("pc-program", "--fetch", "LOCALAPPDATA").Count == 3 && text.First(new Regex(@"\bprepare(\|\w+)* <game folder>")) != null;
        }
        // The same for a program that can't start: whether the Lab can have its parts made. A folder is looked at once.
        static readonly Dictionary<string, bool> can = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        internal static bool CanMake(string exe, bool folder = false)
        {
            var dir = folder ? exe : Path.GetDirectoryName(exe) ?? ""; lock (can) if (can.TryGetValue(dir, out var known)) return known;
            bool it = false; try { it = Hustler.Maker(dir) is { } maker && Tool(maker.Tool) != null; } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return false; }
            lock (can) return can[dir] = it;
        }

        // ---------------- where it is ----------------
        // The folder of the build in Data\Builds: its own, or one with its name for a build that lies elsewhere.
        internal static string HomeOf(string tool)
        {
            if (Paths.In(tool, Lab.Builds)) return Path.Combine(Lab.Builds, U.BuildName(Path.GetDirectoryName(tool)));
            var name = Data.Clean(U.BuildName(Path.GetDirectoryName(tool))); var home = Path.Combine(Lab.Builds, name);
            for (int i = 2; Directory.Exists(home) && !Mine(home); i++) home = Path.Combine(Lab.Builds, name + "-" + i);
            return home;
            bool Mine(string dir) => U.First(Path.Combine(dir, Folder, Note)).Equals(tool, StringComparison.OrdinalIgnoreCase);
        }
        internal static bool IsMade(string dir) => Paths.In(dir ?? "", Lab.Builds) && Path.GetRelativePath(Lab.Builds, dir).Split('\\', '/') is { Length: > 2 } parts && parts[1].Equals(Folder, StringComparison.OrdinalIgnoreCase);
        public static string ProgramIn(string tree)
        {
            var note = Path.Combine(tree, Folder, Note); if (!File.Exists(note)) return null;
            var l = U.Lines(note); var exe = l.Length > 1 ? Path.Combine(tree, Folder, Paths.Local(l[1])) : null; return File.Exists(exe) ? exe : null;
        }
        // The finished programs a tool of this kind left in a folder: beside each lies the build's library, as it is in the download, and
        // <...>\current names the one in use.
        internal static string Finished(string root, string library)
        {
            if (!Directory.Exists(root)) return null; var all = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (var dir in Directory.EnumerateDirectories(root, "*", all).SelectMany(d => Directory.EnumerateDirectories(d, "*", all).Prepend(d)))
                try
                {
                    var current = Path.Combine(dir, "current"); if (!File.Exists(current) || new FileInfo(current).Length > 4096) continue;
                    var id = U.First(current).Trim(); if (!Regex.IsMatch(id, @"^[\w-]+$")) continue;
                    var own = Path.Combine(dir, id, Path.GetFileName(library)); if (!File.Exists(own) || new FileInfo(own).Length != new FileInfo(library).Length || StagedFile.Hash(own) != StagedFile.Hash(library)) continue;
                    if (Directory.GetFiles(Path.Combine(dir, id), "*.exe").FirstOrDefault(f => Hustler.Library(f) != null && Hustler.Lacks(f) == null) is string exe) return exe;
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Diagnostics.Skipped(e); }
            return null;
        }

        // Made already for the Lab, from this very download; else by the build's own launcher, on this PC: that one is copied. Null: not there.
        internal static string Ready(string tool, string library, string players = null)
        {
            var home = HomeOf(tool);
            if (ProgramIn(home) is string made && Hustler.Lacks(made) == null && Finished(Path.Combine(home, Folder), library) == made) return made;
            var theirs = Finished(players ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), library); if (theirs == null) return null;
            string from = Path.GetDirectoryName(theirs), work = Work(home), to = Path.Combine(work, "launcher", "copy", Path.GetFileName(from));
            var files = Directory.GetFiles(from, "*", SearchOption.AllDirectories); if (DiskRoom.Short(new[] { home }, DiskRoom.StartGb + (files.Sum(f => new FileInfo(f).Length) >> 30)) != null) return null;
            if (Directory.Exists(work)) Directory.Delete(work, true);
            foreach (var f in files) { var at = Path.Combine(to, Path.GetRelativePath(from, f)); Directory.CreateDirectory(Path.GetDirectoryName(at)); File.Copy(f, at); }
            File.WriteAllText(Path.Combine(work, "launcher", "copy", "current"), Path.GetFileName(from) + "\n");
            return Keep(home, tool, library);
        }

        // (made beside it, in a folder no list shows, and moved when it is whole. One that failed stays: the next try needs no second download)
        internal static string Work(string home) => Path.Combine(Lab.Builds, "_making-" + U.Leaf(home));
        internal static string Keep(string home, string tool, string library)
        {
            var work = Work(home); if (Finished(work, library) is not string exe) return null;
            U.Write(Path.Combine(work, Note), tool + "\r\n" + Path.GetRelativePath(work, exe) + "\r\n");
            var to = Path.Combine(home, Folder); Directory.CreateDirectory(home); if (Directory.Exists(to)) Directory.Delete(to, true);   // (the Lab's own, of an earlier version of the build)
            for (int i = 0; ; i++) try { Directory.Move(work, to); break; } catch (IOException) when (i < 10) { System.Threading.Thread.Sleep(500); }   // (a virus scanner still reads it)
            Data.ForgetPrograms(); return ProgramIn(home);
        }

        public static string Question(string build, bool nvidia) => $"{build} makes its game program on your PC, from your own copy of the game, with its own tool. For that it needs files that are not in its download.\n\n"
            + "What will be downloaded, by the build's tool:\n  •  Microsoft's Direct3D 12 files, from nuget.org\n" + (nvidia ? "  •  NVIDIA's DLSS and Streamline files, from NVIDIA's own GitHub page\n" : "")
            + $"\nThat is {(nvidia ? "about 300 MB" : "about 35 MB")} for Vodka Continued 1.1.4. Then it makes the shader files from your game, which can take long and uses the whole processor. About {RoomGb} GB must be free.\n\n"
            + "Everything goes into the Lab's own folder. The build's folder and your game are only read. Nothing is downloaded unless you agree.";

        // The tool's own words of a run that failed: its last line but the advice to use the other renderer.
        internal static string Why(string said)
        {
            var lines = said.Split('\n', '\r').Select(l => l.Trim()).Where(l => l != "" && !l.StartsWith("Native launch stopped", StringComparison.Ordinal)).ToList(); var last = lines.LastOrDefault() ?? "its tool said nothing";
            return last.Length > 300 ? last.Substring(0, 300) : last;
        }
    }

    public static partial class Runner
    {
        // The build's program with all its parts, made by its own tool if need be. Null: it isn't there, and the run's status says why.
        static string MadeWhole(Run r, string tool, string library)
        {
            if (!Lab.GameOk(Lab.GameDir)) { r.Done("not run: " + Engine.Victory.Missing); return null; }
            var build = U.PrettyFull(U.BuildName(Path.GetDirectoryName(tool))); r.Progress("Looking for the build's finished program", 2);
            if (SetUp.Ready(tool, library) is string ready) return ready;
            bool nvidia = Os.Cards.Main()?.Vendor == "nvidia"; var home = SetUp.HomeOf(tool); var work = SetUp.Work(home);
            if (DiskRoom.Short(new[] { Lab.Builds }, SetUp.RoomGb) is string noRoom) { r.Done("not run: " + noRoom); return null; }
            if (!r.Has("FETCH_OK=1") && !LabScreen.Now.AskFetch("Get " + build + " ready", SetUp.Question(build, nvidia)))
            { r.Done($"not run: {build} needs files from Microsoft{(nvidia ? " and NVIDIA" : "")} that are not in its download, and getting them was not agreed to (agree when asked, or add FETCH_OK=1 to the test)"); return null; }
            Directory.CreateDirectory(work); string log = Lab.R("build-setup.log"), err = Lab.R("build-setup.err"), said = ""; IChild child = null; double t0 = Clock;
            Event($"{r.Label}: getting {build} ready with its own tool ({Path.GetFileName(tool)} prepare{(nvidia ? " --nvidia" : "")} --fetch)");
            try
            {
                BugReport.ToolStarted(Lab.R("build-setup"), tool, $"prepare <the game's folder>{(nvidia ? " --nvidia" : "")} --fetch");
                var env = new Dictionary<string, string> { ["LOCALAPPDATA"] = work, ["APPDATA"] = work };
                child = Os.Processes.StartTracked(tool, $"prepare \"{Paths.Bare(Lab.GameDir)}\"{(nvidia ? " --nvidia" : "")} --fetch", Path.GetDirectoryName(tool), log, err, EnvBlock.With(env));
                while (!child.HasExited)
                {
                    Sleep(2000); var line = U.Tail(log, 1).LastOrDefault()?.Split('\r').LastOrDefault(l => l.Trim() != "")?.Trim() ?? "";
                    r.Progress($"Getting the build ready with its own tool, {(Clock - t0) / 60:0} min{(line == "" ? "" : ": " + (line.Length > 90 ? line.Substring(0, 90) : line))}", 3);
                    if ((Clock - t0) / 60 > 180) { Os.Processes.EndTree(child.Id); r.Done("not run: the build's own tool was still getting it ready after 3 hours"); return null; }
                    if (DiskRoom.Short(new[] { Lab.Builds }, DiskRoom.StopGb) is string full) { Os.Processes.EndTree(child.Id); r.Done("not run: stopped getting the build ready: " + full); return null; }
                }
                said = U.Read(log) + "\n" + U.Read(err); BugReport.ToolEnded(Lab.R("build-setup"), $"ended by itself with exit code {child.ExitCode} after {(Clock - t0) / 60:0.0} min");
                if (child.ExitCode == 0 && SetUp.Keep(home, tool, library) is string exe) { Event($"{r.Label}: {build} is ready, after {(Clock - t0) / 60:0.0} min"); return exe; }
                r.Done($"not run: the build's own tool could not get it ready: {SetUp.Why(said)} (all it said: {Path.GetFileName(log)} and {Path.GetFileName(err)})"); return null;
            }
            catch (StopRunner) { if (child != null && !child.HasExited) Os.Processes.EndTree(child.Id); throw; }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is System.ComponentModel.Win32Exception) { if (child != null && !child.HasExited) Os.Processes.EndTree(child.Id); r.Done("not run: the build could not be got ready: " + e.Message); return null; }
            finally { child?.Dispose(); }
        }
    }
}
