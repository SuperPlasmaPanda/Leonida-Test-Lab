// Small readings of the files Linux keeps about itself (/proc, /sys). A file that is not there, or that this person may not
// read, is null: the reading is then left empty, never made up.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class Sys
    {
        // A file the program carries inside it, put in its place whole when it is missing or another version's. Written under a name of
        // its own first: the window and an agent can start at once. False: it was there already.
        public static bool Unpack(string name, string file, bool program = false)
        {
            byte[] bytes; using (var s = typeof(Sys).Assembly.GetManifestResourceStream("Ltl." + name) ?? throw new FileNotFoundException("This Test Lab was built without its file " + name)) { bytes = new byte[s.Length]; s.ReadExactly(bytes); }
            if (File.Exists(file) && File.ReadAllBytes(file).AsSpan().SequenceEqual(bytes)) return false;
            Directory.CreateDirectory(Path.GetDirectoryName(file)); var part = $"{file}.new-{Environment.ProcessId}-{Environment.CurrentManagedThreadId}";
            try { File.WriteAllBytes(part, bytes); if (program && !OperatingSystem.IsWindows()) File.SetUnixFileMode(part, (UnixFileMode)0b111_101_101); File.Move(part, file, true); }
            finally { File.Delete(part); }
            return true;
        }
        public static string Text(string file)
        {
            try { return File.ReadAllText(file).Trim(); }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }
        public static long? Whole(string file) => long.TryParse(Text(file), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : (long?)null;
        public static string[] Lines(string file) => Text(file)?.Split('\n') ?? new string[0];
        public static string[] Folders(string dir, string pattern = "*")
        {
            try { return Directory.GetDirectories(dir, pattern); }
            catch (IOException) { return new string[0]; }
            catch (UnauthorizedAccessException) { return new string[0]; }
        }
        // (realpath: /sys is links within links, "device" in a card's folder is told from where that folder really is, which
        // .NET's own link reader does not follow)
        [System.Runtime.InteropServices.DllImport("libc", EntryPoint = "realpath")] static extern IntPtr RealPath(string path, IntPtr into);
        [System.Runtime.InteropServices.DllImport("libc", EntryPoint = "free")] static extern void Free(IntPtr p);
        public static string Link(string path) { var p = RealPath(path, IntPtr.Zero); if (p == IntPtr.Zero) return null; try { return System.Runtime.InteropServices.Marshal.PtrToStringUTF8(p); } finally { Free(p); } }
        // "Name: 123 kB" lines (/proc/meminfo, /proc/<pid>/status) or "name 123" (/proc/vmstat), the first number of each.
        public static Dictionary<string, long> Numbers(string file)
        {
            var d = new Dictionary<string, long>();
            foreach (var l in Lines(file))
            {
                var p = l.Split(new[] { ':', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (p.Length > 1 && long.TryParse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)) d[p[0]] = v;
            }
            return d;
        }
        // A program of this system: its full path, null when it is not installed.
        public static string Program(string name) => (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':').Where(d => d != "").Concat(new[] { "/usr/bin", "/usr/games" })
            .Select(d => Path.Combine(d, name)).FirstOrDefault(File.Exists);
        // What a program of this system said; null when it is not installed or did not answer in time.
        // .NET ignores the signal "nobody reads you any more" (SIGPIPE), and what it starts would too: nvidia-smi ran on for ever when the Lab
        // was closed in the middle of a test. env gives the program the signal back (it becomes the program: the same process id).
        public static void EndsWithItsReader(System.Diagnostics.ProcessStartInfo psi)
        {
            var env = Program("env"); if (env == null || !System.IO.File.Exists(psi.FileName) || !GivesSignal(env)) return;   // (a program that is not there fails as before, by its own name)
            psi.Arguments = $"--default-signal=PIPE {U.Quote(psi.FileName)} {psi.Arguments}"; psi.FileName = env;
        }
        // (not every env can: the one of Ubuntu 25.10 ends with an error, and nothing would start. Asked once)
        static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> gives = new();
        static bool GivesSignal(string env) => gives.GetOrAdd(env, e => U.Run(e, "--default-signal=PIPE true", null, 8000) == "");
        public static string Ask(string name, string args, int timeoutMs = 8000) { var p = Program(name); if (p == null) return null; var o = U.Run(p, args, null, timeoutMs); return o.StartsWith("error: ") ? null : o; }
    }
}
