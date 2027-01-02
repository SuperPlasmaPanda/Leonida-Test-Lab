// Clean up space, on made-up builds: what is listed, and that saves, settings, the person's own folder and what a link leads to stay.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    internal static class BuildSpaceChecks
    {
        internal static void Run(Action<string, Action> step)
        {
            step("clean up space: only what was picked goes, never saves, a person's own folder or what a link leads to", () =>
            {
                var root = Path.Combine(Lab.Data, "selftest-space-" + Guid.NewGuid().ToString("N").Substring(0, 8)); var was = (Lab.Data, Lab.Builds, Lab.Cache, Lab.Export, Lab.Results, Lab.MySave, Lab.BenchSave);
                void Must(bool ok, string what) { if (!ok) throw new Exception(what); }
                string At(params string[] parts) => Path.Combine(new[] { root }.Concat(parts).ToArray());
                string Put(params string[] parts) { var f = At(parts); U.Write(f, new string('x', 1000)); return f; }
                try
                {
                    Lab.Data = At("Data"); Lab.Builds = At("Data", "Builds"); Lab.Cache = At("Data", "Cache"); Lab.Export = At("Data", "Results"); Lab.Results = At("Data", "Results", "Internal"); Lab.MySave = At("Data", "My save"); Lab.BenchSave = At("Data", "Benchmark save");
                    Directory.CreateDirectory(Lab.Results); var stay = new List<string>(); var go = new List<string>();
                    KnownBuild Build(string name, params string[] dir) => new KnownBuild { Name = name, Dir = At(dir), Exe = Put(dir.Append("game.exe").ToArray()), Settings = new string[0], Folder = name };
                    var a = Build("a-1.0", "Data", "Builds", "a-1.0"); go.Add(a.Exe); var saved = Build("b-1.0", "Data", "Builds", "b-1.0"); stay.Add(saved.Exe); stay.Add(Put("Data", "Builds", "b-1.0", "7952987A", "saves", "1"));
                    var mine = Build("c-1.0", "mine", "c-1.0"); stay.Add(mine.Exe); var kept = Build("d-1.0", "Data", "Builds", "d-1.0"); stay.Add(kept.Exe); stay.Add(Put("Data", "Builds", "d-1.0", ".ltl-keep"));
                    stay.Add(Put("Data", "Cache", "d-1.0", "shaders", "1")); go.Add(Put("Data", "Cache", "a-1.0", "larp", "cache", "pipelines", "1")); go.Add(Put("Data", "Cache", "c-1.0", "pipelines", "1")); go.Add(Put("Data", "Cache", "gone-1.0", "shaders", "1"));
                    foreach (var f in new[] { new[] { "larp", "7952987A", "saves", "1" }, new[] { "larp", "settings.toml" }, new[] { "mine", "1" }, new[] { "mine.before-going-back", "1" } }) stay.Add(Put(new[] { "Data", "Cache", "a-1.0" }.Concat(f).ToArray()));
                    U.Write(At("Data", "PlaySettings", "a-1.0.txt"), "LARP_DATA_DIR=" + At("Data", "Cache", "a-1.0", "mine") + "\r\n");
                    foreach (var f in new[] { new[] { "NVIDIA-DXCache", "1" }, new[] { "Save copy", "shaders", "1" } }) stay.Add(Put(new[] { "Data", "Cache" }.Concat(f).ToArray())); stay.Add(Put("Data", "My save", "1")); stay.Add(Put("Data", "Save backups", "1.zip")); stay.Add(Put("Windows", "D3DSCache", "1"));
                    var link = At("Data", "Cache", "a-1.0", "D3DSCache"); try { Directory.CreateSymbolicLink(link, At("Windows", "D3DSCache")); } catch (Exception e) when (OperatingSystem.IsWindows() && (e is IOException || e is UnauthorizedAccessException)) { link = null; }   // (Windows lets not everyone make one)
                    foreach (var (run, at) in new[] { ("r1", go), ("r2", stay) })
                    {
                        // (a film of the Lab's, and one from elsewhere)
                        var film = run == "r1" ? Put("Data", "Videos", "a.mp4") : Put("mine", "a.mp4"); at.Add(film); U.Write(At("Data", "Results", "a-1.0", run, "video.txt"), $"FILE={film}\r\nSTART=0\r\nSECONDS=5\r\n"); U.Write(At("Data", "Results", "a-1.0", run, "run.json"), "{\"label\":\"a-1.0-" + run + "\",\"benchmark_build\":\"a-1.0\"}"); stay.Add(At("Data", "Results", "a-1.0", run, "run.json"));
                    }
                    go.Add(Put("Data", "Kept downloads", "a-1.0", "a.zip")); U.Write(At("Data", "Kept downloads", "a-1.0", "kept.txt"), "build: a-1.0\r\nfile: a.zip\r\n");

                    var all = new List<KnownBuild> { a, saved, mine, kept }; var rows = BuildSpace.Read(all, (k, dir) => Paths.In(dir, Lab.Builds) ? null : "yours"); var saves = SavePlaces.Of(all);
                    try { rows[0][SpaceKind.Build].Count(saves, () => false); Must(false, "counting goes on while a test runs"); } catch (OperationCanceledException) { }
                    foreach (var p in rows.SelectMany(r => r.Parts)) p.Count(saves, () => true);
                    string Said(BuildSpace r) => Path.GetFileName(r.Folder) + (r.Said == "" ? "" : "(" + r.Said + ")") + ":" + string.Concat(r.Parts.Select(p => p.CanGo ? "1" : p.Why != null ? "x" : "0")); var said = string.Join(" ", rows.Select(Said).OrderBy(x => x, StringComparer.Ordinal));
                    Must(said == "(no longer in the Lab):0100 a-1.0:1111 b-1.0:x000 c-1.0:x100 d-1.0:xx00", "listed: " + said);
                    foreach (var p in rows.SelectMany(r => r.Parts)) foreach (var plan in p.Plans) if (p.Why == null) p.Delete(plan); else try { p.Delete(plan); Must(false, "deleted what stays: " + plan.Path); } catch (IOException) { }
                    var left = go.Where(File.Exists).ToList(); Must(left.Count == 0, "left: " + string.Join(", ", left)); var lost = stay.Where(f => !File.Exists(f)).ToList(); Must(lost.Count == 0, "lost: " + string.Join(", ", lost));
                    Must(link == null || Directory.Exists(link), "the link is gone"); Must(!Directory.Exists(a.Dir) && !Directory.Exists(At("Data", "Cache", "gone-1.0")), "an empty folder is left");
                    // (Clear shader cache on the Play page takes the same way)
                    var again = Put("Data", "Cache", "a-1.0", "shaders", "2"); SavePlaces.ClearShaders(At("Data", "Cache", "a-1.0"), all); Must(!File.Exists(again) && stay.All(File.Exists), "Clear shader cache");
                }
                finally { (Lab.Data, Lab.Builds, Lab.Cache, Lab.Export, Lab.Results, Lab.MySave, Lab.BenchSave) = was; if (Directory.Exists(root)) { foreach (var l in Directory.GetDirectories(root, "D3DSCache", SearchOption.AllDirectories).Where(d => new DirectoryInfo(d).LinkTarget != null)) Directory.Delete(l); Directory.Delete(root, true); } }
            });
        }
    }
}
