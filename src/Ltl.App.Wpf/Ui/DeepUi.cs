// Benchmark: showing what Deep.cs reads from a run (the test's page, Test conditions, head to head, the charts).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Ltl
{
    public partial class MainUi
    {
        static string F1(double? v, string f = "0.0") => v == null ? "–" : v.Value.ToString(f, U.Inv);
        static string ModeShort(string m) => m == null ? null : m.Replace("Hardware: ", "").Replace("Hardware Composed: ", "Composed ").Replace("Composed: ", "Composed ");

        // one line of facts about a run; amber where it differs from the reference run in a way that makes it less fair
        UIElement DeepFacts(string label, string refLabel)
        {
            var d = DeepView.DeepOf(label); var r = refLabel != null && refLabel != label ? DeepView.DeepOf(refLabel) : null;
            var wrap = new WrapPanel();
            Action<string, string, bool, string> item = (cap, val, warn, tip) =>
            {
                if (val == null) return;
                var s = new StackPanel { Margin = new Thickness(0, 0, 28, 10), ToolTip = tip }; s.Children.Add(Caps(cap));
                var v = Tx((warn ? "⚠ " : "") + val, 13, warn ? WarnC : TxtC); v.TextTrimming = TextTrimming.None; v.Margin = new Thickness(0, 2, 0, 0); s.Children.Add(v); wrap.Children.Add(s);
            };
            if (d == null) { wrap.Children.Add(Tx($"No {SystemWords.Of(label).Timer} record for this run.", 13, Txt3C)); return wrap; }
            item("Display mode", d.PresentMode == null ? null : ModeShort(d.PresentMode) + (d.Sync == "0" ? "" : d.Sync != null ? " · vsync" : ""), r != null && r.PresentMode != null && d.PresentMode != r.PresentMode,
                $"{SystemWords.Of(label).Timer}: {d.PresentMode ?? "?"}, tearing allowed: {d.Tearing ?? "?"}, sync interval: {d.Sync ?? "?"}" + (d.SlowMode ? "\n" + (d.SlowWhy ?? $"Composed flip goes through {SystemWords.Of(label).Its} compositor: slower and with more latency than independent flip (fullscreen or a borderless window on top).") : "") + (r != null ? $"\n#1: {r.PresentMode ?? "?"}" : ""));
            item("Latency", d.LatencyMs != null ? F1(d.LatencyMs, "0") + " ms" : null, r?.LatencyMs != null && d.LatencyMs > r.LatencyMs * 1.2,
                (d.LatencyKind == "present to screen" ? "Present to screen: from the game's present call until the frame was on screen (PresentMon's until-displayed). Input latency is not known on this run." : d.LatencyKind == "PC latency" ? "PC latency: input received until the frame went to the display (PresentMon, with the game's Reflex markers)" : "From any input until it showed on screen (PresentMon)") + (r?.LatencyMs != null ? $"\n#1: {r.LatencyMs:0} ms" : ""));
            item("Smooth", d.SmoothPct != null ? F1(d.SmoothPct, "0") + "%" : null, false, "Frames within ±10% of the median frame time: higher is steadier" + (d.AnimErrMs != null ? $"\nAnimation error (how far motion on screen was off from the game's own timing): {d.AnimErrMs:0.0} ms" : ""));
            if (d.DisplayedFps != null) item("On screen", F1(d.DisplayedFps) + " fps" + (d.Dropped > 0 ? $" · {d.Dropped} not shown" : ""), d.Dropped > d.Spikes.Count + 5, "What reached the display (PresentMon's time between display changes), and frames presented but never shown");
            if (d.GenPct != null) item("Frame gen", $"{d.GenPct:0}% generated · " + (d.RealFps != null ? $"{F1(d.RealFps)} real fps" : $"real fps not known ({d.UnknownTypePct:0}% of frames of unknown type)"), false, "PresentMon's frame types: frames made by frame generation vs drawn by the game. Real fps is what the game itself rendered, given only when every frame shown has a known type");
            item("Throttled", d.ThrottlePct != null ? (d.ThrottlePct < 0.5 ? "never" : F1(d.ThrottlePct, "0") + "% of the time") : null, d.ThrottlePct >= 5 && (r?.ThrottlePct == null || d.ThrottlePct > r.ThrottlePct + 5),
                d.ThrottlePct == null ? null : (d.ThrottleWhy != "" ? "Why: " + d.ThrottleWhy + "\n" : "") + "Seconds where the card slowed itself (power limit, heat, hardware slowdown), from the card's own readings" + (r?.ThrottlePct != null ? $"\n#1: {r.ThrottlePct:0}%" : ""));
            item("Heat", d.TempStart != null ? $"{d.TempStart:0} → {d.TempEnd:0} °C" : null, d.TempEnd - d.TempStart >= 8, "The GPU's temperature at the start and at the end of the timed seconds: a big rise means it had not warmed up, and a hot card clocks lower");
            item("Power", d.PowerW != null ? $"{d.PowerW:0} W{(d.PowerKind is "chip" or "processor" ? $" ({d.PowerKind})" : "")} · {d.FpsPerWatt:0.00} fps/W" : null, false,
                "Median power: " + CardFacts.PowerOf(d.PowerKind) + ". And the frames per second for each watt");
            item("PCIe", d.Pcie, d.PcieLow, d.PcieLow ? $"The link ran below the card's maximum (Gen {d.PcieMax}) while timed: a slot or power-saving problem" : "The card's link while timed");
            item("Driver time", d.DpcPct != null ? F1(d.DpcPct, "0.0") + "%" : null, d.DpcPct >= 2 && (r?.DpcPct == null || d.DpcPct > r.DpcPct * 2), "CPU time in drivers (DPC and interrupts) while timed: high means another device or driver took time from the game");
            item("Streaming", d.DiskMbS != null ? $"disk {F1(d.DiskMbS, "0")} MB/s · copy {F1(d.CopyPct, "0")}%" : null, false, $"The game's disk reads (median, peak {F1(d.DiskPeakMbS, "0")} MB/s) and the card's copy engine while timed: high means assets streamed in during the test");
            item("Warm-up", d.CompileEvents == 0 && !LogTells(label) ? null : d.CompileEvents == 0 ? "no shader work" : d.CompileEvents + " shader lines", d.CompileEvents > 0,
                d.CompileEvents == 0 ? "The game's log shows no shader or pipeline work during the timed seconds" : "Shader or pipeline work while timed: the test was not fully warmed up\n" + string.Join("\n", d.CompileLines));
            var dl = DeepView.DlssOf(label); var dr = refLabel != null && refLabel != label ? DeepView.DlssOf(refLabel) : new Dictionary<string, string>();
            if (dl.Count > 0) item("DLSS files", string.Join(" · ", dl.Select(kv => kv.Key + " " + kv.Value)), dl.Any(kv => dr.TryGetValue(kv.Key, out var o) && o != kv.Value), "The DLSS files in the build's folder (their file versions)" + (dr.Count > 0 ? "\n#1: " + string.Join(", ", dr.Select(kv => kv.Key + " " + kv.Value)) : ""));
            return wrap;
        }

        static string CauseKey(string c) => c.Contains("shader") ? "shader work" : c.StartsWith("disk") ? "disk reads" : c.Contains("page faults") ? "page faults" : c.Contains("shared GPU") ? "memory spill"
            : c.Contains("clock") ? "a GPU clock drop" : c.Contains("throttled") ? "throttling" : c.Contains("driver time") ? "driver time" : c.StartsWith("nothing outside") ? "nothing outside the game" : c;
        // every spike in the run, with what was going on at that moment
        UIElement StutterTable(string label)
        {
            var d = DeepView.DeepOf(label); var sp = new StackPanel();
            if (d == null || d.Spikes.Count == 0) { sp.Children.Add(Tx(d == null ? $"No {SystemWords.Of(label).Timer} record for this run." : "No stutters in the timed seconds.", 13, Txt3C)); return sp; }
            var groups = d.Spikes.SelectMany(s => s.Causes.Count == 0 ? new[] { "no cause in the records" } : s.Causes.Select(CauseKey)).GroupBy(x => x).OrderByDescending(g => g.Count()).Take(3).ToList();
            var sum = Tx($"{d.Spikes.Count} spike{(d.Spikes.Count == 1 ? "" : "s")}" + (groups.Count > 0 ? " · most with " + string.Join(", ", groups.Select(g => g.Key.Trim() + $" ({g.Count()})")) : ""), 13, Txt2C);
            sum.TextWrapping = TextWrapping.Wrap; sum.TextTrimming = TextTrimming.None; sum.Margin = new Thickness(0, 0, 0, 6); sp.Children.Add(sum);
            var see = SeeStutter(label);
            foreach (var s in d.Spikes.OrderByDescending(x => x.Ms).Take(12).OrderBy(x => x.T))
            {
                var g = new Grid { MinHeight = 26 }; g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) }); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) }); g.ColumnDefinitions.Add(new ColumnDefinition());
                g.Children.Add(Tx($"{s.T:0.0} s", 13, Txt3C));
                var m = Tx($"{s.Ms:0} ms", 13, s.Ms > 3 * (d.FrameMs ?? 1) ? WarnC : TxtC, FontWeights.SemiBold); Grid.SetColumn(m, 1); g.Children.Add(m);
                var c = Tx(s.Causes.Count > 0 ? string.Join(" · ", s.Causes) : "no cause in the records", 13, s.Causes.Count > 0 ? Txt2C : Txt3C); c.ToolTip = s.Text; Grid.SetColumn(c, 2); g.Children.Add(c);
                var row = new Border { Child = g, BorderBrush = Brush("#221E2B"), BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 3, 0, 3), Background = Brushes.Transparent }; ToFilm(row, see, s.T, s.Ms); sp.Children.Add(row);
            }
            if (d.Spikes.Count > 12) sp.Children.Add(Tx($"The 12 biggest of {d.Spikes.Count}; hover a dot on the chart for any of them.", 11, Txt3C));
            return sp;
        }

        // how the frame times spread: a histogram with p50 / p90 / p99 / p99.9 marked
        FrameworkElement Distribution(string label, double height = 130)
        {
            var f = Data.FramesOf(label); var cv = new Canvas { Height = height, ClipToBounds = true, Background = Brushes.Transparent };
            if (f == null || f.Ms.Length < 30) return Tx("No frame times for this run.", 13, Txt3C);
            var a = f.Ms.OrderBy(x => x).ToArray(); Func<double, double> P = p => a[(int)Math.Round((a.Length - 1) * p)];
            Action draw = () =>
            {
                cv.Children.Clear(); double w = cv.ActualWidth, h = cv.ActualHeight; if (w < 80) return;
                double lo = Math.Floor(P(0.001)), hi = Math.Ceiling(P(0.999) * 1.1); if (hi <= lo) hi = lo + 1;
                int n = Math.Max(20, Math.Min(80, (int)(w / 7))); var bins = new int[n]; foreach (var v in a) { int k = (int)((v - lo) / (hi - lo) * n); if (k >= 0 && k < n) bins[k]++; }
                double ph = h - 18, bw = w / n, top = bins.Max();
                for (int k = 0; k < n; k++) { if (bins[k] == 0) continue; double bh = Math.Max(1, ph * bins[k] / top); var r = new Rectangle { Width = Math.Max(1, bw - 1), Height = bh, Fill = Brush(AccC), Opacity = 0.75, RadiusX = 1, RadiusY = 1, ToolTip = $"{lo + (hi - lo) * k / n:0.0}–{lo + (hi - lo) * (k + 1) / n:0.0} ms: {bins[k]} frames" }; Canvas.SetLeft(r, k * bw); Canvas.SetTop(r, ph - bh); cv.Children.Add(r); }
                foreach (var p in new[] { Tuple.Create(0.5, "p50"), Tuple.Create(0.9, "p90"), Tuple.Create(0.99, "p99"), Tuple.Create(0.999, "p99.9") })
                {
                    double v = P(p.Item1), x = (v - lo) / (hi - lo) * w; if (x < 0 || x > w) continue;
                    cv.Children.Add(new Line { X1 = x, X2 = x, Y1 = 0, Y2 = ph, Stroke = Brush("#8A8199"), StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 3, 3 } });
                    var lb = Tx($"{p.Item2} {v:0.0}", 11, Txt2C); lb.Measure(new Size(200, 30)); Canvas.SetLeft(lb, Math.Min(w - lb.DesiredSize.Width, x + 3)); Canvas.SetTop(lb, p.Item1 >= 0.99 ? 14 : 0); cv.Children.Add(lb);
                }
                foreach (var tk in NiceTicks(lo, hi, 6)) { double x = (tk - lo) / (hi - lo) * w; if (x < 10 || x > w - 30) continue; var lb = Tx(tk.ToString("0", U.Inv) + " ms", 11, Txt3C); Canvas.SetLeft(lb, x - 8); Canvas.SetTop(lb, ph + 2); cv.Children.Add(lb); }
            };
            cv.SizeChanged += (s, e) => draw(); cv.Loaded += (s, e) => draw();
            return new Border { Background = Brush("#141119"), CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 8, 8, 4), Child = cv };
        }

        // the GPU's clock and use, second by second, under the frame-time chart (the same time axis)
        FrameworkElement ClockStrip(string label)
        {
            var d = DeepView.DeepOf(label); var clk = d?.ClockSec.Where(c => c != null).Select(c => c.Value).ToList(); if (d == null || clk.Count < 3) return null;
            var cv = new Canvas { Height = 34, ClipToBounds = true, Background = Brushes.Transparent, ToolTip = $"GPU clock (line) and use (bars) each second, from the card's own readings. Median {U.Median(clk):0} MHz" };
            Action draw = () =>
            {
                cv.Children.Clear(); double w = cv.ActualWidth, h = cv.ActualHeight; if (w < 80) return;
                double x0 = 30, pw = w - x0 - 4, secs = Math.Max(d.Secs, d.ClockSec.Length); double cMax = clk.Max(), cMin = Math.Min(clk.Min(), cMax * 0.7);
                for (int i = 0; i < d.UseSec.Length; i++) { if (d.UseSec[i] == null) continue; double bh = (h - 4) * d.UseSec[i].Value / 100; var r = new Rectangle { Width = Math.Max(1, pw / secs - 1), Height = bh, Fill = Brush(ColB), Opacity = 0.10 }; Canvas.SetLeft(r, x0 + pw * i / secs); Canvas.SetTop(r, h - bh); cv.Children.Add(r); }
                var pts = new PointCollection(d.ClockSec.Select((c, i) => new { c, i }).Where(p => p.c != null).Select(p => new Point(x0 + pw * (p.i + 0.5) / secs, 2 + (h - 6) * (1 - (p.c.Value - cMin) / Math.Max(1, cMax - cMin)))));
                cv.Children.Add(new Polyline { Points = pts, Stroke = Brush(ColB), StrokeThickness = 1.2, Opacity = 0.9 });
                var lb = Tx("GPU", 11, Txt3C); Canvas.SetLeft(lb, 0); Canvas.SetTop(lb, h / 2 - 8); cv.Children.Add(lb);
            };
            cv.SizeChanged += (s, e) => draw(); cv.Loaded += (s, e) => draw();
            return new Border { Padding = new Thickness(8, 4, 8, 0), Child = cv };
        }

        // "how many runs to tell them apart": from each side's run-to-run spread
        static string RunsNeeded(double gapPct, double spreadA, double spreadB, int nA, int nB, out int more)
        {
            more = 0; double sd = Math.Sqrt((spreadA * spreadA + spreadB * spreadB) / 2); if (sd <= 0 || gapPct <= 0) return null;
            // two-sided, ~95%: n per side so that 2 × sd × sqrt(2/n) < gap
            double all = Math.Ceiling(8 * sd * sd / (gapPct * gapPct)); if (all > 30) return $"too close to tell apart: it would take about {(all > 1000 ? "a thousand or more" : U.F(all, "0"))} runs of each"; int need = (int)all; need = Math.Max(Math.Max(RunQuality.Enough, Math.Min(nA, nB) + 1), need);   // (asked only while the verdict is not clear: never fewer than it takes, nor what there is already)
            more = Math.Max(0, need - Math.Min(nA, nB));
            return $"run {more} more of each to tell them apart";
        }
    }
}
