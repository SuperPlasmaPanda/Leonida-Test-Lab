// Nothing of the Lab's outside its own folder (NativeParts.cs, OwnTemp.cs).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    public static class PortableChecks
    {
        public static void Run(Action<string, Action> step)
        {
            step("portable: carried libraries in a folder of their own, older ones removed", () =>
            {
                var at = Path.Combine(Path.GetTempPath(), "ltl-parts-" + Guid.NewGuid().ToString("N"));
                try
                {
                    var one = new List<(string, byte[])> { ("a.dll", new byte[] { 1, 2 }), ("b.dll", new byte[] { 3 }) }; var dir = NativeParts.Unpack(at, one);
                    File.WriteAllText(Path.Combine(dir, "a.dll"), "changed"); if (NativeParts.Unpack(at, one) != dir || !File.ReadAllBytes(Path.Combine(dir, "a.dll")).SequenceEqual(new byte[] { 1, 2 })) throw new Exception("a changed library was not put right");
                    one[1] = ("b.dll", new byte[] { 4 }); var next = NativeParts.Unpack(at, one); if (next == dir || Directory.GetDirectories(at).Single() != next || Directory.GetFiles(next).Length != 2) throw new Exception(string.Join(", ", Directory.GetFileSystemEntries(at, "*", SearchOption.AllDirectories)));
                }
                finally { Directory.Delete(at, true); }
            });
            step("portable: libraries another open Lab has loaded stay, all of them", () =>
            {
                var at = Path.Combine(Path.GetTempPath(), "ltl-inuse-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(at);
                var from = OperatingSystem.IsWindows() ? Path.Combine(Environment.SystemDirectory, "version.dll") : File.ReadLines("/proc/self/maps").Select(l => l.Substring(l.LastIndexOf(' ') + 1)).First(f => Path.GetFileName(f).StartsWith("libm.so"));
                try
                {
                    var library = Path.Combine(at, "loaded.dll"); File.Copy(from, library); File.WriteAllText(Path.Combine(at, "not loaded.dll"), "x"); if (!CoreChecks.Soon(() => !NativeParts.InUse(at))) throw new Exception("in use before it is loaded");
                    var held = System.Runtime.InteropServices.NativeLibrary.Load(library);
                    try { NativeParts.Remove(at); if (!NativeParts.InUse(at) || Directory.GetFiles(at).Length != 2) throw new Exception("taken away from a program that uses it"); }
                    finally { System.Runtime.InteropServices.NativeLibrary.Free(held); }
                    if (!CoreChecks.Soon(() => { NativeParts.Remove(at); return !Directory.Exists(at); })) throw new Exception("still there when nothing uses it");
                }
                finally { if (Directory.Exists(at)) Directory.Delete(at, true); }
            });
            step("portable: only old temporary files are removed", () =>
            {
                var at = Path.Combine(Path.GetTempPath(), "ltl-temp-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(Path.Combine(at, "old", "in")); File.WriteAllText(Path.Combine(at, "new.txt"), "x"); File.WriteAllText(Path.Combine(at, "old.txt"), "x");
                try
                {
                    File.SetLastWriteTimeUtc(Path.Combine(at, "old.txt"), DateTime.UtcNow.AddDays(-9)); Directory.SetLastWriteTimeUtc(Path.Combine(at, "old"), DateTime.UtcNow.AddDays(-9)); OwnTemp.Sweep(at, DateTime.UtcNow.AddDays(-3));
                    var left = string.Join(",", Directory.GetFileSystemEntries(at).Select(Path.GetFileName)); if (left != "new.txt") throw new Exception("left: " + left);
                }
                finally { Directory.Delete(at, true); }
            });
        }
    }
}
