// Is the game still making shaders? Watched where they are kept: the build's own cache folder (Data\Cache\<build>, or
// the folder its CACHE_DIR setting names) and the graphics driver's own shader cache. Every file the game or the driver
// creates or writes there is a shader or pipeline being made. Windows tells the Test Lab of each one (a folder watch),
// so nothing is scanned while the game runs, however many files the cache holds (VODKA's: 176,000).
//
// Why not the game's CPU or its disk writes alone (15 Dec 2026): VODKA 0.7.3 compiling on its start screen with two
// workers used 2 of 12 threads (20% of the PC) and wrote in bursts, so a 20 s median often read "menu", and a warm-up
// still compiling was stopped as "not compiling for 5 min" after 99 min.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace Ltl
{
    sealed class CacheWatch : IDisposable
    {
        readonly List<FileSystemWatcher> watchers = new List<FileSystemWatcher>();
        double last = -1; long files;   // (last: by Runner.Clock, as every time here but the files' own)
        // How many bytes of shaders were made: what the changed shader files grew by (asked for with ShaderBytes).
        readonly object gate = new object(); readonly HashSet<string> changed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, long> size = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        readonly DateTime begun = DateTime.UtcNow; readonly List<string> own = new List<string>(); long bytes, ownBytes; bool known;
        const long KnownAt = 20L << 20, PackAt = 1L << 20;
        // Files looked at each time, with when they last grew: Windows tells nothing about a file that is kept open and
        // written to (LMB 0.8.0 keeps all its shaders in one blobs.data and one shaders.data: 0.9 MB/s, no event). So the
        // big ones there at the start, and every changed one for a minute after it last grew (a big one: always).
        readonly Dictionary<string, double> look = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        public readonly List<string> Folders = new List<string>();

        // driver: the graphics driver's own cache folders (watched too, but they say nothing about where the build keeps its shaders).
        public CacheWatch(IEnumerable<string> folders, IEnumerable<string> driver = null)
        {
            var build = folders.ToList();
            foreach (var f in build.Concat(driver ?? new string[0]))
            {
                if (string.IsNullOrEmpty(f) || !Directory.Exists(f) || Folders.Any(x => string.Equals(x, f, StringComparison.OrdinalIgnoreCase))) continue;
                try
                {
                    var w = new FileSystemWatcher(f) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite, InternalBufferSize = 64 * 1024 };
                    w.Created += (s, e) => Seen(e.FullPath); w.Changed += (s, e) => Seen(e.FullPath); w.Renamed += (s, e) => { lock (gate) { changed.Remove(e.OldFullPath); if (size.TryGetValue(e.OldFullPath, out var was)) { size.Remove(e.OldFullPath); size[e.FullPath] = was; } } Seen(e.FullPath); };
                    w.Error += (s, e) => Grew();   // (too many changes at once for Windows to list: that is growth too)
                    w.EnableRaisingEvents = true; watchers.Add(w); Folders.Add(f); if (build.Contains(f)) own.Add(Paths.Folder(f));
                }
                catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            }
            // Is this where the build keeps its shaders? Only when a real cache of them (20 MB) is there, now or once made.
            long have = 0;
            foreach (var f in Folders)
                try
                {
                    bool o = own.Contains(Paths.Folder(f));
                    foreach (var fi in new DirectoryInfo(f).EnumerateFiles("*", SearchOption.AllDirectories))
                    {
                        if (NotShaders(fi.FullName)) continue; if (o) have += fi.Length;
                        if (fi.Length >= PackAt) lock (gate) { size[fi.FullName] = new FileInfo(fi.FullName).Length; look[fi.FullName] = Runner.Clock; }
                    }
                }
                catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            known = have >= KnownAt;
        }
        // Bytes of shaders written to the caches since the watch began, or -1 when it is not known where this build keeps
        // them (then the game's whole disk writes are all there is to go by). A new file counts whole, an older one by what it grew.
        public long ShaderBytes
        {
            get
            {
                lock (gate)
                {
                    double at = Runner.Clock; foreach (var p in changed) look[p] = at;
                    foreach (var p in look.Keys.ToList())
                        try
                        {
                            var fi = new FileInfo(p); if (!fi.Exists) { look.Remove(p); continue; } long now = fi.Length;
                            if (!size.TryGetValue(p, out var was)) was = fi.CreationTimeUtc >= begun ? 0 : now;
                            size[p] = now; if (now <= was) { if (now < PackAt && at - look[p] > 60) look.Remove(p); continue; }
                            look[p] = at; if (!changed.Contains(p)) Grew();   // (grown without a word from Windows)
                            bytes += now - was; bool builds = own.Any(o => p.StartsWith(o, StringComparison.OrdinalIgnoreCase)); if (builds) ownBytes += now - was;
                            if (grown.Count > 2000) grown.RemoveAt(1); grown.Add($"{DateTime.UtcNow:HH:mm:ss.f},{(builds ? "build" : "driver")},{U.F((now - was) / 1048576.0, "0.0000")},{U.CsvField(Path.GetFileName(p))}");
                        }
                        catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                    changed.Clear(); if (ownBytes >= KnownAt) known = true;
                    return known ? bytes : -1;
                }
            }
        }
        // Which files grew, when and by how much (the newest 2000): whether it was the build's own cache or the driver's.
        readonly List<string> grown = new List<string> { "utc,whose,mb,file" };
        public List<string> Grown() { lock (gate) return grown.ToList(); }
        // Not shaders, though kept beside them: larp builds' DirectStorage cache (dstorage\: data.bin, VODKA 0.9's
        // zlib-*.dat, written while the game streams the world, 60-70 MB/s), nativ64's store of unpacked game data (inflated-reads\, 41 MB/s in a camera flight), log files, and the
        // game's own program made ready for this PC (images\*.dll), and Hustler's list of the shaders it has drawn with (drawn.bin, 0.08 MB
        // written anew in every flight: each test ran twice for it). A write there says nothing about shaders still being made.
        static readonly HashSet<string> OtherStores = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "texture_cache", "zlib_cache", "xma", "photos", "GameSave", "PersistentLocalStorage" };
        public static bool NotShaders(string path)
        {
            if (string.IsNullOrEmpty(path)) return true;
            var parts = path.Split('\\', '/');
            if (parts.Any(p => p.Equals("dstorage", StringComparison.OrdinalIgnoreCase) || p.Equals("inflated-reads", StringComparison.OrdinalIgnoreCase) || p.Equals("logs", StringComparison.OrdinalIgnoreCase))) return true;
            // (a build with a home of its own in there, OwnHome.cs: its stores of unpacked textures, data and sound, its saves and pictures)
            int home = Enumerable.Range(0, parts.Length - 1).FirstOrDefault(i => parts[i] == "home" && parts[i + 1] == "AppData", parts.Length); if (parts.Skip(home).Any(OtherStores.Contains)) return true;   // (only in there: the Lab itself may lie in a folder named photos)
            if (parts[^1].StartsWith("drawn.bin", StringComparison.OrdinalIgnoreCase)) return true;
            try { var ext = Path.GetExtension(path); return ext.Equals(".log", StringComparison.OrdinalIgnoreCase) || ext.Equals(".err", StringComparison.OrdinalIgnoreCase) || ext.Equals(".dll", StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }
        void Seen(string path) { try { if (NotShaders(path)) return; lock (gate) changed.Add(path); Grew(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
        void Grew() { Interlocked.Increment(ref files); Interlocked.Exchange(ref last, Runner.Clock); }

        // Seconds since a file in the caches last changed; null when none has since the watch began (or nothing is watched).
        public double? QuietSeconds { get { double t = Volatile.Read(ref last); return t < 0 ? (double?)null : Runner.Clock - t; } }
        public long Changes => Interlocked.Read(ref files);
        public bool Watching => watchers.Count > 0;

        public void Dispose() { foreach (var w in watchers) { try { w.EnableRaisingEvents = false; w.Dispose(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } } watchers.Clear(); }
    }
}
