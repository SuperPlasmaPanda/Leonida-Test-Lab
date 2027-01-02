// Builds of the Hustler family: the game's own program, made into one Windows starts by itself. All of the build's code is in a
// library beside it. So they differ from every other kind in four ways, each seen to here for the whole family, by what the
// files are and never by a build's name:
//   Library    what such a program is known by (its section .pcdata, which names that library), and the library with the build's
//              settings in it. A build that renames its files or its settings is still found
//   Make       a download can't hold that program (it is the player's own game), only the tool that makes it. The Lab runs the tool
//   Lacks      parts that come from another download, named before a start that would fail
//   Give       the game takes its settings files (env.ini, options.ini) over what it is started with. What the Lab sets is added
//              to the end of env.ini while the game runs, where it counts most, and TakeBack takes it out again
// What it is started with is in Engine (OwnProgram), GameStart.cs and TestEnv.cs. Windows only, as these builds are.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Ltl
{
    static class Hustler
    {
        // ---------------- which program is one ----------------
        static readonly Dictionary<string, string> libraries = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), prefixes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // The library beside a program of this family, which is all of the build's own code; null: the program is of another kind.
        public static string Library(string exe)
        {
            try
            {
                var fi = new FileInfo(exe ?? ""); if (!fi.Exists) return null;
                var key = fi.FullName + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks; string known;
                lock (libraries) if (libraries.TryGetValue(key, out known) && (known == null || File.Exists(known))) return known;
                var kept = Section(fi.FullName, ".pcdata"); known = kept != null ? Named(kept, fi.DirectoryName) : null;
                // (a program without its library is looked at again: the library may still be unpacked)
                if (kept == null || known != null) lock (libraries) libraries[key] = known;
                return known;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException) { return null; }
        }
        // The library beside it that these bytes name, and that reads settings (<PREFIX>_GAME_DIR).
        static string Named(byte[] program, string folder) => Directory.GetFiles(folder, "*.dll").OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(f => program.AsSpan().IndexOf(Encoding.ASCII.GetBytes(Path.GetFileName(f))) >= 0 && new FileInfo(f).Length < 500L << 20 && PrefixOf(f) != "");
        internal static string PrefixOf(string library)
        {
            var fi = new FileInfo(library); var key = fi.FullName + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks; lock (prefixes) if (prefixes.TryGetValue(key, out var known)) return known;
            var read = Engine.SettingsPrefix(new ProgramText(library)); lock (prefixes) return prefixes[key] = read;
        }

        // Where a Windows program's headers say what the Lab asks of them: its size in memory, and one section's bytes. Null: no such.
        static (uint Size, uint At, uint Length)? Headers(FileStream f, string section)
        {
            var head = new byte[4096]; int n = f.ReadAtLeast(head, head.Length, false); uint U32(int at) => at >= 0 && at + 4 <= n ? BitConverter.ToUInt32(head, at) : 0;
            int pe = (int)Math.Min(U32(60), 4096); if (n < 64 || head[0] != 'M' || head[1] != 'Z' || U32(pe) != 0x4550) return null;
            int count = (int)(U32(pe + 6) & 0xFFFF), table = pe + 24 + (int)(U32(pe + 20) & 0xFFFF); uint size = U32(pe + 24 + 56);
            for (int i = 0, at = table; section != null && i < count && at + 40 <= n; i++, at += 40)
                if (Encoding.ASCII.GetString(head, at, 8).TrimEnd('\0') == section) return (size, U32(at + 20), U32(at + 16));
            return section == null ? (size, 0u, 0u) : null;
        }
        static byte[] Section(string exe, string name)
        {
            using var f = File.OpenRead(exe); if (Headers(f, name) is not { } s || s.Length > 16 << 20 || s.At + (long)s.Length > f.Length) return null;
            var b = new byte[s.Length]; f.Position = s.At; f.ReadExactly(b); return b;
        }
        // How much room the program takes in memory, by its headers (0: not a Windows program). The flight add-on knows the game by it.
        public static uint ImageSize(string exe) { using var f = File.OpenRead(exe); return Headers(f, null)?.Size ?? 0; }

        // How the Lab starts one: its library's settings names, everything in the environment, and the game's own argument.
        internal static Engine Kind(string name, string env) =>
            new Engine { OwnProgram = true, Name = Path.GetFileNameWithoutExtension(name).ToLowerInvariant(), Shown = "Hustler", Exe = name, Exes = new[] { name }, Env = env, Run = StraightIn.Argument + " {args}", Save = env + "DATA_DIR",
                // (no question about another build's saves at the first start, and as much unpacked game data kept as its own start file says)
                Defaults = new[] { env + "FIDELITY_DIR=none", env + "DSTORAGE_CACHE_GB=15" },
                // (its own reading of a PlayStation pad, which the stand-in for a controller does not cover)
                // (and no question to the internet for a newer version while a test runs)
                // (nor Windows' question for administrator rights, for more shader room in NVIDIA's driver: LarpSandwich from 0.2.2 on waits a
                // minute for the answer, and a test's save is a new copy each time, so it would ask in every test. In Play it asks once, as its makers want.
                // NV_HEAP_OFFER: the same question in Darner, Visix and Anachronic)
                InTests = new[] { env + "SKIP_BINK=1", env + "DUALSENSE=0", env + "UPDATE_CHECK=0", env + "DRIVER_ROOM=0", env + "NV_HEAP_OFFER=0" }, Note = "The game's own program made for Windows (Hustler), recognised from what it is (" + env + " settings)" };

        // The folders and the console it is started with, all by settings: it takes no game path and no --console. home: the build's cache folder.
        // play: only for a test, the person's Play settings of the build. Where those keep its cache, a test looks too: that is where Warm up put
        // the shaders. Its own files are apart from Play's: a build may keep saves and settings there.
        // shaders: another cache folder than the Lab's (SetUp.InPlace).
        // The rest only for a build that knows the setting: a folder for its own files (it would be on C: otherwise), and NVIDIA's files
        // beside the program, which the build's own launcher tells it of: some leave DLSS off without that word (none there: DlssFile).
        public static IEnumerable<(string Name, string Value)> Folders(Engine kind, string exe, string home, string console, IReadOnlyDictionary<string, string> play = null, string shaders = null)
        {
            var cache = shaders ?? (play != null && play.TryGetValue(kind.Env + "CACHE_DIR", out var own) && own != "" ? own : Path.Combine(home, "hustler"));
            bool knows(string name) => ExeWords.Names(exe, kind.Env + name, true);
            // (no list of its shaders yet: it would open a window of its own first, wait for a click there and start itself again behind it.
            //  Without that look it goes straight into the game and writes the list as it plays: Listed)
            if (knows("PC_RENDER_PREPARE") && !Listed(exe, cache)) yield return (kind.Env + "PC_RENDER_PREPARE", "0");
            yield return (kind.Env + "GAME_DIR", Lab.GameDir); yield return (kind.Env + "CACHE_DIR", cache);
            if (Pack(exe) is string pack && Path.GetDirectoryName(pack) != Path.GetDirectoryName(exe)) yield return (kind.Env + "PC_RENDER_PACK", pack);
            if (!string.IsNullOrEmpty(console)) yield return (kind.Env + "CONSOLE", console);
            if (knows("HOME")) yield return (kind.Env + "HOME", Path.Combine(home, play == null ? "home" : "test home"));
            // (an engine made beside an older one of the same build, Xiaohu Native: it refuses to start when both are told the same save folder, and
            //  the older one goes by VICTORY_DATA_DIR before its own name. That one isn't started here, so it is told an empty folder of its own)
            if (Regex.Match(kind.Env, "^([A-Z0-9]+_)NATIVE_$") is { Success: true } beside && ExeWords.Names(exe, beside.Groups[1].Value + "DATA_DIR", true))
                foreach (var its in new[] { beside.Groups[1].Value, "VICTORY_" }) yield return (its + "DATA_DIR", Path.Combine(home, "other engine"));
            string holds(string file, params string[] folders) => folders.Select(f => Path.Combine(Path.GetDirectoryName(exe), f)).FirstOrDefault(d => File.Exists(Path.Combine(d, file)));
            foreach (var (folder, on, path) in new[] { (holds(DlssFile.Name, "dlss") ?? DlssFile.For(exe, kind.Env), "PC_DLSS", DlssFile.Setting), (holds("sl.interposer.dll", "streamline", "dlss"), "PC_STREAMLINE", "STREAMLINE_DIR") })
            {
                if (folder == null) continue;
                if (knows(on)) yield return (kind.Env + on, "1"); if (knows(path)) yield return (kind.Env + path, folder);
            }
        }
        // Whether the list of what its shader warm-up makes is there: it came with the build (render.pipelines), or the build wrote it on this PC,
        // in its cache folder, while it was in the world. That one is whole when the build says so, or with so many in it (its own rule:
        // the game makes some 60,000 before its menu and 84,000 with a world).
        static bool ListBeside(string exe) => new[] { "render.pipelines", "render.pipelines.zlib" }.Any(f => File.Exists(Path.Combine(Path.GetDirectoryName(exe), f))); // (packed: VCRR Native 0.7.3)
        internal static bool Listed(string exe, string cache)
        {
            if (ListBeside(exe)) return true; if (string.IsNullOrEmpty(cache)) return false;
            var own = Path.Combine(cache, "pipelines", "pc"); try { return File.Exists(Path.Combine(own, "collected.txt")) || Counted(Path.Combine(own, "created.bin")) >= Whole; } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return false; }
        }
        internal const int Whole = 70000;
        // How many are in it: behind a mark of 8 bytes, each one behind its length.
        internal static int Counted(string list)
        {
            if (!File.Exists(list)) return 0; using var f = new FileStream(list, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); using var b = new BinaryReader(f);
            if (f.Length < 8 || Encoding.ASCII.GetString(b.ReadBytes(8)) != "VICPSOS1") return 0;
            int n = 0; while (f.Position + 4 <= f.Length) { long next = f.Position + 4 + b.ReadUInt32(); if (next > f.Length) break; f.Position = next; n++; }
            return n;
        }
        // Its shader warm-up: with this setting it makes every shader, on so many threads (ShaderThreads.cs), and ends.
        public static string WarmUp(Engine kind) => kind.Env + "PC_RENDER_COMPILE";
        // What it is started with for that: also its usual log, which says how far it is (a build's own "warnings only" would leave no progress to show).
        public static IEnumerable<(string Name, string Value)> WarmUpWith(Engine kind) => new[] { (WarmUp(kind), ShaderThreads.Fit(withGame: false).ToString()), (kind.Env + "LOG", "info"), (kind.Env + "DRIVER_ROOM", "0"), (kind.Env + "NV_HEAP_OFFER", "0") };
        public static bool CanWarmUp(string exe) => Library(exe) != null && Engine.OfExe(exe) is { } kind && ExeWords.Has(exe, WarmUp(kind), true);

        // Is this running program a warm-up? Told by what it was started with: a person can start the game without any argument too.
        internal static bool IsWarmUp(string exe, string[] environment) => CanWarmUp(exe) && Engine.OfExe(exe) is { } kind && environment?.Any(l => l.StartsWith(WarmUp(kind) + "=", StringComparison.OrdinalIgnoreCase) && !l.EndsWith('=')) == true;

        // ---------------- making the program ----------------
        // The tool in a build's folder that makes its program, and the library it makes it for; null: there is none.
        public static (string Tool, string Library)? Maker(string tree)
        {
            if (Os.Name != "Windows" && !AnySystem || !Directory.Exists(tree ?? "")) return null;
            foreach (var f in LauncherCopy.FilesOf(tree).Where(f => f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && new FileInfo(f).Length < 64 << 20).OrderBy(f => f.Length))
            {
                var b = File.ReadAllBytes(f); if (b.AsSpan().IndexOf(Encoding.ASCII.GetBytes(MakeWord)) < 0) continue;
                if (Named(b, Path.GetDirectoryName(f)) is string library) return (f, library);
            }
            return null;
        }
        const string MakeWord = "pc-program", Unnamed = "hustler.exe";
        internal static string Ready(string bin, string library) => Directory.GetFiles(bin, "*.exe").Where(f => !Path.GetFileName(f).Equals(Unnamed, StringComparison.OrdinalIgnoreCase) && File.GetLastWriteTimeUtc(f) >= File.GetLastWriteTimeUtc(library) && string.Equals(Library(f), library, StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
        // Such a tool whose library is not beside it yet: the build's own launcher puts it there, and makes the program, when it is set
        // up (Bloody). The launcher's file name then, the program nearest to the top; null: nothing of the kind.
        public static string NotSetUp(string tree)
        {
            if (!Directory.Exists(tree ?? "")) return null;
            var programs = LauncherCopy.FilesOf(tree).Where(f => f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)).OrderBy(f => f.Count(c => c is '\\' or '/')).ThenBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
            var tool = programs.FirstOrDefault(f => new FileInfo(f).Length < 64 << 20 && File.ReadAllBytes(f).AsSpan().IndexOf(Encoding.ASCII.GetBytes(MakeWord)) >= 0);
            // (one program that carries the whole build and writes the game's beside itself when it is opened: Darner, Suspect Native. A bare tool reads no settings)
            if (tool != null && programs[0] == tool && Named(File.ReadAllBytes(tool), Path.GetDirectoryName(tool)) == null && Engine.SettingsPrefix(new ProgramText(tool)) != "") return Path.GetFileName(tool);
            return tool == null || Named(File.ReadAllBytes(tool), Path.GetDirectoryName(tool)) != null || programs[0] == tool ? null : Path.GetFileName(programs[0]);
        }
        internal static bool AnySystem;   // (for the self-checks, which run on Linux too)

        // The program's file name and its version's name, as the build's own start files give them to the tool.
        internal static (string File, string Version) Asked(IEnumerable<string> folders)
        {
            foreach (var f in folders.Where(Directory.Exists).SelectMany(Directory.GetFiles).Where(f => Regex.IsMatch(f, @"\.(cmd|bat|ps1)$", RegexOptions.IgnoreCase)).OrderBy(f => f.Length).ThenBy(f => f, StringComparer.OrdinalIgnoreCase))
                if (Regex.Match(U.Read(f), "\\b" + MakeWord + @"\s+""[^""\r\n]*""\s+""(?:[^""\r\n]*[\\/])?([\w.-]+\.exe)""(?:[ \t]+""([\w .-]*)"")?") is { Success: true } m) return (m.Groups[1].Value, m.Groups[2].Value);
            return (Unnamed, "");
        }

        // Where the program goes. Never over the tool itself, which can't be written while it runs (Golden Hour: its own launcher, not a
        // start file, knows the name): then it is larp.exe, as the family's makers call it.
        internal static string ProgramAt(string bin, string file, string tool) => Path.Combine(bin, Path.Combine(bin, file).Equals(tool, StringComparison.OrdinalIgnoreCase) ? "larp.exe" : file);

        // Makes the program from the player's own game, or leaves it as it is when nothing changed (the tool sees to that). Answers the
        // program, or why there is none.
        public static (string Exe, string Why) Make(string tree, (string Tool, string Library) maker)
        {
            var game = Path.Combine(Lab.GameDir ?? "", "game_scarlett_master.exe"); if (!Lab.GameOk(Lab.GameDir)) return (null, Engine.Victory.Missing);
            // (a build known by its program's folder has its start files one folder up)
            var bin = Path.GetDirectoryName(maker.Library); var (file, version) = Asked(Paths.Bare(tree).Equals(Paths.Bare(bin), StringComparison.OrdinalIgnoreCase) ? new[] { bin, Path.GetDirectoryName(bin) } : LauncherCopy.FilesOf(tree).Select(Path.GetDirectoryName).Distinct());
            // (made already by the build's own launcher, under a name no start file tells: Bloody. Older than the library: made anew)
            if (file == Unnamed && Ready(bin, maker.Library) is string ready) return (ready, null);
            var exe = ProgramAt(bin, file, maker.Tool);
            var said = U.Run(maker.Tool, $"{MakeWord} \"{game}\" \"{exe}\"" + (version != "" ? $" \"{version}\"" : ""), Path.GetDirectoryName(maker.Tool), 180000, out var code) ?? "";
            U.Write(Lab.R("hustler-program.log"), said);
            if (code == 0 && Library(exe) != null) return (exe, null);
            var last = said.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l != "") ?? "its tool said nothing";
            return (null, $"this build makes its program from your own copy of the game, and that did not work: {(last.Length > 300 ? last.Substring(0, 300) : last)}");
        }

        // ---------------- parts from another download ----------------
        // Where its render.pack is: beside the program, or in the cache folder of the build's own launcher, which tells the game so (VCRR Native). Null: nowhere.
        // shortcut: a cache folder the person moved elsewhere in that launcher isn't found, read its settings when somebody needs it.
        internal static string Pack(string exe)
        {
            var dir = Path.GetDirectoryName(exe); var beside = Path.Combine(dir, "render.pack"); if (File.Exists(beside)) return beside;
            var made = Path.Combine(Path.GetDirectoryName(dir) ?? dir, "cache", "render.pack"); return File.Exists(made) && Engine.OfExe(exe) is { } kind && ExeWords.Names(exe, kind.Env + "PC_RENDER_PACK", true) ? made : null;
        }
        // What the game can't start without and is not there, in words; null: nothing, or another kind of build.
        // warmUp: what its shader warm-up can't do without. That is one part more, render.pipelines: the list of what is made from render.pack.
        // The game plays without it, and makes its shaders as it goes. cache: its cache folder, where a build may have written that list itself.
        public static string Lacks(string exe, bool warmUp = false, string cache = null)
        {
            if (Library(exe) == null) return null; var dir = Path.GetDirectoryName(exe);
            var gone = new[] { "render.pack", "render.pipelines", Path.Combine("D3D12", "D3D12Core.dll") }.Where(p => (p == "render.pack" ? Pack(exe) == null : p == "render.pipelines" ? !ListBeside(exe) : !File.Exists(Path.Combine(dir, p))) && (!p.StartsWith("render.") || ExeWords.Has(exe, "render.pack", true))).ToList();
            if (gone.Count == 1 && gone[0] == "render.pipelines")
            {
                if (!warmUp || Listed(exe, cache)) return null;
                if (ExeWords.Has(exe, "created.bin", true)) return "this build comes without the list of its shaders and writes it itself while the game is in the world. Run a benchmark of it or play it for some minutes, then the shaders can be made";
            }
            if (gone.Count > 0 && SetUp.CanMake(exe)) return $"it isn't ready yet ({string.Join(", ", gone.Where(g => g != "render.pipelines"))} missing). The Lab can get it ready with the build's own tool: start a benchmark of it, or add its folder again, and agree when you are asked about the download";
            return gone.Count == 0 ? null : $"{(gone.Count > 1 ? string.Join(", ", gone.SkipLast(1)) + " and " : "") + gone[^1]} {(gone.Count == 1 ? "is" : "are")} not in {dir}. Some builds of this kind make them when they are first opened with their own program: do that once and close it. Others leave out parts that come from another download: the build's README says which one. Copy what is missing into that folder, and the folders dlss and streamline if that download has them (DLSS needs them), and try again";
        }

        // ---------------- the settings files ----------------
        static readonly string[] Files = { "env.ini", "options.ini", "play-set.txt" };
        internal const string Mark = "# Leonida Test Lab, only while it runs the game. Everything from here on is taken out again.";
        internal const string JournalName = "env-lines-placed.txt"; static string Journal => Lab.R(JournalName);
        static readonly object writing = new object();

        // Has the game take the Lab's settings over the build's files: they go to the end of env.ini, whose last word counts. A build
        // without any such file needs nothing: what it is started with is all there is.
        // test: also for a VIctory fork that reads an env.ini beside its program in the same way (Beer), or the save or the settings in
        // that file would be used in place of the test's. In Play such a file stays the person's last word.
        public static void Give(string exe, IEnumerable<KeyValuePair<string, string>> env, bool test = false)
        {
            var bin = Path.GetDirectoryName(exe); bool ownProgram = Library(exe) != null;
            if (!ownProgram && !(test && File.Exists(Path.Combine(bin ?? "", "env.ini")) && ExeWords.Has(exe, "env.ini", true)) || Engine.OfExe(exe) is not { } kind || string.IsNullOrEmpty(kind.Env)) return;
            var folders = (ownProgram ? new[] { Path.GetDirectoryName(bin), bin } : new[] { bin }).Where(d => d != null).ToList();   // (the order in which the game looks)
            string At(string name) => folders.Select(d => Path.Combine(d, name)).FirstOrDefault(File.Exists);
            lock (writing)
            {
                TakeBack(); var any = Files.Select(At).FirstOrDefault(f => f != null); if (any == null) return;
                var ini = At("env.ini") ?? Path.Combine(Path.GetDirectoryName(any), "env.ini");
                var lines = env.Where(kv => kv.Key.StartsWith(kind.Env, StringComparison.OrdinalIgnoreCase)).OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + " = " + kv.Value);
                Directory.CreateDirectory(Path.GetDirectoryName(Journal)); File.AppendAllText(Journal, ini + "\r\n");   // (first: a Lab that is closed right after still takes them out)
                var had = File.Exists(ini) ? File.ReadAllBytes(ini) : null; var text = LettersOf(had ?? new byte[0]);
                using var f = new FileStream(ini, FileMode.Append); f.Write(text.GetBytes((had == null ? "" : "\r\n") + Mark + "\r\n" + string.Join("\r\n", lines) + "\r\n"));
            }
        }
        // The Lab's lines out of every env.ini they were put into: the file is as it was, byte for byte, or gone when there was none.
        // journal: another Lab's list of them (TryVersion.TakeOut).
        public static void TakeBack(string journal = null)
        {
            lock (writing)
            {
                journal ??= Journal; if (!File.Exists(journal)) return; var left = new List<string>();
                foreach (var ini in U.Lines(journal).Where(l => l != "").Distinct(StringComparer.OrdinalIgnoreCase))
                    try
                    {
                        if (!File.Exists(ini)) continue; var all = File.ReadAllBytes(ini); if (all.AsSpan().StartsWith(LettersOf(all).GetBytes(Mark))) { File.Delete(ini); continue; }   // (the Lab made it)
                        int at = all.AsSpan().IndexOf(LettersOf(all).GetBytes("\r\n" + Mark)); if (at >= 0) using (var f = new FileStream(ini, FileMode.Open)) f.SetLength(at);
                    }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { left.Add(ini); Diagnostics.Log("take the Lab's lines out of env.ini", e); }
                if (left.Count > 0) File.WriteAllLines(journal, left); else File.Delete(journal);
            }
        }
        // How a settings file is written, as the game tells them apart.
        static Encoding LettersOf(byte[] file) => file.Length > 1 && file[0] == 0xFF && file[1] == 0xFE ? new UnicodeEncoding(false, false) : file.Length > 1 && file[0] == 0xFE && file[1] == 0xFF ? new UnicodeEncoding(true, false)
            : file.All(b => b < 128) || Utf8(file) ? new UTF8Encoding(false) : Encoding.Latin1;
        static bool Utf8(byte[] file) { try { new UTF8Encoding(false, true).GetCharCount(file); return true; } catch (DecoderFallbackException) { return false; } }
    }
}
