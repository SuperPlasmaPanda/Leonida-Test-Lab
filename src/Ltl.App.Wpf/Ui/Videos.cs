// The videos of runs (RunVideo): the player's window, for one or for two with a line to drag between them, and a build's newest video in place of its
// picture. Everything here is out of sight while no run has a video. No video is read while a test runs: that would cost the test fps.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Path = System.IO.Path;

namespace Ltl
{
    public partial class MainUi
    {
        // ---------------- which run has one ----------------
        Dictionary<string, RunVideo> videos = new Dictionary<string, RunVideo>(); Dictionary<string, BitmapSource> stills = new Dictionary<string, BitmapSource>(); DateTime videosAt;
        const int StillWidth = 720; static string NoVideoNow => Runner.Current != null ? "A test is running. Videos wait until it is done, so they don't cost it fps." : Runner.PlayPid != 0 ? "A build is being played. Videos wait until it is closed, so they don't cost it fps." : null;
        // Looked for every 20 s, in the background: a video comes a while after its run, and old ones are deleted.
        void LookForVideos()
        {
            if (!Os.Videos.Here || NoVideoNow != null || (DateTime.Now - videosAt).TotalSeconds < 20) return; videosAt = DateTime.Now; var had = stills;
            Reads.Ask("the videos", () => { var all = RunVideo.All(); return (All: all, Stills: Stills(all.Values, had)); }, now =>
            {
                string Said(Dictionary<string, RunVideo> v, Dictionary<string, BitmapSource> s) => string.Join("|", v.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Key + x.Value.File + x.Value.When.Ticks + s.ContainsKey(x.Value.File)));
                bool same = Said(videos, stills) == Said(now.All, now.Stills); videos = now.All; stills = now.Stills; if (!same) VideosChanged();
            });
        }
        void VideosChanged() { cardsSig = benchSig = null; ShowBest(); }
        // The first picture of each video's test, kept as a file: a build's picture shows without reading the video again.
        static Dictionary<string, BitmapSource> Stills(IEnumerable<RunVideo> all, Dictionary<string, BitmapSource> had)
        {
            var now = new Dictionary<string, BitmapSource>(); var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var v in all.GroupBy(x => x.File).Select(g => g.First()))
            {
                var kept = Path.Combine(CardPicDir, "video-" + Regex.Replace(Path.GetFileNameWithoutExtension(v.File), @"[^\w.\-]", "_") + "-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(v.File.ToLowerInvariant())))[..8] + ".png"); files.Add(kept);
                try
                {
                    bool fresh = File.Exists(kept) && File.GetLastWriteTimeUtc(kept) >= v.When; if (fresh && had.TryGetValue(v.File, out var have)) { now[v.File] = have; continue; }
                    if (!fresh)
                    {
                        if (NoVideoNow != null) continue; Directory.CreateDirectory(CardPicDir); using var video = Os.Videos.Open(v.File, StillWidth); video.Seek(v.Parts[0].From); IVideoPicture pic = null;
                        while (video.Next() is { } next) { if (pic != null && next.At > v.Parts[0].From) { next.Dispose(); break; } pic?.Dispose(); pic = next; }
                        if (pic == null) continue; var px = new int[video.Width * video.Height]; using (pic) pic.CopyTo(px); Paint.SavePng(Paint.Of(px, video.Width), kept);
                    }
                    now[v.File] = Paint.Picture(kept);
                }
                catch (Exception e) { Diagnostics.Skipped(e); }   // (a kind of video Windows can't show: the build keeps its picture, and the player says why)
            }
            if (Directory.Exists(CardPicDir)) foreach (var old in Directory.GetFiles(CardPicDir, "video-*.png").Where(f => !files.Contains(f))) try { File.Delete(old); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            return now;
        }
        RunVideo VideoOf(string label) => videos.TryGetValue(Path.Combine(Lab.Export, Report.BuildName(label), Report.RunName(label)), out var v) ? v : null;
        // A build's videos, the newest first; those of a setup before the others.
        IEnumerable<RunVideo> VideosOf(string build, BoardRow first = null)
        {
            if (videos.Count == 0 || build == null) return new RunVideo[0]; var own = first == null ? new HashSet<string>() : Timed(first).Select(VideoOf).Where(v => v != null).Select(v => v.File).ToHashSet();
            var k = FindBuild(build); return videos.Values.Where(v => v.Build == build || own.Contains(v.File) || v.Build != null && k?.Is(v.Build) == true).GroupBy(v => v.File).Select(g => g.First()).OrderByDescending(v => own.Contains(v.File)).ThenByDescending(v => v.When);
        }
        RunVideo NewestVideo(string build) => VideosOf(build).FirstOrDefault();
        ImageSource StillOf(RunVideo v) => v != null && stills.TryGetValue(v.File, out var s) ? s : null;
        (RunVideo A, RunVideo B)? VideoPair() => cmp[0] == null || cmp[1] == null ? null : RunVideo.Pair(VideosOf(cmp[0].Build, cmp[0]), VideosOf(cmp[1].Build, cmp[1]));
        static string VideoName(RunVideo v) => string.Join(" ", U.Pretty(v.Build ?? "")).Trim();
        static string TestShown(string test) { var t = test.EndsWith("-locked") ? test.Substring(0, test.Length - 7) : test; return LockedTest.IsBenchmark(t) ? "Benchmark" : t == LockedTest.Flight ? "Camera flight" : RouteBench.Shown(t); }

        // ---------------- in place of a build's picture ----------------
        VideoPlayer cardVideo; string cardVideoOf; Paint.Live cardLive;
        // The button on a build's picture: plays its newest video there, pauses it, goes on.
        void PlayOnCard(string build)
        {
            if (cardVideo != null && cardVideoOf == build) { if (NoVideoNow is string busy && !cardVideo.Playing) Toast("Not now", busy, WarnC, null); else cardVideo.Play(!cardVideo.Playing); VideosChanged(); return; }
            StopCardVideo(); var v = NewestVideo(build); if (v == null) return; if (NoVideoNow is string why) { Toast("Not now", why, WarnC, null); return; }
            VideoPlayer mine = null; cardVideoOf = build; bool was = true;
            void OnWindow(Action a) { if (!win.Dispatcher.HasShutdownStarted) win.Dispatcher.BeginInvoke(new Action(() => { if (ReferenceEquals(mine, cardVideo)) a(); }), DispatcherPriority.Render); }
            cardVideo = mine = new VideoPlayer(new[] { v }, r => Os.Videos.Open(r.File, StillWidth), () => OnWindow(() =>
            {
                bool first = cardLive == null; mine.Look(0, (px, w, h) => { cardLive ??= new Paint.Live(w, h); cardLive.Put(px, 0, w); }); mine.Taken();
                if (!mine.Playing && mine.At >= mine.Length - 0.05) { StopCardVideo(); VideosChanged(); } else if (first || was != mine.Playing) { was = mine.Playing; VideosChanged(); }
            }), e => OnWindow(() => { StopCardVideo(); VideosChanged(); VideoFailed(v, e); }), () => NoVideoNow != null);
            mine.Play(true);
        }
        // The big picture of the picked build has the same two buttons.
        void ShowHeroVideo()
        {
            var box = (StackPanel)win.FindName("PlayVideoBox"); bool on = OnCard(playPick); var said = playPick + "|" + (NewestVideo(playPick) != null) + on + (on && cardVideo.Playing); ((UIElement)win.FindName("PlayScrim")).Opacity = on ? 0.45 : 1;
            if (Equals(box.Tag, said)) return; box.Tag = said; box.Children.Clear(); if (NewestVideo(playPick) == null) return; var build = playPick;
            box.Children.Add(Flat(on ? cardVideo.Playing ? "Pause" : "Go on" : "Video", on && cardVideo.Playing ? "\uE769" : "\uE768", () => PlayOnCard(build), on ? null : "Watch this build's newest benchmark video"));
            box.Children.Add(Flat("", "\uE740", () => EnlargeVideo(build), "Open it large: slow motion, one picture at a time, zoom"));
        }
        void StopCardVideo() { cardVideo?.Dispose(); cardVideo = null; cardVideoOf = null; cardLive = null; }
        bool OnCard(string build) => cardLive != null && cardVideoOf == build;
        ImageSource VideoPic(string build) => OnCard(build) ? cardLive.Source : StillOf(NewestVideo(build));
        string CardVideoSig(string build) => NewestVideo(build) is RunVideo v ? v.File + v.When.Ticks + (OnCard(build) ? cardVideo.Playing ? "plays" : "paused" : "") : "";
        void EnlargeVideo(string build) { double at = OnCard(build) ? cardVideo.At : 0; StopCardVideo(); VideosChanged(); if (NewestVideo(build) is RunVideo v) ShowVideo(v, null, at); }
        void VideoFailed(RunVideo v, Exception e) { Diagnostics.Log("a video", e, v.File); if (Box((e as NotSupportedException)?.Message ?? "The video could not be read: " + e.Message, "Video", "Open in my video player", no: "Close")) U.Open(v.File); }

        // The round mark on a picture that opens a video.
        static Border VideoMark(double size) => new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Background = Brush("#C0120F18"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false,
            Child = new TextBlock { Text = "\uE768", FontFamily = LabFont.Icons, FontSize = size * 0.45, Foreground = Brush(AccC), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(size * 0.06, 0, 0, 0) } };

        // ---------------- the player's window ----------------
        Window videoWin;
        // check: a self-check that gets the window (shown out of sight) and its parts in place of a person.
        internal sealed class VideoView { public Window W; public Grid Host; public VideoPlayer Player; public SplitView Split; public Func<string> Said; public Action<Key> Press; }
        void ShowVideo(RunVideo a, RunVideo b = null, double at = 0, Action<VideoView> check = null, Func<RunVideo, IVideo> open = null, bool play = false, string note = null)
        {
            if (check == null && NoVideoNow is string busy) { Msg(busy, "Video"); return; }
            StopCardVideo(); if (check == null) videoWin?.Close(); var runs = b == null ? new[] { a } : new[] { a, b };
            var w = Framed(b == null ? VideoName(a) + ", " + TestShown(a.Test) : $"{VideoName(a)}  against  {VideoName(b)}, {TestShown(a.Test)}", 1320, 880, "<DockPanel><Border x:Name=\"Foot\" DockPanel.Dock=\"Bottom\" Background=\"#17131F\" BorderBrush=\"#2A2433\" BorderThickness=\"0,1,0,0\" Padding=\"18,12\"/><Grid x:Name=\"Host\" Background=\"#120F18\"/></DockPanel>");
            if (check == null) videoWin = w; var host = (Grid)w.FindName("Host"); var split = new SplitView(host, b != null); var live = new Paint.Live[2]; bool closed = false; Exception wrong = null;
            Border tag(string t, string col, HorizontalAlignment al) => new Border { Background = Brush(col), CornerRadius = new CornerRadius(13), Padding = new Thickness(10, 4, 12, 4), Margin = new Thickness(12), HorizontalAlignment = al, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false, Child = new TextBlock { Text = t, Foreground = Brush("#120F18"), FontWeight = FontWeights.Bold, FontSize = 12 } };
            if (b != null) { host.Children.Add(tag("A  " + VideoName(a), ColA, HorizontalAlignment.Left)); host.Children.Add(tag("B  " + VideoName(b), ColB, HorizontalAlignment.Right)); }
            var says = Tx("Opening the video\u2026", 14, Txt2C); says.HorizontalAlignment = HorizontalAlignment.Center; says.TextWrapping = TextWrapping.Wrap; says.MaxWidth = 560; host.Children.Add(says);

            // under the picture: back, play, on; the moment; the speed
            VideoPlayer player = null; Moments graph = null; Button go = null; TextBlock time = null; Grid track = null; Border done = null, dot = null; var foot = new StackPanel(); ((Border)w.FindName("Foot")).Child = foot; var bar = new DockPanel(); foot.Children.Add(bar);
            Button Key1(string icon, string tip, Action act) { var x = Flat("", icon, act, tip); x.Focusable = false; x.Width = 36; x.Padding = new Thickness(0); AutomationProperties.SetName(x, tip); DockPanel.SetDock(x, Dock.Left); bar.Children.Add(x); return x; }
            void Toggle() { if (!player.Playing && NoVideoNow is string no) { Say(no); return; } player.Play(!player.Playing); Now(); }
            Key1("\uE76B", "One picture back (left arrow)", () => player.Step(-1)); go = Key1("\uE768", "Play or pause (space)", Toggle); Key1("\uE76C", "One picture on (right arrow)", () => player.Step(1));
            var speeds = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 0, 0, 0) }; DockPanel.SetDock(speeds, Dock.Right); bar.Children.Add(speeds); double speed = 1;
            void Speeds() { speeds.Children.Clear(); foreach (var s in new[] { 0.1, 0.25, 0.5, 1 }) { var x = Flat(s.ToString(U.Inv) + "\u00D7", null, () => { speed = s; player.Speed(s); Speeds(); }, s == 1 ? "As fast as it was" : "Slow motion", s == speed); x.Focusable = false; speeds.Children.Add(x); } }
            time = Num("", 13, Txt2C); time.Width = 96; DockPanel.SetDock(time, Dock.Right); bar.Children.Add(time);
            track = new Grid { Height = 30, Background = Brushes.Transparent, Cursor = Cursors.Hand, Margin = new Thickness(8, 0, 4, 0) }; AutomationProperties.SetName(track, "The moment shown"); Border Bar(string col) => new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = Brush(col), VerticalAlignment = VerticalAlignment.Center };
            done = Bar(AccC); done.HorizontalAlignment = HorizontalAlignment.Left; dot = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(7), Background = Brush(AccC), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center }; foreach (var x in new[] { Bar("#3A3346"), done, dot }) track.Children.Add(x); bar.Children.Add(track);
            var help = Tx((b == null ? "" : "Drag the line: compare. ") + "Wheel: zoom. Drag the picture: move. Double click: fit. Arrow keys: one picture back or on. Space: play or pause.", 12, Txt3C); help.Margin = new Thickness(0, 8, 0, 0); foot.Children.Add(help); if (note != null) { var n = Tx(note, 13, WarnC); n.TextWrapping = TextWrapping.Wrap; n.Margin = new Thickness(0, 0, 0, 10); foot.Children.Insert(0, n); }
            // (zoomed in, a part of the picture is out of sight: said, with the way back)
            var whole = Flat("Show all of it", "\uE73F", split.Fit, "The picture is zoomed in. Show all of it (double click)"); whole.Focusable = false; whole.HorizontalAlignment = HorizontalAlignment.Center; whole.VerticalAlignment = VerticalAlignment.Bottom; whole.Margin = new Thickness(12); whole.Visibility = Visibility.Collapsed; host.Children.Add(whole);
            void Say(string t) { says.Text = t; says.Visibility = t == "" ? Visibility.Collapsed : Visibility.Visible; }
            static string Clock(double s) => $"{(int)s / 60}:{s % 60:00.0}";
            void Now()
            {
                double share = player.Length <= 0 ? 0 : player.At / player.Length, room = Math.Max(0, track.ActualWidth - 14); done.Width = share * room + 7; dot.Margin = new Thickness(share * room, 0, 0, 0);
                graph?.Now(); time.Text = Clock(player.At) + " / " + Clock(player.Length); ((TextBlock)((StackPanel)go.Content).Children[0]).Text = player.Playing ? "\uE769" : "\uE768";
            }
            // (of each video only the side of the line that is seen is put in: as much work as for one)
            void Draw()
            {
                if (closed) return;
                for (int i = 0; i < runs.Length; i++) { int n = i; player.Look(n, (px, pw, ph) =>
                {
                    var img = n == 0 ? split.A : split.B; if (live[n] == null) { live[n] = new Paint.Live(pw, ph); img.Source = live[n].Source; split.Shape(n, pw / (double)ph); }
                    int cut = (int)(split.Cut(n) * pw); live[n].Put(px, n == 0 ? 0 : Math.Max(0, cut - 2), n == 0 ? Math.Min(pw, cut + 2) : pw, img);
                }); }
            }
            void OnWindow(Action act) { if (!win.Dispatcher.HasShutdownStarted) win.Dispatcher.BeginInvoke(act, DispatcherPriority.Render); }
            player = new VideoPlayer(runs, open ?? (r => Os.Videos.Open(r.File)), () => OnWindow(() => { if (closed) return; Draw(); Say(player.Playing || NoVideoNow == null ? "" : NoVideoNow); Now(); player.Taken(); }), e => OnWindow(() => { if (closed) return; wrong = e; Say((e as NotSupportedException)?.Message ?? "The video could not be read: " + e.Message); if (check == null) { w.Close(); VideoFailed(e.Data["side"] is 1 && b != null ? b : a, e); } }), () => NoVideoNow != null && check == null);
            // (the films' own frame times are read in the background: the film doesn't wait for them)
            Reads.Ask("the frame times of a film", () => runs.Select(r => r.Label == null ? null : Data.FramesOf(r.Label)).ToArray(), frames =>
            {
                if (closed) return; graph = Moments.Of(runs, frames, player); if (graph == null) return;
                graph.View.Margin = new Thickness(0, 0, 0, 10); foot.Children.Insert(foot.Children.IndexOf(bar), graph.View); graph.Pressed = (to, on) => { player.Seek(to); if (on && NoVideoNow == null) player.Play(true); };
            });
            Speeds(); Now(); split.Changed = () => { whole.Visibility = split.Zoomed > 1 ? Visibility.Visible : Visibility.Collapsed; if (live[0] != null && b != null) Draw(); }; track.SizeChanged += (s, e) => Now();
            void To(MouseEventArgs e) => player.Seek((e.GetPosition(track).X - 7) / Math.Max(1, track.ActualWidth - 14) * player.Length);
            track.MouseLeftButtonDown += (s, e) => { track.CaptureMouse(); To(e); e.Handled = true; }; track.MouseMove += (s, e) => { if (track.IsMouseCaptured) To(e); }; track.MouseLeftButtonUp += (s, e) => track.ReleaseMouseCapture();
            bool Press(Key k) { if (k == Key.Space) Toggle(); else if (k == Key.Left) player.Step(-1); else if (k == Key.Right) player.Step(1); else return false; return true; }
            w.PreviewKeyDown += (s, e) => { if (Press(e.Key)) e.Handled = true; };
            sliderAt = split.Divide; w.Closed += (s, e) => { closed = true; player.Dispose(); sliderAt = null; if (check == null) videoWin = null; }; if (at > 0) player.Seek(at); if (play) player.Play(true);
            if (check == null) { w.Show(); return; }
            w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = -4000; w.Top = -4000; w.ShowActivated = false; w.Show(); w.UpdateLayout();
            try { check(new VideoView { W = w, Host = host, Player = player, Split = split, Said = () => wrong != null ? wrong.ToString() : says.Visibility == Visibility.Visible ? says.Text : "", Press = k => Press(k) }); } finally { w.Close(); }
        }
        void ShowVideoPair() { if (VideoPair() is { } p) ShowVideo(p.A, p.B); else Msg("There are no two videos of the same test for these builds.", "Videos"); }
    }
}
