// Clearing a build's shaders, on a made-up cache folder: saves, settings and what a link leads to stay.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    internal static class SavePlacesChecks
    {
        internal static void Run(Action<string, Action> step)
        {
            step("clear shader cache: the shaders go, saves and settings beside them stay", () =>
            {
                var root = Path.Combine(Lab.Data, "selftest-clear-" + Guid.NewGuid().ToString("N").Substring(0, 8)); var was = Lab.Data; string link = null;
                string At(params string[] parts) => Path.Combine(new[] { root }.Concat(parts).ToArray());
                string Put(params string[] parts) { var f = At(parts); U.Write(f, "x"); return f; }
                try
                {
                    Lab.Data = At("Data"); var cache = At("Data", "Cache", "a-1.0");
                    var go = new[] { Put("Data", "Cache", "a-1.0", "larp", "cache", "pipelines", "1"), Put("Data", "Cache", "a-1.0", "index.bin") };
                    var stay = new List<string> { Put("Data", "Cache", "a-1.0", "larp", "data", "7952987A", "saves", "1"), Put("Data", "Cache", "a-1.0", "larp", "settings.toml"), Put("Data", "Cache", "a-1.0", "larp", "screenshots", "1"), Put("Data", "Cache", "a-1.0", "mine", "1"), Put("Data", "Cache", "a-1.0", "home", "1"), Put("Windows", "1") };
                    U.Write(At("Data", "PlaySettings", "a-1.0.txt"), "LARP_DATA_DIR=" + At("Data", "Cache", "a-1.0", "mine") + "\r\n");
                    link = At("Data", "Cache", "a-1.0", "D3DSCache"); try { Directory.CreateSymbolicLink(link, At("Windows")); } catch (Exception e) when (OperatingSystem.IsWindows() && (e is IOException || e is UnauthorizedAccessException)) { link = null; }   // (Windows lets not everyone make one)
                    SavePlaces.ClearShaders(cache, new KnownBuild[0]);
                    if (go.Any(File.Exists)) throw new Exception("shaders are left"); var lost = stay.Where(f => !File.Exists(f)).ToList(); if (lost.Count > 0) throw new Exception("lost: " + string.Join(", ", lost));
                }
                finally { Lab.Data = was; if (link != null && Directory.Exists(link)) Directory.Delete(link); if (Directory.Exists(root)) Directory.Delete(root, true); }
            });
        }
    }
}
