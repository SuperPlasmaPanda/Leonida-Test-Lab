// What another version of a build takes over (TakeOver.cs), with made-up builds and caches in a folder of their own.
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

            step("another version takes a copy of the shaders, the common Play settings and the note, and never saves, settings or another folder's files", () => InLab(root =>
            {
                KnownBuild old = Build("fork-1.0"), now = Build("fork-1.1"), other = Build("spoon-1.0"); var all = new List<KnownBuild> { old, now, other };
                Put(old, "victory/blobs.data", "", 30); Put(old, "victory/pipelines/pc/created.bin", "list"); Put(old, "victory/pipelines/pc/finished-123.bin", "f"); Put(old, "victory/pipelines/pc/ready-1.bin", "r"); Put(old, "victory/drawn.bin", "d"); Put(old, "victory/home/save.dat", "mine"); Put(old, "victory/saves/a.bin", "mine"); Put(old, "victory/x.ini", "s"); Put(old, "victory/logs/l.txt", "l"); Put(other, "victory/blobs.data", "", 40);
                var outside = Path.Combine(root, "windows"); Directory.CreateDirectory(outside); File.WriteAllText(Path.Combine(outside, "shared.bin"), "w"); bool link = true; try { Directory.CreateSymbolicLink(Path.Combine(Lab.Cache, old.Name, "victory", "linked"), outside); } catch (IOException) { link = false; }   // (Windows allows one only to some)
                Directory.CreateDirectory(Path.GetDirectoryName(PlaySets.FileOf("x"))); File.WriteAllLines(PlaySets.FileOf(old.Name), new[] { "VICTORY_FRAME_RATE=60", "VICTORY_DATA_DIR=/save", "VICTORY_ODD_SWITCH=1" }); Lab.Set("Note:" + old.Name, "good one"); Put(now, "victory/created.bin", "few");
                var had = Has(old); var o = TakeOver.For(now, all); Is($"{o?.From.Name} {o?.Shaders > 30 << 20} {o?.Settings} {o?.Note}", "fork-1.0 True True True", "the offer"); Is(o.What(b => "30 MB"), "its shaders (30 MB), Play settings and note", "in words");
                Is(Has(now), "victory/created.bin", "before a yes"); double far = 0; Is(TakeOver.Take(now, o, p => { lock (all) far = Math.Max(far, p); }) ?? "done", "done", "taking");
                Is(Has(now), "victory/blobs.data victory/drawn.bin victory/pipelines/pc/created.bin", "copied"); Is(Has(old), had, "the older one"); Is(far.ToString(U.Inv), "1", "how far"); if (new FileInfo(Path.Combine(Lab.Cache, now.Name, "victory", "blobs.data")).Length != 30 << 20) throw new Exception("not whole");
                Is(string.Join(" ", File.ReadAllLines(PlaySets.FileOf(now.Name))), "VICTORY_FRAME_RATE=60", "its settings"); Is(Lab.Get("Note:" + now.Name, ""), "good one", "its note"); Is(Lab.Get("ShaderWarm:" + now.Name, "none"), "none", "said to be warmed up");
                Is(TakeOver.Of(now.Name)?.State + " " + TakeOver.Of(now.Name)?.From + " " + string.Join(",", TakeOver.Open()), "copied fork-1.0 fork-1.1", "kept"); if (TakeOver.For(now, all) != null) throw new Exception("offered again");
                if (Directory.GetDirectories(Lab.Cache).Length != 3) throw new Exception("something was left: " + string.Join(" ", Directory.GetDirectories(Lab.Cache)));
                BuildCarry.Everything(new Dictionary<string, string> { [old.Name] = "old one", [now.Name] = "new one" }, new List<(string, string)>()); Is(TakeOver.Of("new one")?.From + " " + TakeOver.Of("new one")?.State + " " + TakeOver.Of(now.Name)?.From, "old one copied ", "both renamed");
                BuildCarry.Everything(new Dictionary<string, string> { ["old one"] = old.Name, ["new one"] = now.Name }, new List<(string, string)>()); Is(TakeOver.Of(now.Name)?.From, old.Name, "named as before");
                TakeOver.Told(now.Name, old.Name, "done"); Is(string.Join(",", TakeOver.Open()), "", "asked for the last time"); TakeOver.Forget(now.Name); if (TakeOver.Of(now.Name) != null) throw new Exception("not forgotten");
                SavePlaces.ClearShaders(Path.Combine(Lab.Cache, old.Name), all); Is(Has(old), "victory/home/save.dat" + (link ? " victory/linked/shared.bin" : "") + " victory/saves/a.bin victory/x.ini", "cleared"); if (link && !File.Exists(Path.Combine(outside, "shared.bin"))) throw new Exception("deleted through a link");
            }));
            step("shaders go to an older version too, never to another kind of build, into a cache with its own, or onto a full disk", () => InLab(root =>
            {
                KnownBuild one = Build("fork-1.0"), two = Build("fork-2.0"), three = Build("fork-3.0"), kind = Build("fork-native-4.0", "larp", " --execute LARP_GAME_DIR "), bare = Build("fork"); var all = new List<KnownBuild> { one, two, three, kind, bare };
                Put(two, "a.bin", "", 21); Put(three, "a.bin", "", 21); Is(TakeOver.For(one, all)?.From.Name ?? "none", "fork-3.0", "the newest one's"); Is(TakeOver.For(kind, all)?.From.Name ?? "none", "none", "another program"); Is(TakeOver.For(bare, all)?.From.Name ?? "none", "none", "a build without a version");
                Is(TakeOver.For(two, all)?.From.Name ?? "none", "none", "one with shaders of its own"); File.Delete(Path.Combine(Lab.Cache, three.Name, "a.bin")); var o = TakeOver.For(one, all); Is(o.From.Name, "fork-2.0", "the one with shaders");
                Put(one, "own.bin", "", 21); Is(TakeOver.Take(one, o) ?? "done", "it has shaders of its own by now", "made meanwhile"); Is(Has(one), "own.bin", "its own"); File.Delete(Path.Combine(Lab.Cache, one.Name, "own.bin"));
                var stop = new System.Threading.CancellationTokenSource(); stop.Cancel(); Put(one, "first.bin", "x"); Is(TakeOver.Take(one, o, null, stop.Token), "stopped", "cut short"); Is(Has(one), "first.bin", "after that"); if (Directory.GetDirectories(Lab.Cache).Any(d => Path.GetFileName(d).StartsWith("_"))) throw new Exception("a half copy is left"); if (TakeOver.Of(one.Name) != null) throw new Exception("said to be copied");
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
            step("Hustler's kind: a full set in another part of the build's cache folder in the Lab is found, also of another version, and stays", () => InLab(root =>
            {
                KnownBuild One(string name) { var top = Path.Combine(root, "games", name); return new KnownBuild { Name = name, Dir = top, Exe = HustlerChecks.Build(top), Settings = new string[0] }; }
                KnownBuild k = One("newgame-1.0"), next = One("newgame-1.1"); var list = new List<KnownBuild> { k }; var both = new List<KnownBuild> { k, next }; string In(KnownBuild b, string part) => Path.Combine(GameStart.CacheOf(b, make: false), part);
                void Set(string cache, int many, int mb) { var pc = Path.Combine(cache, "pipelines", "pc"); Directory.CreateDirectory(pc); var b = new byte[64 + 48 * many]; Encoding.ASCII.GetBytes("HPCPIPE1").CopyTo(b, 0); for (int i = 0; i < many; i++) BitConverter.GetBytes((long)i).CopyTo(b, 64 + 48 * i); File.WriteAllBytes(Path.Combine(pc, "pipelines.list"), b); using var s = File.Create(Path.Combine(pc, "pipelines.bin")); s.SetLength((long)mb << 20); }
                int Count(string cache) { var f = new FileInfo(Path.Combine(cache, "pipelines", "pc", "pipelines.list")); return f.Exists ? (int)((f.Length - 64) / 48) : 0; }
                Set(In(k, "cache"), 5000, 30); Set(In(k, "hustler"), 259, 1); if (TakeOver.Nothing(k, list)) throw new Exception("asked although a full set is there");
                if (TakeOver.Begin(k, list) == null) throw new Exception("not found with a few in the Lab's part"); Is(Count(In(k, "hustler")) + " " + Count(In(k, "cache")), "5000 5000", "a few in the Lab's part"); Is(TakeOver.Begin(k, list) ?? "none", "none", "twice");
                Set(In(k, "hustler"), 1000, 21); TakeOver.Begin(k, list); Is(Count(In(k, "hustler")) + " " + Count(In(k, "cache")), "5000 5000", "over a set that is partly there"); Set(In(k, "hustler"), 6000, 31); Is(TakeOver.Begin(k, list) ?? "none", "none", "a fuller one in the Lab's part");
                foreach (var part in new[] { "darner", Path.Combine("larp", "cache") }) { foreach (var d in Directory.GetDirectories(GameStart.CacheOf(k))) Directory.Delete(d, true); Set(In(k, part), 5000, 30); TakeOver.Begin(k, list); Is(Count(In(k, "hustler")) + " " + Count(In(k, part)), "5000 5000", "under " + part); }
                Directory.Delete(In(k, "hustler"), true); if (TakeOver.Begin(next, both) == null) throw new Exception("another version's is not found"); Is(Count(In(next, "hustler")) + " " + Count(In(next, "cache")) + " " + Count(In(k, Path.Combine("larp", "cache"))), "5000 0 5000", "another version's"); Is(TakeOver.Of(next.Name)?.From, k.Name, "whose");
                Lab.Set("ShadersFrom:" + next.Name, ""); Directory.Delete(In(next, "hustler"), true); if (TakeOver.Begin(next, new List<KnownBuild> { next }) == null) throw new Exception("one no longer in the Lab is not found"); Is(Count(In(next, "hustler")).ToString(), "5000", "one no longer in the Lab");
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
                // (nothing anywhere: the person is asked, until they said to start from scratch)
                if (!TakeOver.Nothing(k, list)) throw new Exception("not asked where nothing is found"); TakeOver.Told(k.Name, null, "done"); if (TakeOver.Nothing(k, list)) throw new Exception("asked again"); Lab.Set("ShadersFrom:" + k.Name, "");
                Set(shared, 0, 5000); if (TakeOver.Nothing(k, list)) throw new Exception("asked although some are there"); Directory.CreateDirectory(Path.Combine(word, "data")); File.WriteAllText(Path.Combine(word, "data", "save.bin"), "s"); File.WriteAllText(Path.Combine(shared, "other.bin"), "another build's");
                Try(5000, "the shared folder"); Is(string.Join(" ", Directory.GetFiles(lab, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(lab, f).Replace('\\', '/')).OrderBy(f => f, StringComparer.Ordinal)), "pipelines/pc/pipelines.bin pipelines/pc/pipelines.list", "only shaders of it");
                Set(lab, 0, 1000); Try(5000, "over a set that is partly there"); Set(lab, 0, 6000); Try(6000, "a fuller one of the Lab's"); Set(lab, 90000, 3000); Try(3000, "the person's are another build's"); Set(lab, 0, 1000, card: 2); Try(1000, "made for another card or driver");
                Set(lab, 0, 1000); File.WriteAllText(Path.Combine(lab, "pipelines", "pc", "ready-1.bin"), "r"); Try(1000, "one the game says is whole"); File.Delete(Path.Combine(lab, "pipelines", "pc", "ready-1.bin")); Lab.Set("ShaderWarm:" + k.Name, "2026-12-30T00:00:00"); Try(1000, "one the Lab warmed up"); Lab.Set("ShaderWarm:" + k.Name, "");
                // (another version in the Lab: the person's shared set only if it is of the same family and used later)
                var old = new KnownBuild { Name = "newgame-0.9", Dir = Path.Combine(root, "games", "newgame-0.9"), Exe = HustlerChecks.Build(Path.Combine(root, "games", "newgame-0.9")), Settings = new string[0] }; var both = new[] { k, old }; var its = Path.Combine(GameStart.CacheOf(old, make: false), "hustler");
                Set(its, 0, 4000, age: 3); Directory.Delete(lab, true); Try(5000, "newer than a version's", both); Set(its, 90000, 4000, age: 3); Directory.Delete(lab, true); Try(4000, "a version's before a stranger's", both); Lab.Set("ShadersFrom:" + k.Name, "");
                // (the start file's folder goes before the shared one)
                var named = Path.Combine(root, "named here"); Set(named, 0, 7000); File.WriteAllText(Path.Combine(top, "START.cmd"), $"@echo off\r\nset \"{kind.Env}CACHE_DIR={named}\"\r\n"); Directory.Delete(lab, true); Try(7000, "the start file's folder");
                Is(new FileInfo(Path.Combine(shared, "pipelines", "pc", "pipelines.list")).Length.ToString(), (64 + 48 * 5000).ToString(), "the person's own"); File.Delete(Path.Combine(top, "START.cmd"));
                // (the folder picked in the build's own menu, and the one for all it has)
                var menu = Path.Combine(root, "picked"); Set(Path.Combine(menu, "cache-next"), 0, 8000); File.WriteAllText(Path.Combine(word, "folders.txt"), $"# picked\r\n{kind.Env}HOME={menu}\r\n{kind.Env}CACHE_DIR=\r\n"); Directory.Delete(lab, true); Try(8000, "the menu's folder for all");
                Set(Path.Combine(root, "elsewhere"), 0, 9000); File.WriteAllText(Path.Combine(word, "folders.txt"), $"{kind.Env}CACHE_DIR={Path.Combine(root, "elsewhere")}\r\n"); Directory.Delete(lab, true); Try(9000, "the menu's shader folder");
                // (another copy of the build, picked by the person: also over a fuller set, its saves stay, the fullest one counts)
                var copy = Path.Combine(root, "old disk", "newgame"); Set(Path.Combine(copy, "cache"), 0, 3000); Directory.CreateDirectory(Path.Combine(copy, "data")); File.WriteAllText(Path.Combine(copy, "data", "save.bin"), "s"); if (TakeOver.Pick(k, Path.Combine(copy, "data")) != null) throw new Exception("found where there is none");
                var pick = TakeOver.Pick(k, Path.Combine(root, "old disk")) ?? throw new Exception("not found in the picked folder"); Is(TakeOver.Use(k, pick.At, null) ?? "done", "done", "the picked folder"); Is(Has().ToString(), "3000", "after picking"); Is(string.Join(" ", Directory.GetFiles(lab, "*", SearchOption.AllDirectories).Select(Path.GetFileName).OrderBy(f => f, StringComparer.Ordinal)), "pipelines.bin pipelines.list", "only shaders of the picked one");
            }));
        }
    }
}
