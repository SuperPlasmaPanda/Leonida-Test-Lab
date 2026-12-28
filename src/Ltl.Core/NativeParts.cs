// The libraries the Lab's window needs that are not .NET code (WPF's own on Windows, the drawing and text ones on Linux). The program
// carries them (src/NativeParts.targets) and loads them here, before anything asks for them, so that nothing is unpacked outside the
// Lab's folder: Linux loads them from memory, Windows, which can't, from Data\App\Net.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Security.Cryptography;

namespace Ltl
{
    public static class NativeParts
    {
        const string Prefix = "Ltl.native/";
        static readonly Dictionary<string, IntPtr> loaded = new(StringComparer.OrdinalIgnoreCase);
        // Windows: call it after Lab.Init. program: the assembly that carries them.
        public static void Load(Assembly program)
        {
            var parts = program.GetManifestResourceNames().Where(n => n.StartsWith(Prefix)).Select(n => (Name: n.Substring(Prefix.Length), Bytes: Read(program, n)))
                .OrderByDescending(p => p.Name.StartsWith("vcruntime", StringComparison.OrdinalIgnoreCase)).ThenBy(p => p.Name, StringComparer.Ordinal).ToList();   // (the others need vcruntime)
            if (parts.Count == 0) throw new InvalidOperationException("the program was built without its libraries (src/NativeParts.targets)");
            AssemblyLoadContext.Default.ResolvingUnmanagedDll += (a, asked) => Find(asked);
            if (OperatingSystem.IsLinux())
            {
                // (all held until the last is loaded: a number that comes back names, to the system's loader, the library it had before)
                var held = new List<IDisposable>(); try { foreach (var p in parts) loaded[p.Name] = FromMemory(p.Name, p.Bytes, held); } finally { foreach (var h in held) h.Dispose(); }
                return;
            }
            var dir = Unpack(Path.Combine(Lab.AppDir, "Net"), parts); foreach (var p in parts) loaded[p.Name] = NativeLibrary.Load(Path.Combine(dir, p.Name));
        }
        static byte[] Read(Assembly from, string name) { using var s = from.GetManifestResourceStream(name); var b = new byte[s.Length]; s.ReadExactly(b); return b; }
        // (code asks for "libSkiaSharp", "libSkiaSharp.so" or "wpfgfx_cor3.dll")
        static IntPtr Find(string asked) => new[] { asked, asked + ".dll", asked + ".so", "lib" + asked + ".so" }.Select(n => loaded.GetValueOrDefault(n)).FirstOrDefault(h => h != IntPtr.Zero);

        // A folder named by what is in it: a new version never writes over files that an older one still runs from. Others are removed.
        internal static string Unpack(string home, List<(string Name, byte[] Bytes)> parts)
        {
            using var sum = IncrementalHash.CreateHash(HashAlgorithmName.SHA256); foreach (var p in parts) { sum.AppendData(System.Text.Encoding.UTF8.GetBytes(p.Name)); sum.AppendData(p.Bytes); }
            var dir = Path.Combine(home, Convert.ToHexString(sum.GetHashAndReset()).Substring(0, 16).ToLowerInvariant()); Directory.CreateDirectory(dir);
            foreach (var (name, bytes) in parts)
            {
                var f = Path.Combine(dir, name); if (File.Exists(f) && File.ReadAllBytes(f).AsSpan().SequenceEqual(bytes)) continue;
                var part = f + "." + Environment.ProcessId + ".new"; File.WriteAllBytes(part, bytes); File.Move(part, f, true);
            }
            foreach (var old in Directory.GetDirectories(home).Where(d => d != dir)) Remove(old);   // (one in use stays until the next start)
            return dir;
        }

        // ---------------- Linux: a file that is only in memory ----------------
        [DllImport("libc", SetLastError = true)] static extern int memfd_create(string name, uint flags);
        static IntPtr FromMemory(string name, byte[] bytes, List<IDisposable> held)
        {
            const uint CloseOnExec = 1, MayRun = 0x10;   // (MayRun: asked for from Linux 6.3 on, unknown before)
            int fd = memfd_create(name, CloseOnExec | MayRun); if (fd < 0) fd = memfd_create(name, CloseOnExec); if (fd < 0) throw new IOException($"no memory for {name} (error {Marshal.GetLastPInvokeError()})");
            var file = new Microsoft.Win32.SafeHandles.SafeFileHandle((IntPtr)fd, true); held.Add(file); RandomAccess.Write(file, bytes, 0);
            return NativeLibrary.Load("/proc/self/fd/" + fd);
        }

        [DllImport("libc")] static extern int setenv(string name, string value, int replace);
        // Where the graphics driver keeps what it compiles for the Lab's own window. Told to the driver in this process only: games the
        // Lab starts keep the person's own shader folder.
        public static void OwnDriverCache()
        {
            var dir = Path.Combine(Lab.AppDir, "Drawing"); Directory.CreateDirectory(dir); foreach (var n in new[] { "MESA_SHADER_CACHE_DIR", "__GL_SHADER_DISK_CACHE_PATH" }) setenv(n, dir, 1);
        }

        // What versions before 3.2 left outside the Lab's folder: .NET's unpacked libraries and the Linux recorder.
        // temp: the person's own folder for temporary files, asked before the Lab set its own.
        public static void ForgetOld(string temp)
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); if (string.IsNullOrEmpty(home)) return;
            var net = Path.Combine(OperatingSystem.IsWindows() ? temp : home, ".net");
            foreach (var name in OperatingSystem.IsWindows() ? new[] { "Leonida Test Lab" } : new[] { "leonida-test-lab", "ltl" })
            {
                // (a folder for each version: one that an open Lab uses keeps only itself)
                var own = Path.Combine(net, name); if (!Directory.Exists(own)) continue; foreach (var version in Directory.GetDirectories(own)) Remove(version);
                if (!Directory.EnumerateDirectories(own).Any()) Remove(own);
            }
            if (Directory.Exists(net) && !Directory.EnumerateFileSystemEntries(net).Any()) Remove(net);
            if (OperatingSystem.IsWindows()) return;
            var cache = Environment.GetEnvironmentVariable("XDG_CACHE_HOME"); Remove(Path.Combine(string.IsNullOrEmpty(cache) ? Path.Combine(home, ".cache") : cache, "leonida-test-lab"));
        }
        internal static void Remove(string dir) { try { if (Directory.Exists(dir) && !InUse(dir)) Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        // Whether a running program has a library in there loaded: another Lab that is open. Then all of it stays, also what that Lab
        // has not asked for yet, until a later start.
        internal static bool InUse(string dir)
        {
            if (OperatingSystem.IsWindows())
            {
                foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                    try { using (new FileStream(f, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { } }   // (Windows lets nobody write to a loaded library)
                    catch (IOException) { return true; } catch (UnauthorizedAccessException) { return true; }
                return false;
            }
            var under = Path.GetFullPath(dir).TrimEnd('/') + "/";
            foreach (var p in Directory.EnumerateDirectories("/proc").Where(p => char.IsAsciiDigit(Path.GetFileName(p)[0])))
                try { if (File.ReadLines(Path.Combine(p, "maps")).Any(l => l.Contains(under))) return true; } catch (IOException) { } catch (UnauthorizedAccessException) { }   // (gone by now, or another person's)
            return false;
        }
    }
}
