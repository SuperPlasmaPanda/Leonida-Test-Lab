// Checks of the test runner from the deep dive of 23 Dec 2026.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class DeepRunningChecks
    {
        internal static void Run(Action<string, Action> step)
        {
            step("running: a run of over an hour is told with all its minutes", () =>
            {
                foreach (var (t, want) in new[] { (new TimeSpan(0, 2, 22), "02:22"), (new TimeSpan(1, 15, 12), "75:12"), (new TimeSpan(2, 0, 5), "120:05") })
                    if (Runner.Minutes(t) != want) throw new Exception($"{t} is told as {Runner.Minutes(t)}");
            });
            step("running: a build downloaded again is compiled again when its code changed, whatever time its files say", () =>
            {
                var root = Lab.R("selftest-fetch-" + Guid.NewGuid().ToString("N")); string dest = Path.Combine(root, "build"), exe = Path.Combine(dest, "target", "release", "victory");
                var longAgo = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
                void Unpacked(string to, string code, string shader)
                {
                    foreach (var (name, text) in new[] { ("Cargo.toml", "[workspace]"), (Path.Combine("src", "main.rs"), code), (Path.Combine("src", "sky.slang"), shader) }) { var f = Path.Combine(to, name); U.Write(f, text); File.SetLastWriteTimeUtc(f, longAgo); }
                }
                void Again(string code, string shader)
                {
                    var fresh = Path.Combine(root, "new"); Unpacked(fresh, code, shader); Runner.PutInPlace(fresh, dest, Path.Combine(root, "before")); Directory.Delete(fresh, true);
                    if (Directory.Exists(Path.Combine(root, "before")) || !File.Exists(exe)) throw new Exception("the game compiled before is gone, or the old code stayed behind");
                }
                try
                {
                    Unpacked(dest, "one", "blue"); U.Write(exe, "built"); File.SetLastWriteTimeUtc(exe, DateTime.UtcNow.AddMinutes(-5));
                    if (Runner.ChangedSince(dest, exe) != null) throw new Exception("compiled again with nothing changed");
                    Again("one", "blue"); if (Runner.ChangedSince(dest, exe) != null) throw new Exception("the same code again counts as changed");
                    Again("two", "blue"); if (Path.GetFileName(Runner.ChangedSince(dest, exe)) != "main.rs") throw new Exception("new code with an old time is not compiled: the old game is tested");
                    File.SetLastWriteTimeUtc(exe, DateTime.UtcNow.AddSeconds(5));
                    Again("two", "red"); File.SetLastWriteTimeUtc(exe, DateTime.UtcNow.AddMinutes(-5)); File.SetLastWriteTimeUtc(Path.Combine(dest, "src", "main.rs"), longAgo);
                    if (Path.GetFileName(Runner.ChangedSince(dest, exe)) != "sky.slang") throw new Exception("a changed shader is not compiled");
                    // a new build that cannot be put in place: the one that was there stays whole
                    var gone = Path.Combine(root, "nothing"); bool failed = false; try { Runner.PutInPlace(gone, dest, Path.Combine(root, "before")); } catch (DirectoryNotFoundException) { failed = true; }
                    if (!failed || File.ReadAllText(Path.Combine(dest, "src", "main.rs")) != "two" || !File.Exists(exe)) throw new Exception("the build that was there is damaged");
                }
                finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
            });
            //--next
        }
    }
}
