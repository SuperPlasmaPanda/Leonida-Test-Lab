// One finished video out of the films of two builds, to post: the same moment of the test side by side, and under each its fps and a graph of
// its frame times that runs along. The Lab draws the graph and the numbers as long pictures; FFmpeg slides them past while the films play.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;

namespace Ltl
{
    public static class SideBySide
    {
        // One build. Ms: its frame times over the test, one part after the other with no gap; Parts: how long each part was in that run. Filmed: they are the filmed run's own.
        public sealed record Side(string Name, string Detail, RunVideo Film, double[] Ms, IList<double> Parts, double Fps, double Low, bool Filmed);
        // A piece of the video: From is in the part's own seconds.
        internal sealed record Clip(int Part, double From, double Seconds);

        const int W = 1920, H = 1080, FilmH = 810, GraphX = 300, GraphW = 630, GraphH = 132, GraphY = 72, PerSecond = 120, EndSeconds = 4;
        const int NumW = 216, NumH = 104, PartW = 300, PartH = 48;
        const double BriefSeconds = 30, BriefMb = 22;   // (chats take 25 MB a file)
        internal static readonly string[] Colours = { "#F2709C", "#4FD1C5" };
        const string Ground = "#120F18", Dim = "#A39AB3", Bright = "#F4F1F8", Grid = "#2C2638";

        internal static Func<string> Ffmpeg = () => Film.Tool("ffmpeg");   // (the checks put another one here)

        // The pieces: every part whole, or the middle seconds of each.
        internal static List<Clip> Clips(IList<(double From, double To)> a, IList<(double From, double To)> b, bool brief)
        {
            var o = new List<Clip>(); int parts = Math.Min(a.Count, b.Count);
            for (int i = 0; i < parts; i++)
            {
                double both = Math.Min(a[i].To - a[i].From, b[i].To - b[i].From), take = brief ? Math.Min(BriefSeconds / parts, both) : both; take = Math.Floor(take * 60 + 0.01) / 60;
                if (take > 0) o.Add(new Clip(i, brief ? (both - take) / 2 : 0, take));
            }
            return o;
        }
        // How long the video gets.
        internal static double Length(RunVideo a, RunVideo b, bool brief) => Clips(a.Parts, b.Parts, brief).Sum(c => c.Seconds) + EndSeconds;
        // The frames of one piece: when each began, in the piece's seconds, and how long it took.
        internal static List<(double At, double Ms)> FramesIn(double[] ms, IList<double> parts, Clip c)
        {
            var o = new List<(double, double)>(); double t = 0, from = parts.Take(c.Part).Sum() + c.From; foreach (var m in ms) { if (t >= from && t < from + c.Seconds) o.Add((t - from, m)); t += m / 1000; }
            return o;
        }
        // The fps over the last second before `at` (of what there is of it); null: no frame yet.
        internal static double? FpsAt(List<(double At, double Ms)> frames, double at)
        {
            var last = frames.Where(f => f.At < at && f.At >= at - 1).ToList(); return last.Count == 0 ? null : 1000 * last.Count / last.Sum(f => f.Ms);
        }

