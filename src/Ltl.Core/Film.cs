// The video of a run (VIDEO=1): only the game's window is filmed, also when other windows cover it; never the screen, no mouse pointer and no
// sound. FFmpeg does it with Windows' own window capture and the graphics card's own encoder, as H.264, which every Windows plays.
// Filming costs a few fps, so such a run never counts (RunValid): the Benchmark window makes one more run for it.
//   the timing starts   -> filming starts, into Data\Videos\recording.mkv
//   the test is over    -> only the timed seconds are kept, without encoding again: Data\Videos\<build> - <test> - <when>.mp4
//   <run>-video.txt     -> where it is and what it shows (RunVideo), beside the run's result as video.txt
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace Ltl
{
    sealed class Film
    {
        internal const int KeepEach = 3, DefaultBudgetGb = 15, MostGb = 4;   // (the newest of each build and test; all videos together; one recording)
        const int Longest = 900;               // s: no test comes near it
        public static string Folder => Path.Combine(Lab.Data, "Videos");
        static string Raw => Path.Combine(Folder, "recording.mkv");
        internal static string Note(string label) => Lab.R(label + "-video.txt");

        readonly string label, build, test; readonly Action<string> say; readonly Thread starting; readonly List<string> said = new List<string>();
        readonly Size drawn; Process ffmpeg; string by; Thread reading; DateTime began, ended; volatile bool over;

        // Why nothing can be filmed now; null: it can. (Twice its size: the recording, and the video cut from it.)
        internal static string NoRoom() => DiskRoom.Short(new[] { Folder }, Captures.KeepFreeGb + 2 * MostGb);

        // Returns at once. window: the game's, asked for again at every try; drawn: the size of the game's picture, whatever the window makes of it; empty: not known.
        internal Film(string label, string build, string test, string vendor, Func<IntPtr> window, Size drawn, Action<int> started, Action<string> say)
        {
            this.label = label; this.build = build; this.test = test; this.drawn = drawn; this.say = say; File.Delete(Note(label));
            starting = new Thread(() => { try { Start(vendor, window, started); } catch (Exception e) { Diagnostics.Log("film", e, label); say($"{label}: not filmed: {e.Message}"); } }) { IsBackground = true, Name = "film" };
            starting.Start();
        }
        // For a test whose timing begins at once: until pictures come in.
        internal void Wait(int ms) => starting.Join(ms);

        // The card's own encoder; where that gives up at once (an old card, an old driver), the processor.
        void Start(string vendor, Func<IntPtr> window, Action<int> started)
        {
            if (NoRoom() is string full) { say($"{label}: not filmed: {full}"); return; }
            Directory.CreateDirectory(Folder);
            foreach (var one in Encoders.ContainsKey(vendor) ? new[] { vendor, "" } : new[] { "" })
            {
                by = one;                 var w = window(); if (over || w == IntPtr.Zero) return;
                lock (said) said.Clear(); began = DateTime.UtcNow;
                var start = new ProcessStartInfo(Tool("ffmpeg")) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardError = true, WorkingDirectory = Folder };
                foreach (var a in Words(by, w, began)) start.ArgumentList.Add(a);
                var p = ffmpeg = Process.Start(start); started(p.Id);
                reading = new Thread(() => { try { while (p.StandardError.ReadLine() is string l) lock (said) { said.Add(l); if (said.Count > 40) said.RemoveAt(0); } } catch (Exception e) { Diagnostics.Skipped(e); } }) { IsBackground = true }; reading.Start();
                if (!p.WaitForExit(2500)) { say($"{label}: filmed for its video, by {(by == "" ? "the processor" : "the graphics card's own encoder")}. This run doesn't count"); return; }
                if (over) return;
                say($"{label}: {(by == "" ? "the processor" : "the graphics card's encoder")} could not film it: {Said()}");
            }
        }
        string Said() { reading?.Join(1000); lock (said) return string.Join(" / ", said.Where(l => l.Trim() != "").TakeLast(3)); }

        // By the maker of the card the game draws on: the device its pictures lie on, how they get from there to the encoder, and the encoder.
        // A fixed quality, not a fixed size: a size is shared out over 60 pictures a second, and a game at 30 got half of it.
        // NVIDIA's is measured (RTX 5070 Ti, 25 Dec 2026: 3 to 4 fps of 50, most of it for reading the window); AMD's and Intel's follow FFmpeg's own notes and are not tried yet.
        internal static readonly Dictionary<string, (string Device, string To, string Encoder)> Encoders = new()
        {
            ["nvidia"] = (",vendor_id=0x10de", "", "h264_nvenc -profile:v high -preset p4 -tune hq -rc vbr -cq 17 -b:v 0 -maxrate 100M -bufsize 200M -spatial-aq 0"),
            ["amd"] = (",vendor_id=0x1002", "", "h264_amf -profile:v high -quality quality -rc cqp -qp_i 18 -qp_p 20"),
            ["intel"] = (",vendor_id=0x8086", ",hwmap=derive_device=qsv,format=qsv", "h264_qsv -profile:v high -preset medium -global_quality 19"),
            [""] = ("", ",hwdownload,format=bgra,format=yuv420p", "libx264 -preset ultrafast -crf 18"),
        };
        // (The window's title bar and borders FFmpeg leaves out by itself. Its picture's shape is seen to afterwards: Shaped.)
        // Windows hands over no picture sooner than one of this many parts of a second after the last. At 60, a 144 Hz screen beside the game's own (pictures came at its pace)
        // gave only every third of its refreshes: 48 pictures a second at most (1 Jan 2027). At 75 it is every second one, 72, and a 60 Hz screen still gives all of its 60.
        internal const int MostPictures = 75;
        // (thread_queue_size: some eight seconds wait in memory while a hard disk is busy; with FFmpeg's own eight pictures the film stood still for as long)
        // (enc_time_base: else each picture's time is rounded to a 60th of a second, and two can get the same)
        // The video's clock begins at `began`: so the Lab's own time of the test's start tells where in the video that is.
        internal static List<string> Words(string by, IntPtr window, DateTime began)
        {
            var (device, to, encoder) = Encoders[by];
            return new[] { "-hide_banner", "-nostats", "-loglevel", "warning", "-y", "-init_hw_device", "d3d11va=card:" + device, "-filter_hw_device", "card", "-filter_complex",
                $"gfxcapture=hwnd={window.ToInt64()}:capture_cursor=0:display_border=0:max_framerate={MostPictures}:width=-2:height=-2:resize_mode=scale_aspect,{Clock(began)}{to}[v]", "-map", "[v]", "-an", "-fps_mode", "passthrough", "-enc_time_base", "filter", "-c:v" }
                .Concat(encoder.Split(' ')).Concat(new[] { "-bf", "0", "-g", "30", "-thread_queue_size", "512", "-t", Longest.ToString(), "-fs", ((long)MostGb << 30).ToString(), Raw }).ToList();
        }
        internal static string Clock(DateTime began) => $"settb=1/90000,setpts='PTS-STARTPTS+(RTCSTART-{(began - DateTime.UnixEpoch).Ticks / 10})/1000000/TB'";
        // Ends the filming (FFmpeg's own way, "q": its file is whole then).
        internal void Stop()
        {
            over = true; starting.Join(10000); if (ffmpeg == null) return;
            if (!ffmpeg.HasExited) { try { ffmpeg.StandardInput.Write("q"); ffmpeg.StandardInput.Flush(); } catch (IOException gone) { Diagnostics.Skipped(gone); } if (!ffmpeg.WaitForExit(15000)) { ffmpeg.Kill(); ffmpeg.WaitForExit(5000); } }
            ended = ffmpeg.ExitTime.ToUniversalTime();
        }
        internal void Discard() { try { Stop(); File.Delete(Raw); } catch (Exception e) { Diagnostics.Log("film", e, label); } }

        // The run is over: its timed seconds become the video, and the oldest videos go. timed: the run's -timed.txt.
        internal void Keep(string[] timed)
        {
            Stop(); if (ffmpeg == null) return;
            try
            {
                if (!File.Exists(Raw)) { say($"{label}: no video: {Said()}"); return; }
                if (!DateTime.TryParse(U.Key(timed, "start_utc"), U.Inv, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var from) || !U.TryD(U.Key(timed, "seconds"), out var seconds)) { say($"{label}: no video: the timing never started"); return; }
                var pictures = Pictures(Raw); var cut = Part.Of(pictures, (from - began).TotalSeconds, seconds, (ended - began).TotalSeconds, out var why);
                if (cut == null) { say($"{label}: no video: {why}"); return; }
                var file = Free(Named(build, test, began.ToLocalTime()));
                Run("ffmpeg", CutWords(Raw, file + ".part", cut, by is "nvidia" or "")); File.Delete(Raw); File.Move(Shaped(file + ".part", cut), file, true);
                U.Write(Note(label), string.Join("\r\n", RunVideo.Lines(file, Lab.Root, cut.Start - cut.First, cut.Seconds, FlightTrim.Zones(timed, "zones")).Concat(new[] { "BUILD=" + build, "TEST=" + test })) + "\r\n");
                say($"{label}: its video: {file} ({new FileInfo(file).Length >> 20} MB, {cut.Seconds:0} s{(cut.Early ? ", its end is missing" : "")})");
                Tidy();
            }
            catch (Exception e) { Diagnostics.Log("film", e, label); say($"{label}: no video: {e.Message}"); }
            finally { try { File.Delete(Raw); foreach (var f in Directory.GetFiles(Folder, "*.part")) File.Delete(f); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
        }
        // What is kept of a recording, in its own seconds: from First (a picture that is whole by itself), the test from Start on, for Seconds.
        internal sealed record Part(double First, double Start, double Seconds, bool Early)
        {
            // pictures: each one's second, and whether it is whole by itself. end: when the filming ended. null: the test is not in it (why).
            internal static Part Of(IList<(double At, bool Whole)> pictures, double start, double seconds, double end, out string why)
            {
                why = "nothing was filmed"; if (pictures.Count == 0) return null; bool early = end < start + seconds - 1; if (early) seconds = end - start;
                double first = pictures[0].At, last = pictures[^1].At;
                // (a flight that crashed: its timing was never cut to the flight, and began before the film did)
                if (early && first > start) { seconds -= first - start; start = first; }
                why = FormattableString.Invariant($"the test, {start:0.0} to {start + seconds:0.0} s, is not in what was filmed, {first:0.0} to {last:0.0} s");
                if (first > start || seconds < 3 && early || last < start + Math.Min(seconds, 3) - 1) return null;
                // (never a second past the last picture: a player sent there fails)
                why = null; return new Part(pictures.Where(p => p.Whole && p.At <= start).Select(p => p.At).DefaultIfEmpty(first).Last(), start, Math.Min(seconds, last - start), early);
            }
        }
        // (seek_timestamp: by the film's own clock, not from its first picture. No edit list: players leave out pictures by it. marked: NVIDIA's encoder and
        //  the processor make the video's colors by the rules of BT.601, and a player that isn't told takes others for a picture this large; what AMD's and Intel's do is not known here.
        //  It is said twice, in the pictures and in the file around them: the file would keep what the window had, RGB. Without primaries it says nothing.)
        internal static List<string> CutWords(string from, string to, Part cut, bool marked) => new List<string> { "-hide_banner", "-loglevel", "error", "-y", "-seek_timestamp", "1", "-ss", (cut.First + 0.001).ToString("0.000", U.Inv), "-i", from,
            "-t", (cut.Start + cut.Seconds + 1 - cut.First).ToString("0.000", U.Inv), "-c", "copy", "-avoid_negative_ts", "make_zero", "-use_editlist", "0" }
            .Concat(marked ? new[] { "-bsf:v", "h264_metadata=video_full_range_flag=0:matrix_coefficients=5", "-color_range", "tv", "-colorspace", "bt470bg" } : new[] { "-color_primaries", "unknown" }).Concat(new[] { "-movflags", "+faststart", "-f", "mp4", to }).ToList();
        // A game can put its picture into a window of another shape: squeezed to fill it, or between black bars. Then the film is made once more, in the picture's
        // own shape: by its marks alone not every player would show it so. Judged by a picture of the test itself, for before it there is a black loading screen.
        string Shaped(string film, Part cut)
        {
            var one = film + ".png.part"; var shaped = film + ".shaped.part";
            try
            {
                foreach (var at in new[] { 0.02, 0.2, 0.4, 0.6 })
                {
                    Run("ffmpeg", new[] { "-v", "error", "-y", "-ss", (cut.Start - cut.First + cut.Seconds * at).ToString("0.000", U.Inv), "-i", film, "-frames:v", "1", "-c:v", "png", "-f", "image2", "-update", "1", one });
                    using var b = Os.Pictures.Open(one); if (ShotCrop.Dark(b, new Rectangle(0, 0, b.Width, b.Height))) continue;
                    if (ShotCrop.Shape(b, drawn) is not var (keep, size)) return film;
                    Run("ffmpeg", ShapeWords(film, shaped, keep, size, by)); return shaped;
                }
            }
            catch (Exception e) { Diagnostics.Log("film", e, label); say($"{label}: its video keeps the window's shape: {e.Message}"); }
            return film;
        }
        internal static List<string> ShapeWords(string from, string to, Rectangle keep, Size size, string by) => new[] { "-v", "error", "-y", "-i", from, "-vf", $"crop={keep.Width}:{keep.Height}:{keep.X}:{keep.Y},scale={size.Width}:{size.Height}:flags=bicubic,setsar=1,format=nv12",
            "-fps_mode", "passthrough", "-enc_time_base", "filter", "-c:v" }.Concat(Encoders[by].Encoder.Split(' ')).Concat(new[] { "-bf", "0", "-g", "30", "-use_editlist", "0", "-movflags", "+faststart", "-f", "mp4", to }).ToList();
        internal static List<(double At, bool Whole)> Pictures(string video) =>
            Run("ffprobe", new[] { "-v", "error", "-select_streams", "v:0", "-show_entries", "packet=pts_time,flags", "-of", "csv=p=0", video }).Split('\n').Select(l => l.Trim().Split(',')).Where(p => p.Length > 1 && U.TryD(p[0], out _)).Select(p => (U.D(p[0]), p[1].Contains('K'))).OrderBy(p => p.Item1).ToList();

        internal static string Tool(string name) => Path.Combine(Path.GetDirectoryName(Tools.Get("ffmpeg").Path ?? throw new FileNotFoundException("FFmpeg is not on this PC")), Os.Name == "Linux" ? name : name + ".exe");
        static string Run(string tool, IEnumerable<string> words)
        {
            var start = new ProcessStartInfo(Tool(tool)) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true }; foreach (var w in words) start.ArgumentList.Add(w);
            using var p = Process.Start(start); p.StandardInput.Close(); var o = p.StandardOutput.ReadToEndAsync(); var e = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(300000)) { p.Kill(); throw new TimeoutException($"{tool} took more than 5 minutes"); }
            p.WaitForExit(); if (p.ExitCode != 0) throw new InvalidDataException($"{tool}: {e.Result.Trim()}"); return o.Result;
        }
        internal static string Named(string build, string test, DateTime at) => Regex.Replace($"{build} - {test} - {at.ToString("MMM d h.mm tt", U.Inv)}", @"[^\w .\-]", "_") + ".mp4";
        static string Free(string name) { var f = Path.Combine(Folder, name); for (int n = 2; File.Exists(f); n++) f = Path.Combine(Folder, Path.GetFileNameWithoutExtension(name) + $" ({n}).mp4"); return f; }

        // ---- room ----
        // Only what the Lab made, and only under the name it gave: a video that was renamed or moved stays.
        static void Tidy()
        {
            var all = Directory.GetFiles(Lab.Results, "*-video.txt").Select(n => (Note: n, Lines: U.Lines(n).ToArray())).Select(x => (x.Note, File: RunVideo.Read(x.Lines, Lab.Root)?.File, Kind: U.Key(x.Lines, "BUILD") + "|" + U.Key(x.Lines, "TEST")))
                .Where(x => x.File != null && Paths.In(x.File, Folder)).ToList();
            foreach (var gone in TooMany(all.Where(x => File.Exists(x.File)).Select(x => (x.File, x.Kind, new FileInfo(x.File).Length, File.GetLastWriteTimeUtc(x.File))), (long)Lab.GetInt("VideosGB", DefaultBudgetGb, 2, 2000) << 30))
                try { File.Delete(gone); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }   // (open in a player: it goes the next time)
        }
        internal static List<string> TooMany(IEnumerable<(string File, string Kind, long Bytes, DateTime At)> all, long most)
        {
            var count = new Dictionary<string, int>(); long sum = 0; var gone = new List<string>();
            foreach (var v in all.OrderByDescending(v => v.At))
            {
                int n = count[v.Kind] = count.GetValueOrDefault(v.Kind) + 1;
                if (n > KeepEach || sum + v.Bytes > most && sum > 0) gone.Add(v.File); else sum += v.Bytes;
            }
            return gone;
        }
    }
}
