// A build of the Hustler family whose download holds neither its game program nor the parts it draws with, only a tool of its own that
// gets all of them ready: it makes the program from the player's own game, fetches Microsoft's and NVIDIA's files from their makers, and
// makes the shader pack (Vodka Continued's Native). Such a tool keeps what it made in %LOCALAPPDATA%. Known by what the tool can do, never by a name.
//   Tool       that tool, beside the one that makes the program; null: the build has none
//   ProgramIn  the program the Lab had made for a build of its Builds folder
//   Ready      what is there already: made for the Lab before, or by the build's own launcher (copied, nothing is downloaded)
//   InPlace    the one the build's own launcher made, with its shaders: what Play starts
//   Shaders    gives the Lab's own copy the launcher's shaders, for tests and warm-ups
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
        // The tool a program was made with, in the build's download; null: another program.
        internal static string MadeFrom(string exe)
        {
            if (!IsMade(Path.GetDirectoryName(exe))) return null; var tree = Path.Combine(Lab.Builds, Path.GetRelativePath(Lab.Builds, exe).Split('\\', '/')[0]);
            return string.Equals(ProgramIn(tree), exe, StringComparison.OrdinalIgnoreCase) && U.First(Path.Combine(tree, Folder, Note)).Trim() is { Length: > 0 } tool ? tool : null;
        }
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

        // The one the build's own launcher or its tool made on this PC: in the launcher's folder for what can be made again, or in %LOCALAPPDATA%.
        static string Theirs(string tool, string library, string players = null)
        {
            if (players != null) return Finished(players, library);
            try { if (LauncherSettings.Folders(tool, true)?.Cache is string cache && Finished(cache, library) is string exe) return exe; } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is System.Text.Json.JsonException || e is ArgumentException) { Diagnostics.Skipped(e); }
            return Finished(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), library);
        }
        // Play starts the launcher's own program, with the launcher's shader folder, when its shaders are finished there: nothing is copied, and
        // nothing is put beside it, as it isn't the Lab's. A test puts its add-on beside the program, so it runs the Lab's copy, with a copy of
        // those shaders (Shaders). ownCache: the shaders of that copy; the fuller one counts.
        internal static (string Exe, string Cache)? InPlace(string exe, string ownCache, string players = null)
        {
            if (MadeFrom(exe) is not string tool || Theirs(tool, Hustler.Library(exe), players) is not string theirs) return null;
            var cache = CacheOf(theirs); int done = Done(cache); return done >= Hustler.Whole && done >= Done(ownCache) ? (theirs, cache) : null;
        }
        static string CacheOf(string finished) => Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(finished)), "cache");
        // How many shaders are finished in a cache folder. The game writes them down in two ways (render/finished.rs and prepare.rs of Vodka
        // Continued 1.1.4): finished-*.bin has 16 bytes for each, but it doesn't grow in every run. When nothing is missing any more, ready-*.bin
        // says so: "HPCDONE" and a digit, 16 bytes of what it was true for, and how long pipelines.list was then (64 bytes and 48 for each).
        static int Done(string cache)
        {
            var dir = Path.Combine(cache, "pipelines", "pc"); if (!Directory.Exists(dir)) return 0;
            int n = Directory.GetFiles(dir, "finished-*.bin").Select(f => (int)(new FileInfo(f).Length / 16)).DefaultIfEmpty().Max();
            var list = new FileInfo(Path.Combine(dir, "pipelines.list")); if (!list.Exists) return n;
            foreach (var f in Directory.GetFiles(dir, "ready-*.bin"))
            {
                var b = Start(f, 32); if (b.Length < 32 || !System.Text.Encoding.ASCII.GetString(b, 0, 7).Equals("HPCDONE", StringComparison.Ordinal)) continue;
                long then = BitConverter.ToInt64(b, 24); if (then > 64 && then <= list.Length) n = Math.Max(n, (int)Math.Min((then - 64) / 48, int.MaxValue));
            }
            return n;
        }
        static byte[] Start(string file, int bytes)
        {
            using var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); var b = new byte[bytes]; int n = s.ReadAtLeast(b, bytes, false); return n == bytes ? b : b.Take(n).ToArray();
        }
        // The launcher's shaders for the Lab's copy of the program, in place of its own if those are fewer (a set somebody stopped halfway). The lists
        // of what is finished come along: Windows and the driver keep the finished code itself, and Vodka Continued 1.1.4 was seen to be given the same
        // folder of Windows' for a copy of its program elsewhere. The game compares each list with that folder, its card and driver, and does again
        // what doesn't fit. Null: nothing was copied.
        internal static string Shaders(string exe, string ownCache, string players = null)
        {
            if (MadeFrom(exe) is not string tool || Theirs(tool, Hustler.Library(exe), players) is not string theirs || !Hustler.Listed(theirs, CacheOf(theirs)) || !Fuller(CacheOf(theirs), ownCache)) return null;
            string from = Path.Combine(CacheOf(theirs), "pipelines"), to = Path.Combine(ownCache, "pipelines"), part = to + ".part", old = to + ".old";
            var files = Directory.GetFiles(from, "*", SearchOption.AllDirectories); long bytes = files.Sum(f => new FileInfo(f).Length);
            if (DiskRoom.Short(new[] { Path.GetDirectoryName(ownCache) }, DiskRoom.StartGb + (bytes >> 30)) != null) return null;
            foreach (var d in new[] { part, old }) if (Directory.Exists(d)) Directory.Delete(d, true);
            foreach (var f in files) { var at = Path.Combine(part, Path.GetRelativePath(from, f)); Directory.CreateDirectory(Path.GetDirectoryName(at)); File.Copy(f, at); }
            if (Directory.Exists(to)) Directory.Move(to, old);
            try { Directory.Move(part, to); } catch when (Directory.Exists(old)) { Directory.Move(old, to); throw; }
            if (Directory.Exists(old)) Directory.Delete(old, true);
            return $"{files.Length} files, {bytes >> 20} MB";
        }
        // Whether the launcher's shader folder has clearly more finished than the Lab's: a few more are made in less time than copying takes.
        // pipelines.list begins with the card and its driver: two that differ there are of two drivers, and the newer counts.
        static bool Fuller(string theirs, string ours)
        {
            int done = Done(theirs); if (done == 0) return false; FileInfo list(string cache) => new FileInfo(Path.Combine(cache, "pipelines", "pc", "pipelines.list")); FileInfo a = list(theirs), b = list(ours);
            if (a.Exists && b.Exists && !Start(a.FullName, 64).SequenceEqual(Start(b.FullName, 64))) return a.LastWriteTimeUtc > b.LastWriteTimeUtc;
            return done > Done(ours) * 1.02 + 100;
        }

        // Made already for the Lab, from this very download; else by the build's own launcher, on this PC: that one is copied. Null: not there.
        internal static string Ready(string tool, string library, string players = null)
        {
            var home = HomeOf(tool);
            if (ProgramIn(home) is string made && Hustler.Lacks(made) == null && Finished(Path.Combine(home, Folder), library) == made) return made;
            var theirs = Theirs(tool, library, players); if (theirs == null) return null;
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

        // Asked once for all tests that waited together: a warm-up and the test behind it would ask the same twice. queued: when this one was put
        // in line; a no said before that counts no longer, as the person started it after saying so.
        static readonly Dictionary<string, DateTime> refused = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        internal static bool MayFetch(string tool, DateTime queued, Func<bool> ask)
        {
            lock (refused) if (refused.TryGetValue(tool, out var no) && queued <= no) return false;
            if (ask()) return true;
            lock (refused) refused[tool] = DateTime.UtcNow; return false;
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
            if (!r.Has("FETCH_OK=1") && !SetUp.MayFetch(tool, r.Queued, () => LabScreen.Now.AskFetch("Get " + build + " ready", SetUp.Question(build, nvidia))))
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
