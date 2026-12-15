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
        long lastTicks = -1, files;
        public readonly List<string> Folders = new List<string>();

        public CacheWatch(IEnumerable<string> folders)
        {
            foreach (var f in folders)
            {
                if (string.IsNullOrEmpty(f) || !Directory.Exists(f) || Folders.Any(x => string.Equals(x, f, StringComparison.OrdinalIgnoreCase))) continue;
                try
                {
                    var w = new FileSystemWatcher(f) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite, InternalBufferSize = 64 * 1024 };
                    w.Created += (s, e) => Seen(e.FullPath); w.Changed += (s, e) => Seen(e.FullPath); w.Renamed += (s, e) => Seen(e.FullPath);
                    w.Error += (s, e) => Grew();   // (too many changes at once for Windows to list: that is growth too)
                    w.EnableRaisingEvents = true; watchers.Add(w); Folders.Add(f);
                }
                catch { }
            }
        }
        // Not shaders, though kept beside them: larp builds' DirectStorage cache (dstorage\data.bin, written while the game
        // streams the world) and log files. A write there says nothing about shaders still being made.
        public static bool NotShaders(string path)
        {
            if (string.IsNullOrEmpty(path)) return true;
            var parts = path.Split('\\', '/');
            if (parts.Any(p => p.Equals("dstorage", StringComparison.OrdinalIgnoreCase) || p.Equals("logs", StringComparison.OrdinalIgnoreCase))) return true;
            try { var ext = Path.GetExtension(path); return ext.Equals(".log", StringComparison.OrdinalIgnoreCase) || ext.Equals(".err", StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }
        void Seen(string path) { try { if (!NotShaders(path)) Grew(); } catch { } }
        void Grew() { Interlocked.Increment(ref files); Interlocked.Exchange(ref lastTicks, DateTime.UtcNow.Ticks); }

        // Seconds since a file in the caches last changed; null when none has since the watch began (or nothing is watched).
        public double? QuietSeconds { get { long t = Interlocked.Read(ref lastTicks); return t < 0 ? (double?)null : (DateTime.UtcNow.Ticks - t) / 1e7; } }
        public long Changes => Interlocked.Read(ref files);
        public bool Watching => watchers.Count > 0;

        public void Dispose() { foreach (var w in watchers) { try { w.EnableRaisingEvents = false; w.Dispose(); } catch { } } watchers.Clear(); }
    }
}
