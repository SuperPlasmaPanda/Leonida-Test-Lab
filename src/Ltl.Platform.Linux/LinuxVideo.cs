// Videos read by ffmpeg, one picture after another through a pipe. The Lab brings a small one of its own (timer/linux/ffmpeg.sh: H.264 and VP9);
// what that can't read, or a PC it doesn't start on, is left to the system's own (package "ffmpeg").
// ffmpeg writes nothing to the disk; it tells each picture's moment (showinfo) beside the pictures themselves.
// ffmpeg.org/ffmpeg.html: -ss before -i, -copyts, -fps_mode passthrough; ffmpeg-filters.html: scale, showinfo.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Ltl
{
    sealed class LinuxVideos : IVideos
    {
        public bool Here => true;
        public IVideo Open(string file, int width = 0)
        {
            if (!File.Exists(file)) throw new FileNotFoundException("The video is not there: " + file, file);
            try { return new LinuxVideo(file, width, Own("ffmpeg"), Own("ffprobe")); }
            catch (Exception e) when (e is NotSupportedException || e is IOException || e is UnauthorizedAccessException || e is System.ComponentModel.Win32Exception)
            {
                string ffmpeg = Sys.Program("ffmpeg"), probe = Sys.Program("ffprobe");
                if (ffmpeg == null || probe == null) throw new NotSupportedException("The Lab can't show this video by itself: it shows H.264 and VP9. For other kinds, get the package \"ffmpeg\" from your system's software store or package manager. (" + e.Message + ")", e);
                return new LinuxVideo(file, width, ffmpeg, probe);
            }
        }

        // The Lab's own, in Data/App with its licence, written from the program when it is missing or another version's.
        static readonly object one = new object();
        internal static string Own(string name)
        {
            var dir = Path.Combine(Lab.AppDir, "linux"); var file = Path.Combine(dir, name);
            lock (one)
            {
                Directory.CreateDirectory(dir);
                foreach (var part in new[] { "FFMPEG-LICENSE.txt", name })
                {
                    byte[] bytes; using (var s = typeof(LinuxVideos).Assembly.GetManifestResourceStream("Ltl." + part)) { bytes = new byte[s.Length]; s.ReadExactly(bytes); }
                    var f = Path.Combine(dir, part); if (File.Exists(f) && File.ReadAllBytes(f).AsSpan().SequenceEqual(bytes)) continue;
                    File.WriteAllBytes(f + ".new", bytes); if (part == name && !OperatingSystem.IsWindows()) File.SetUnixFileMode(f + ".new", (UnixFileMode)0b111_101_101); File.Move(f + ".new", f, true);
                }
            }
            return file;
        }
    }

    sealed class LinuxVideo : IVideo
    {
        readonly string file, ffmpeg, colors, everyPicture; readonly double length; readonly Stack<int[]> free = new Stack<int[]>(); Reader now; IVideoPicture first;
        public int Width { get; } public int Height { get; }

        public LinuxVideo(string file, int width, string ffmpeg, string probe)
        {
            this.file = file; this.ffmpeg = ffmpeg;
            var said = U.Run(probe, "-v error -select_streams v:0 -show_entries stream=width,height,color_space:format=duration -of default=nw=1 " + U.Quote("file:" + file), null, 15000).Split('\n');
            string Of(string key) => said.FirstOrDefault(l => l.StartsWith(key + "="))?.Substring(key.Length + 1).Trim();
            if (!int.TryParse(Of("width"), out int w) || !int.TryParse(Of("height"), out int h) || w <= 0 || h <= 0) throw new NotSupportedException("ffmpeg can't read this video.");
            // (a file that doesn't say which colors it means: the usual ones for its size, as Windows takes it)
            colors = Of("color_space") is null or "unknown" && h >= 720 ? ":in_color_matrix=bt709" : "";
            var version = Regex.Match(U.Run(ffmpeg, "-version", null, 15000), @"ffmpeg version n?(\d+)\.(\d+)"); everyPicture = version.Success && (int.Parse(version.Groups[1].Value), int.Parse(version.Groups[2].Value)).CompareTo((5, 1)) < 0 ? "-vsync" : "-fps_mode";   // (Ubuntu 22.04 has 4.4)
            double.TryParse(Of("duration"), NumberStyles.Float, CultureInfo.InvariantCulture, out length);
            Width = width > 0 && width < w ? width & ~1 : w; Height = Width == w ? h : (int)Math.Round(h * (double)Width / w) & ~1;
            Seek(0);
        }

        public IVideoPicture Next() { var p = first ?? now.Next(); first = null; return p; }
        // (ffmpeg begins with the first picture that came after the second it is given. The one shown at `second` came before it, and in a video with
        // a standstill long before: asked for from earlier and earlier)
        public void Seek(double second)
        {
            if (length > 0) second = Math.Min(second, length); second = Math.Max(0, second);
            foreach (var before in new[] { 0.5, 10, second })
            {
                Stop(); double from = Math.Max(0, second - before); now = new Reader(this, from); first = now.Next(); if (first != null && first.At <= second + 0.0005 || from == 0) return;
            }
        }
        void Stop() { first?.Dispose(); first = null; now?.Dispose(); now = null; }
        public void Dispose() => Stop();
        int[] Room() { lock (free) return free.Count > 0 ? free.Pop() : new int[Width * Height]; }
        void Back(int[] px) { lock (free) free.Push(px); }

        // One ffmpeg from one second of the video on. It waits by itself when nobody takes its pictures: a pipe holds only a little.
        sealed class Reader : IDisposable
        {
            readonly LinuxVideo of; readonly Process p; readonly Stream pictures; readonly Queue<double> times = new Queue<double>(); readonly StringBuilder wrong = new StringBuilder(); bool told, any;
            static readonly Regex Time = new Regex(@"\bn: *\d+ .*?\bpts_time:(-?[\d.]+(?:e[-+]?\d+)?)", RegexOptions.CultureInvariant);
            public Reader(LinuxVideo of, double from)
            {
                this.of = of; var size = of.Width + ":" + of.Height;
                var psi = new ProcessStartInfo(of.ffmpeg) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true };
                foreach (var a in new[] { "-hide_banner", "-nostdin", "-nostats", "-loglevel", "info", "-ss", from.ToString("0.######", CultureInfo.InvariantCulture), "-copyts", "-i", "file:" + of.file, "-map", "0:v:0", "-an", "-sn",
                    "-vf", $"scale={size}:flags=bilinear{of.colors},format=bgra,showinfo=checksum=0", of.everyPicture, "passthrough", "-f", "rawvideo", "-" }) psi.ArgumentList.Add(a);
                p = Process.Start(psi); p.StandardInput.Close(); pictures = p.StandardOutput.BaseStream;
                new Thread(Listen) { IsBackground = true, Name = "video times" }.Start();
            }
            void Listen()
            {
                try
                {
                    for (string l; (l = p.StandardError.ReadLine()) != null;)
                    {
                        var m = l.Contains("showinfo") ? Time.Match(l) : Match.Empty;
                        lock (times) { if (m.Success) { times.Enqueue(double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)); Monitor.PulseAll(times); } else if (l.Contains("rror") && wrong.Length < 500) wrong.AppendLine(l); }
                    }
                }
                catch (Exception e) when (e is IOException || e is ObjectDisposedException || e is InvalidOperationException) { }   // (closed in the middle)
                lock (times) { told = true; Monitor.PulseAll(times); }
            }
            public IVideoPicture Next()
            {
                var px = of.Room(); int got = pictures.ReadAtLeast(MemoryMarshal.AsBytes(px.AsSpan()), px.Length * 4, false);
                if (got < px.Length * 4)
                {
                    of.Back(px); lock (times) { while (!told) Monitor.Wait(times); if (!any && wrong.Length > 0) throw new NotSupportedException("ffmpeg can't read this video: " + wrong.ToString().Trim()); }
                    return null;
                }
                any = true; lock (times) { while (times.Count == 0 && !told) Monitor.Wait(times); if (times.Count == 0) throw new IOException("ffmpeg did not say when a picture of the video came"); return new Picture(of, px, times.Dequeue()); }
            }
            public void Dispose()
            {
                try { if (!p.HasExited) p.Kill(); } catch (Exception skipped) when (skipped is InvalidOperationException || skipped is System.ComponentModel.Win32Exception) { }
                p.WaitForExit(2000); p.Dispose();
            }
        }
        sealed class Picture : IVideoPicture
        {
            readonly LinuxVideo of; int[] px; public double At { get; } public Picture(LinuxVideo of, int[] px, double at) { this.of = of; this.px = px; At = at; }
            public void CopyTo(int[] pixels) => px.CopyTo(pixels, 0);
            public void Dispose() { if (px != null) of.Back(px); px = null; }
        }
    }
}