        // Makes the video. encoder: the maker of the graphics card, as Film.Encoders names it; the processor takes over when the card can't.
        public static void Make(Side a, Side b, IList<string> parts, bool brief, string vendor, string to, Action<double> progress, CancellationToken stop)
        {
            var clips = Clips(a.Film.Parts, b.Film.Parts, brief); if (clips.Count == 0) throw new InvalidDataException("The two films have no part of the test in common.");
            var dir = OwnFolder(Path.GetDirectoryName(to)); var made = Path.Combine(dir, "video.mp4");
            try
            {
                Draw(a, b, parts, clips, dir); double seconds = clips.Sum(c => c.Seconds) + EndSeconds;
                foreach (var by in Film.Encoders.ContainsKey(vendor) && vendor != "" ? new[] { vendor, "" } : new[] { "" })
                    try { Run(Words(a.Film, b.Film, clips, dir, by, brief ? BriefMb * 8000 / seconds : 0, made), s => progress(Math.Min(1, s / seconds)), stop); break; }
                    catch (InvalidDataException e) when (by != "") { Diagnostics.Log("side by side", e, by); }
                File.Move(made, to, true);
            }
            finally { try { Directory.Delete(dir, true); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
        }

        // Where one video is put together. Each has a folder of its own, as two can be made at once; what a Lab left that was ended meanwhile goes after a day.
        internal static string OwnFolder(string beside)
        {
            Directory.CreateDirectory(beside); foreach (var old in Directory.GetDirectories(beside, "side-by-side*.tmp").Where(d => DateTime.UtcNow - Directory.GetLastWriteTimeUtc(d) > TimeSpan.FromDays(1))) try { Directory.Delete(old, true); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            return Directory.CreateDirectory(Path.Combine(beside, $"side-by-side-{Guid.NewGuid():N}.tmp")).FullName;
        }

        static void Draw(Side a, Side b, IList<string> parts, List<Clip> clips, string dir)
        {
            var sides = new[] { a, b }; var frames = sides.Select(s => clips.Select(c => FramesIn(s.Ms, s.Parts, c)).ToList()).ToArray(); double seconds = clips.Sum(c => c.Seconds);
            // (one scale for both, so that the graphs can be compared; a longer frame goes to the top)
            var all = frames.SelectMany(f => f).SelectMany(f => f).Select(f => f.Ms).OrderBy(m => m).ToArray(); double top = all.Length == 0 ? 50 : Math.Clamp(Math.Ceiling(all[(int)(all.Length * 0.99)] * 1.5 / 10) * 10, 20, 200);
            float Y(double ms) => (float)(GraphH - 2 - Math.Min(1, ms / top) * (GraphH - 6));
            using (var c = Os.Pictures.Chart(W, H - FilmH))
            {
                c.Fill(Ground, 0, 0, W, H - FilmH);
                for (int i = 0; i < 2; i++)
                {
                    int x = i * W / 2; c.Fill(Colours[i], x, 0, W / 2, 4); c.TextPx(sides[i].Name, x + 28, 18, Colours[i], 32, true);
                    c.TextPx(sides[i].Detail, x + W / 2 - 30, 26, Dim, 18, false, true); c.TextPx("fps", x + 32, GraphY + 102, Dim, 22);
                    c.TextPx($"{top:0} ms", x + GraphX - 12, GraphY - 6, Dim, 16, false, true); c.TextPx("0", x + GraphX - 12, GraphY + GraphH - 18, Dim, 16, false, true);
                }
                bool filmed = sides.Any(s => s.Filmed); c.Fill(Grid, W / 2 - 1, 4, 2, GraphY + GraphH + 6);
                c.TextPx("Graph: time per frame, lower is smoother. " + (filmed ? "Filming costs some fps, so these are lower than in a counted test." : "Fps and graph are from a run that was not filmed."), 28, 232, Dim, 18);
                c.TextPx("Made with Leonida Test Lab, leonidatestlab.online", W - 28, 232, Dim, 18, false, true); c.Save(Path.Combine(dir, "base.png"));
            }
            for (int i = 0; i < 2; i++)
            {
                using (var c = Os.Pictures.Chart(Even(GraphW + seconds * PerSecond + 8), GraphH))
                {
                    c.Fill("#1A1623", 0, 0, (float)(GraphW + seconds * PerSecond + 8), GraphH); foreach (var part in new[] { 0.25, 0.5, 0.75 }) c.Fill(Grid, 0, Y(top * part), (float)(GraphW + seconds * PerSecond + 8), 1);
                    double at = 0;
                    for (int k = 0; k < clips.Count; at += clips[k].Seconds, k++)
                    {
                        if (k > 0) c.Fill("#5A5070", (float)(GraphW + at * PerSecond), 0, 2, GraphH);
                        // (a frame is known once it is over: its point stands at its end)
                        var line = frames[i][k].Select(f => new PointF((float)(GraphW + (at + Math.Min(clips[k].Seconds, f.At + f.Ms / 1000)) * PerSecond), Y(f.Ms))).ToArray(); if (line.Length > 1) c.Lines(Colours[i], 2, line);
                    }
                    c.Save(Path.Combine(dir, $"graph{i}.png"));
                }
                int rows = (int)Math.Ceiling(seconds * 2) + 1;
                using (var c = Os.Pictures.Chart(NumW, rows * NumH))
                {
                    c.Fill(Ground, 0, 0, NumW, rows * NumH);
                    for (int r = 0; r < rows; r++)
                    {
                        double at = r / 2.0, start = 0; int k = 0; while (k < clips.Count - 1 && at >= start + clips[k].Seconds) start += clips[k++].Seconds;
                        c.TextPx(FpsAt(frames[i][k], Math.Max(0.25, at - start)) is double fps ? fps.ToString("0", U.Inv) : "", 0, r * NumH - 8, Bright, 92, true);
                    }
                    c.Save(Path.Combine(dir, $"fps{i}.png"));
                }
            }
            using (var c = Os.Pictures.Chart(PartW, clips.Count * PartH))
            {
                for (int k = 0; k < clips.Count; k++) { c.Fill(Ground, 0, k * PartH, PartW, PartH); var name = clips[k].Part < parts.Count ? parts[clips[k].Part] : ""; c.TextPx(name, (PartW - c.TextWidth(name, 24, true)) / 2, k * PartH + 9, Bright, 24, true); }
                c.Save(Path.Combine(dir, "parts.png"));
            }
            using (var c = Os.Pictures.Chart(W, H))
            {
                c.Fill(Ground, 0, 0, W, H); Middle(c, "Fps in the whole test", W / 2, 190, Dim, 30, false); c.Fill(Grid, W / 2 - 1, 290, 2, 480);
                for (int i = 0; i < 2; i++)
                {
                    int x = W / 4 + i * W / 2; Middle(c, sides[i].Name, x, 290, Colours[i], 52, true); Middle(c, sides[i].Detail, x, 366, Dim, 26, false);
                    Middle(c, sides[i].Fps.ToString("0.0", U.Inv), x, 420, Bright, 170, true); Middle(c, "fps", x, 620, Dim, 32, false); Middle(c, $"1% low: {sides[i].Low.ToString("0.0", U.Inv)} fps", x, 700, Bright, 36, false);
                }
                Middle(c, "Leonida Test Lab, leonidatestlab.online", W / 2, 900, Dim, 28, false); c.Save(Path.Combine(dir, "end.png"));
            }
        }
        static int Even(double v) => (int)Math.Ceiling(v / 2) * 2;
        static void Middle(ICanvas c, string s, float x, float y, string colour, float px, bool bold) => c.TextPx(s, x - c.TextWidth(s, px, bold) / 2, y, colour, px, bold);

        // What FFmpeg is told. kbit: how much a second may take; 0: as much as a good picture needs.
        internal static List<string> Words(RunVideo a, RunVideo b, List<Clip> clips, string dir, string by, double kbit, string to)
        {
            string N(double v) => v.ToString("0.######", U.Inv);
            var w = new List<string> { "-hide_banner", "-nostats", "-loglevel", "error", "-y", "-progress", "pipe:1" }; var g = new List<string>(); int n = 0; double seconds = clips.Sum(c => c.Seconds);
            // (START and the parts are the film's own times: seek_timestamp, else FFmpeg counts from its first picture)
            foreach (var film in new[] { a, b })
                foreach (var c in clips) w.AddRange(new[] { "-seek_timestamp", "1", "-ss", N(film.Parts[c.Part].From + c.From), "-t", N(c.Seconds), "-i", film.File });
            for (int i = 0; i < 2; i++)
            {
                var names = "";
                foreach (var c in clips)
                {
                    // (the middle of the picture: 960x810, whatever the film's shape. A counter that a tool wrote into a corner falls away with it)
                    g.Add($"[{n}:v]fps=60:start_time=0,tpad=stop_mode=clone:stop_duration={N(c.Seconds)},trim=end_frame={c.Seconds * 60:0},setpts=N/60/TB,crop='min(iw,ih*{W / 2}/{FilmH})':'min(ih,iw*{FilmH}/{W / 2})',scale={W / 2}:{FilmH}:flags=bicubic:out_color_matrix=bt709:out_range=tv,setsar=1,format=yuv420p[p{n}]");
                    names += $"[p{n++}]";
                }
                g.Add($"{names}concat=n={clips.Count}:v=1:a=0,settb=1/60,setpts=N[s{i}]");   // (concat counts in millionths, which put one side a picture behind the other)
            }
            int Picture(string name, string then, double length) { w.AddRange(new[] { "-i", Path.Combine(dir, name + ".png") }); g.Add($"[{n}:v]scale=out_color_matrix=bt709:out_range=tv,format=yuv420p,loop=loop=-1:size=1,fps=60,settb=1/60,setpts=N,trim=end_frame={length * 60:0}{then}[{name}]"); return n++; }
            Picture("base", "", seconds); Picture("end", ",setsar=1", EndSeconds); double at = 0; var steps = new List<string>(); foreach (var c in clips) { if (at > 0) steps.Add($"gte(t,{N(at - 0.001)})"); at += c.Seconds; }
            Picture("parts", $",crop={PartW}:{PartH}:0:'{PartH}*({(steps.Count == 0 ? "0" : string.Join("+", steps))})'", seconds);
            g.Add("[s0][s1]hstack[films]"); g.Add("[films][base]vstack[v0]"); var last = "v0";
            for (int i = 0; i < 2; i++)
            {
                Picture($"graph{i}", $",crop={GraphW}:{GraphH}:'{PerSecond}*t':0", seconds); Picture($"fps{i}", $",crop={NumW}:{NumH}:0:'{NumH}*floor(t*2+0.001)'", seconds);
                g.Add($"[{last}][graph{i}]overlay={i * W / 2 + GraphX}:{FilmH + GraphY}[g{i}]"); g.Add($"[g{i}][fps{i}]overlay={i * W / 2 + 28}:{FilmH + 66}[v{i + 1}]"); last = $"v{i + 1}";
            }
            g.Add($"[{last}]drawbox=x={W / 2 - 1}:y=0:w=2:h={FilmH}:color=white:t=fill[line]"); g.Add($"[line][parts]overlay={(W - PartW) / 2}:0,setsar=1[test]"); g.Add("[test][end]concat=n=2:v=1:a=0,settb=1/60,setpts=N[out]");
            var rate = kbit > 0 ? $"-b:v {kbit:0}k -maxrate {kbit * 1.5:0}k -bufsize {kbit * 2:0}k" : null;
            var enc = by switch
            {
                "nvidia" => "h264_nvenc -preset p6 -tune hq -rc vbr " + (rate ?? "-cq 21 -b:v 0 -maxrate 50M -bufsize 100M"),
                "amd" => "h264_amf -quality quality " + (rate == null ? "-rc cqp -qp_i 20 -qp_p 22" : "-rc vbr_peak " + rate),
                "intel" => "h264_qsv -preset slow " + (rate ?? "-global_quality 21"),
                _ => "libx264 -preset fast " + (rate ?? "-crf 20 -maxrate 50M -bufsize 100M"),
            };
            w.AddRange(new[] { "-filter_complex", string.Join(";", g), "-map", "[out]", "-an", "-r", "60", "-c:v" }); w.AddRange(enc.Split(' '));
            w.AddRange("-profile:v high -g 120 -color_primaries bt709 -color_trc bt709 -colorspace bt709 -color_range tv -movflags +faststart -f mp4".Split(' ')); w.Add(to); return w;
        }

        static void Run(List<string> words, Action<double> done, CancellationToken stop)
        {
            var start = new ProcessStartInfo(Ffmpeg()) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true }; foreach (var x in words) start.ArgumentList.Add(x);
            using var p = Process.Start(start); p.StandardInput.Close(); var e = p.StandardError.ReadToEndAsync(); using var gone = stop.Register(() => { try { p.Kill(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } });
            while (p.StandardOutput.ReadLine() is string l) if (l.StartsWith("out_time_us=") && U.TryD(l.Substring(12), out var us)) done(us / 1e6);
            p.WaitForExit(); stop.ThrowIfCancellationRequested(); if (p.ExitCode != 0) throw new InvalidDataException("FFmpeg: " + e.Result.Trim());
        }
    }
}
