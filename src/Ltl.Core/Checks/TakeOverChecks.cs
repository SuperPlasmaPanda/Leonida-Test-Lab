// Shaders that are on this PC already, used again (TakeOver.cs), with made-up builds and caches in a folder of their own.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Ltl
{
    static class TakeOverChecks
    {
        internal static void Run(Action<string, Action> step)
        {
            void Is(string got, string want, string what) { if (got != want) throw new Exception($"{what}: {got} instead of {want}"); }
            void InLab(Action<string> go)
            {
                var root = Path.Combine(Path.GetTempPath(), "ltl-take-over-" + Guid.NewGuid().ToString("N")); string was = Lab.Root, local = ShaderPlaces.Local;
                try { Directory.CreateDirectory(root); Lab.Init(root); ShaderPlaces.Local = Path.Combine(root, "local"); go(root); } finally { ShaderPlaces.Local = local; Lab.Init(was); Directory.Delete(root, true); }
            }
            KnownBuild Build(string name, string program = "victory", string words = " --execute VICTORY_GAME_DIR ")
            {
                var dir = Path.Combine(Lab.Builds, name); Directory.CreateDirectory(dir); var exe = Path.Combine(dir, program + (OperatingSystem.IsWindows() ? ".exe" : "")); var b = new byte[(1 << 20) + 256];
                using (var s = File.OpenRead(Environment.ProcessPath)) s.ReadExactly(b, 0, 64); Encoding.ASCII.GetBytes(words).CopyTo(b, 4096); File.WriteAllBytes(exe, b); return new KnownBuild { Name = name, Dir = dir, Exe = exe, Folder = name, Settings = new string[0] };
            }
            string Put(KnownBuild k, string file, string text, int mb = 0) { var f = Path.Combine(Lab.Cache, k.Name, Paths.Local(file)); Directory.CreateDirectory(Path.GetDirectoryName(f)); File.WriteAllText(f, text); if (mb > 0) using (var s = File.OpenWrite(f)) s.SetLength((long)mb << 20); return f; }
            string Has(KnownBuild k) { var at = Path.Combine(Lab.Cache, k.Name); return !Directory.Exists(at) ? "" : string.Join(" ", Directory.GetFiles(at, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(at, f).Replace('\\', '/')).OrderBy(f => f, StringComparer.Ordinal)); }

            step("shaders of another version are copied alone, never its saves or settings, never into a build that has some, and a copy cut short leaves nothing", () => InLab(root =>
            {
                KnownBuild old = Build("fork-1.0"), now = Build("fork-1.1"); var all = new List<KnownBuild> { old, now };
                Put(old, "victory/blobs.data", "", 30); Put(old, "victory/pipelines/pc/created.bin", "list"); foreach (var f in new[] { "pipelines/pc/finished-123.bin", "pipelines/pc/ready-1.bin", "home/save.dat", "saves/a.bin", "x.ini", "settings.json" }) Put(old, "victory/" + f, "mine");
                var before = Has(old); using (var stop = new System.Threading.CancellationTokenSource()) { stop.Cancel(); Put(now, "victory/first.bin", "x"); Is(TakeOver.Begin(now, all, stop: stop.Token) ?? "none", "none", "stopped"); Is(Has(now), "victory/first.bin", "after a stop"); Is(string.Join(" ", Directory.GetDirectories(Lab.Cache).Select(Path.GetFileName).OrderBy(f => f, StringComparer.Ordinal)), "fork-1.0 fork-1.1", "a half copy"); }
                if (TakeOver.Begin(now, all) == null) throw new Exception("nothing was copied"); Is(Has(now), "victory/blobs.data victory/pipelines/pc/created.bin", "the copy"); Is(Has(old), before, "the other version's");
                var third = Build("fork-1.2"); Put(third, "victory/own.bin", "", 21); Is(TakeOver.Begin(third, all) ?? "none", "none", "a build with its own"); Is(Has(third), "victory/own.bin", "its own");
            }));
            step("EngineHook's kind keeps its shaders where they are: nothing is copied for it", () => InLab(root =>
            {
                KnownBuild one = Build("hook-1.0", "enginehook", " --execute ENGINEHOOK_GAME_DIR ENGINEHOOK_DATA_DIR is no longer read "), two = Build("hook-1.1", "enginehook", " --execute ENGINEHOOK_GAME_DIR ENGINEHOOK_DATA_DIR is no longer read ");
                var kind = Engine.OfExe(two.Exe); if (kind == null || !ForkTakes.NoDataDir(kind, two.Exe)) throw new Exception("not one of its kind: " + kind?.Env);
                Put(one, "enginehook/a.bin", "", 21); Is(TakeOver.Begin(two, new[] { one, two }) ?? "none", "none", "copied");
            }));
            step("a build without shaders begins with a copy of those on this PC: its own from outside the Lab, then another version's, also of one no longer here", () => InLab(root =>
            {
                KnownBuild one = Build("fork-1.0"), two = Build("fork-2.0"), other = Build("spoon-1.0"); var all = new List<KnownBuild> { one, two, other }; void Big(string at, string text) { Directory.CreateDirectory(Path.GetDirectoryName(at)); File.WriteAllText(at, text); using var s = File.OpenWrite(at); s.SetLength(21 << 20); }
                string First(KnownBuild k, string file) { using var s = File.OpenRead(Path.Combine(Lab.Cache, k.Name, Paths.Local(file))); return ((char)s.ReadByte()).ToString(); }
                Is(TakeOver.Begin(one, all) ?? "none", "none", "nothing there"); Put(other, "victory/a.bin", "", 21); Is(TakeOver.Begin(one, all) ?? "none", "none", "another build's");
                // (a version that was deleted, its shaders kept)
                Big(Path.Combine(Lab.Cache, "fork-0.9", "victory", "a.bin"), "o"); Is(TakeOver.Begin(one, all) != null ? First(one, "victory/a.bin") : "none", "o", "a version no longer here"); Is(TakeOver.Of(one.Name)?.From, "fork-0.9", "whose");
                // (its own, made without the Lab later than a version's, go before those; nothing of the person's is changed or taken along, least of all saves)
                var own = Path.Combine(ShaderPlaces.Local, "victory"); Big(Path.Combine(own, "a.bin"), "m"); File.WriteAllText(Path.Combine(own, "settings.json"), "mine"); Big(Path.Combine(own, "data", "7952987A", "save.bin"), "s"); Is(TakeOver.Begin(two, all) != null ? First(two, "victory/a.bin") + " " + Has(two) : "none", "m victory/a.bin", "its own first");
                Is(string.Join(" ", Directory.GetFiles(own).Select(Path.GetFileName).OrderBy(f => f, StringComparer.Ordinal)), "a.bin settings.json", "the person's folder"); if (TakeOver.Of(two.Name) != null) throw new Exception("its own are said to be another version's");
                Is(TakeOver.Begin(two, all) ?? "none", "none", "twice"); Directory.Delete(Path.Combine(Lab.Cache, two.Name), true); TakeOver.Told(two.Name, null, "done"); Is(TakeOver.Begin(two, all) ?? "none", "none", "after the person cleared them");
                var kept = Path.Combine(Lab.Cache, "_taking over " + Environment.ProcessId); if (Directory.Exists(kept)) throw new Exception("a half copy is left");
            }));
            step("Hustler's kind: shaders beside the program or in the folder above are found", () => InLab(root =>
            {
                var top = Path.Combine(root, "games", "newgame-1.0"); var exe = HustlerChecks.Build(top); var k = new KnownBuild { Name = "newgame-1.0", Dir = top, Exe = exe, Settings = new string[0] }; var kind = Engine.OfExe(exe);
                if (kind?.OwnProgram != true) throw new Exception("not one of its kind"); var list = new List<KnownBuild> { k }; void Big(string cache) { var at = Path.Combine(cache, "pipelines", "pc", "created.bin"); Directory.CreateDirectory(Path.GetDirectoryName(at)); using var s = File.Create(at); s.SetLength(21 << 20); }
                Big(Path.Combine(top, "cache")); File.WriteAllText(Path.Combine(top, "cache", "pipelines", "pc", "ready-1.bin"), "r"); var ready = Path.Combine(top, "cache", "pipelines", "pc", "ready-1.bin"); var then = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc); File.SetLastWriteTimeUtc(ready, then); var parts = new List<double>(); if (TakeOver.Begin(k, list, p => { lock (parts) parts.Add(p); }) == null) throw new Exception("not found above the program"); if (parts.Count(p => p > 0 && p < 1) < 2) throw new Exception("one big file is not told in parts: " + string.Join(" ", parts));
                var got = Path.GetFileName(GameStart.CacheOf(k, make: false)); Is(string.Join(" ", Directory.GetFiles(Path.Combine(Lab.Cache, got), "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(Path.Combine(Lab.Cache, got), f).Replace('\\', '/')).OrderBy(f => f, StringComparer.Ordinal)), "hustler/pipelines/pc/created.bin hustler/pipelines/pc/ready-1.bin", "where the build looks, with what the game has checked"); Is(File.GetLastWriteTimeUtc(Path.Combine(Lab.Cache, got, "hustler", "pipelines", "pc", "ready-1.bin")).ToString("s"), then.ToString("s"), "the file's time");
            }));
            step("shaders made without the Lab: the folder a start file names, the person's shared one, and in place of a set of the Lab's that is only partly there", () => InLab(root =>
            {
                var top = Path.Combine(root, "games", "newgame-1.0"); var exe = HustlerChecks.Build(top); var k = new KnownBuild { Name = "newgame-1.0", Dir = top, Exe = exe, Settings = new string[0] }; var kind = Engine.OfExe(exe); var list = new List<KnownBuild> { k };
                var lab = Path.Combine(GameStart.CacheOf(k, make: false), "hustler"); var word = Path.Combine(ShaderPlaces.Local, kind.Env.TrimEnd('_').ToLowerInvariant()); var shared = Path.Combine(word, "cache");
                // (as render/compiled.rs writes them: which card, then 48 bytes for each shader, its name first)
                void Set(string cache, int from, int many, byte card = 1, int age = 0)
                {
                    var pc = Path.Combine(cache, "pipelines", "pc"); Directory.CreateDirectory(pc); var b = new byte[64 + 48 * many]; Encoding.ASCII.GetBytes("HPCPIPE1").CopyTo(b, 0); b[8] = card; for (int i = 0; i < many; i++) BitConverter.GetBytes((long)(from + i)).CopyTo(b, 64 + 48 * i);
                    File.WriteAllBytes(Path.Combine(pc, "pipelines.list"), b); using (var s = File.Create(Path.Combine(pc, "pipelines.bin"))) s.SetLength(21 << 20); File.SetLastWriteTimeUtc(Path.Combine(pc, "pipelines.list"), new DateTime(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc).AddDays(-age));
                }
                int Has() { var f = new FileInfo(Path.Combine(lab, "pipelines", "pc", "pipelines.list")); return f.Exists ? (int)((f.Length - 64) / 48) : 0; }
                void Try(int want, string what, IEnumerable<KnownBuild> all = null) { TakeOver.Begin(k, all ?? list); Is(Has().ToString(), want.ToString(), what); }
                Set(shared, 0, 5000); Directory.CreateDirectory(Path.Combine(word, "data")); File.WriteAllText(Path.Combine(word, "data", "save.bin"), "s"); File.WriteAllText(Path.Combine(shared, "other.bin"), "another build's");
                Try(5000, "the shared folder"); Is(string.Join(" ", Directory.GetFiles(lab, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(lab, f).Replace('\\', '/')).OrderBy(f => f, StringComparer.Ordinal)), "pipelines/pc/pipelines.bin pipelines/pc/pipelines.list", "only shaders of it");
                Set(lab, 0, 1000); Try(5000, "over a set that is partly there"); Set(lab, 0, 6000); Try(6000, "a fuller one of the Lab's"); Set(lab, 90000, 3000); Try(3000, "the person's are another build's"); Set(lab, 0, 1000, card: 2); Try(1000, "made for another card or driver");
                Set(lab, 0, 1000); File.WriteAllText(Path.Combine(lab, "pipelines", "pc", "ready-1.bin"), "r"); Try(1000, "one the game says is whole"); File.Delete(Path.Combine(lab, "pipelines", "pc", "ready-1.bin")); Lab.Set("ShaderWarm:" + k.Name, "2026-12-30T00:00:00"); Try(1000, "one the Lab warmed up"); Lab.Set("ShaderWarm:" + k.Name, "");
                // (another version in the Lab: the person's shared set only if it is of the same family and used later)
                var old = new KnownBuild { Name = "newgame-0.9", Dir = Path.Combine(root, "games", "newgame-0.9"), Exe = HustlerChecks.Build(Path.Combine(root, "games", "newgame-0.9")), Settings = new string[0] }; var both = new[] { k, old }; var its = Path.Combine(GameStart.CacheOf(old, make: false), "hustler");
                Set(its, 0, 4000, age: 3); Directory.Delete(lab, true); Try(5000, "newer than a version's", both); Set(its, 90000, 4000, age: 3); Directory.Delete(lab, true); Try(4000, "a version's before a stranger's", both); Lab.Set("ShadersFrom:" + k.Name, "");
                // (the start file's folder goes before the shared one)
                var named = Path.Combine(root, "named here"); Set(named, 0, 7000); File.WriteAllText(Path.Combine(top, "START.cmd"), $"@echo off\r\nset \"{kind.Env}CACHE_DIR={named}\"\r\n"); Directory.Delete(lab, true); Try(7000, "the start file's folder");
                Is(new FileInfo(Path.Combine(shared, "pipelines", "pc", "pipelines.list")).Length.ToString(), (64 + 48 * 5000).ToString(), "the person's own");
            }));
        }
    }
}
