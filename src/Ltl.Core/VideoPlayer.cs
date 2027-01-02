// Plays the video of a run, or the videos of two runs in step. It has one clock: the seconds of the test itself. Each video is asked for the picture
// it shows at that second, so two stay together whatever their files look like (where the test starts in them, how often a picture came), also when
// paused, slowed down or moved by one picture. When the PC can't keep up, both leave out the same moments.
// All of it happens on a thread of its own. The window is told when there are new pictures (shown) and takes them with Look.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Ltl
{
    public sealed class VideoPlayer : IDisposable
    {
        const double Same = 0.0005;   // (times in a video are rounded: two this close are one)

        // One video, and the picture of it that is shown.
        sealed class Side
        {
            public RunVideo Run; public IVideo Video; public int[] Pixels; IVideoPicture now, next;
            public double NowAt => now?.At ?? 0; public double? NextAt => next?.At;
            // The picture shown at this second of the video. True: it is another one than before.
            public bool Show(double at)
            {
                var was = now;
                // (back, or far ahead: from the nearest picture that is whole by itself)
                if (now == null || at < now.At - Same || next != null && at > next.At + 1.5) { Forget(); Video.Seek(at); was = null; now = Video.Next(); next = now == null ? null : Video.Next(); }
                while (next != null && next.At <= at + Same) { now.Dispose(); now = next; next = Video.Next(); }
                return now != null && !ReferenceEquals(now, was);
            }
            public void Copy() => now.CopyTo(Pixels);
            void Forget() { now?.Dispose(); next?.Dispose(); now = next = null; }
            public void Close() { Forget(); Video?.Dispose(); }
        }

        readonly Side[] sides; readonly List<(double At, double Long)> parts = new List<(double At, double Long)>();   // (each part of the test: where it begins on the clock, how long it is in every video)
        readonly Func<RunVideo, IVideo> open; readonly Action shown; readonly Action<Exception> failed; readonly Func<bool> hold;
        readonly object gate = new object(), pixels = new object();
        bool playing, closing, taken; double speed = 1; double? seek; int step, orders;

        // The length of the test in the videos, and the moment shown: seconds.
        public double Length { get; } public double At { get; private set; }
        public List<double> Parts => parts.Select(p => p.Long).ToList();   // (how long each part of the test is on the clock)
        public bool Playing { get { lock (gate) return playing; } }

        // shown, failed: called on the player's thread. After each shown it waits for Taken. hold: true while no video may be read (a test is running): it pauses.
        public VideoPlayer(IEnumerable<RunVideo> runs, Func<RunVideo, IVideo> open, Action shown, Action<Exception> failed, Func<bool> hold)
        {
            sides = runs.Select(r => new Side { Run = r }).ToArray(); this.open = open; this.shown = shown; this.failed = failed; this.hold = hold;
            for (int p = 0; p < sides.Min(s => s.Run.Parts.Count); p++) { double l = sides.Min(s => s.Run.Parts[p].To - s.Run.Parts[p].From); parts.Add((Length, l)); Length += l; }
            new Thread(Work) { IsBackground = true, Name = "video" }.Start();
        }

        public void Play(bool on) => Order(() => { playing = on; if (on && At >= Length - 0.05) seek = 0; });
        public void Speed(double times) => Order(() => speed = times);
        public void Seek(double at) => Order(() => { seek = Math.Max(0, Math.Min(Length - 0.001, at)); step = 0; });
        // One picture on or back (of two videos: to the next moment at which either has a new one). It pauses.
        public void Step(int by) => Order(() => { playing = false; step += by; });
        public void Taken() { lock (gate) { taken = true; Monitor.PulseAll(gate); } }
        public void Dispose() => Order(() => closing = true);
        void Order(Action a) { lock (gate) { a(); orders++; Monitor.PulseAll(gate); } }

        // The picture of the first (0) or second (1) video: its pixels, width and height, which stay as they are during the call.
        public void Look(int side, Action<int[], int, int> take) { lock (pixels) if (sides[side].Pixels != null) take(sides[side].Pixels, sides[side].Video.Width, sides[side].Video.Height); }

        int PartAt(double at) => Math.Max(0, parts.FindLastIndex(p => p.At <= at + 1e-9));
        double InVideo(Side s, double at) { int p = PartAt(at); return s.Run.Parts[p].From + at - parts[p].At; }
        // A moment of a video on the clock, for the part of the test shown now.
        double OnClock(Side s, double second, int part) => parts[part].At + second - s.Run.Parts[part].From;

        void Show(double at, bool always)
        {
            var other = new bool[sides.Length]; Each(i => other[i] = sides[i].Show(InVideo(sides[i], at))); At = at;
            if (other.Any(o => o)) lock (pixels) Each(i => { if (other[i]) sides[i].Copy(); }); else if (!always) return;
            lock (gate) taken = false; shown(); lock (gate) while (!taken && !closing) Monitor.Wait(gate);
        }
        // (one that goes wrong says itself what is wrong, and which side it was)
        void Each(Action<int> a)
        {
            if (sides.Length == 1) { a(0); return; }
            try { Parallel.For(0, sides.Length, i => { try { a(i); } catch (Exception e) { e.Data["side"] = i; throw; } }); }
            catch (AggregateException e) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerExceptions[0]).Throw(); }
        }

        // The next moment with a new picture; null: none is left in this part of the test, and there is no other.
        double? After(double at)
        {
            int part = PartAt(at); double end = parts[part].At + parts[part].Long; double? first = null;
            foreach (var s in sides) if (s.NextAt is double n && OnClock(s, n, part) is var t && t < end - Same && (first == null || t < first)) first = t;
            return first ?? (part + 1 < parts.Count ? parts[part + 1].At : null);
        }
        // When the picture shown came.
        double Came(double at) { int part = PartAt(at); return Math.Max(parts[part].At, sides.Max(s => OnClock(s, s.NowAt, part))); }

        void Work()
        {
            bool smooth = false;
            try
            {
                Each(i => { var s = sides[i]; s.Video = open(s.Run); s.Pixels = new int[s.Video.Width * s.Video.Height]; });
                Show(0, true); if (sides.Any(s => s.NextAt == null && s.NowAt < s.Run.Parts[0].From - Same)) throw new NotSupportedException("This video has nothing of the test in it: it ends before the test begins.");
                var clock = Stopwatch.StartNew(); double from = 0; int seen = -1;
                while (true)
                {
                    double? go; int by; bool on; double times;
                    lock (gate)
                    {
                        while (!closing && !playing && seek == null && step == 0) { if (smooth) Os.Videos.Smooth(smooth = false); Monitor.Wait(gate); }
                        if (closing) return;
                        if (hold()) { playing = on = false; go = null; by = 0; } else { go = seek; by = step; on = playing; }
                        seek = null; step = 0; times = speed; if (seen != orders) { seen = orders; from = go ?? At; clock.Restart(); }
                    }
                    if (go != null) { Show(go.Value, true); clock.Restart(); }
                    else if (by != 0)
                    {
                        for (; by > 0; by--) if (After(At) is double n) Show(n, true);
                        for (; by < 0; by++) if (Came(At) is var c && c > Same) { Show(c - 2 * Same, false); At = Came(At); }
                        shown();
                    }
                    else if (!on) Show(At, true);
                    else
                    {
                        if (!smooth) Os.Videos.Smooth(smooth = true);
                        double at = from + clock.Elapsed.TotalSeconds * times, next = After(At) ?? Length;
                        if (at < next) { lock (gate) if (seen == orders) Monitor.Wait(gate, Math.Max(1, (int)Math.Min(100, (next - at) / times * 1000))); continue; }
                        if (at >= Length) { lock (gate) if (seen == orders) playing = false; at = Length - 0.001; Show(at, true); continue; }
                        Show(at, false);
                    }
                }
            }
            catch (Exception e) { if (!closing) failed(e); }
            finally
            {
                if (smooth) Os.Videos.Smooth(false);
                lock (pixels) foreach (var s in sides) { try { s.Close(); } catch (Exception e) { Diagnostics.Skipped(e); } s.Pixels = null; }
            }
        }
    }
}
