// The Analysis window's own charts: drawn from the numbers (Analysis.ChartSpec), so they answer the mouse.
// A line chart shows every line's value at the second under the pointer; a bar or a histogram bar shows
// what it stands for. The same charts are saved as pictures (analysis-*.png) for reports and agents.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Ltl
{
    public static class ChartView
    {
        static Brush B(string hex) => Paint.Solid((Color)ColorConverter.ConvertFromString(hex));
        static TextBlock Txt(string s, double size, string hex, bool bold = false) => new TextBlock { Text = s, FontSize = size, Foreground = B(hex), FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal };
        static ToolTip Tip(string text)
        {
            return new ToolTip { Content = new TextBlock { Text = text, FontSize = 13.5, Foreground = B("#EEE8F2"), TextWrapping = TextWrapping.Wrap, MaxWidth = 520, LineHeight = 20 }, Background = B("#2A2238"), BorderBrush = B("#4A3F5C"), BorderThickness = new Thickness(1), Padding = new Thickness(10, 7, 10, 8), HasDropShadow = true };
        }
        static void Quick(DependencyObject o) { ToolTipService.SetInitialShowDelay(o, 0); ToolTipService.SetShowDuration(o, 60000); ToolTipService.SetBetweenShowDelay(o, 0); }
        static string U1(string unit) => string.IsNullOrEmpty(unit) ? "" : " " + unit;

        public static FrameworkElement Make(Analysis.ChartSpec c)
        {
            var root = new StackPanel { Margin = new Thickness(14, 10, 14, 12) };
            root.Children.Add(Txt(c.Title, 18, "#EEE8F2", true));
            if (c.Kind == "line") Line(root, c); else if (c.Kind == "bar") Bars(root, c); else Hist(root, c);
            return new Border { CornerRadius = new CornerRadius(8), Background = B("#120F18"), Margin = new Thickness(0, 2, 0, 8), Child = root };
        }

        static void Line(StackPanel root, Analysis.ChartSpec c)
        {
            var legend = new WrapPanel { Margin = new Thickness(0, 8, 0, 6) }; root.Children.Add(legend);
            var valueOf = new List<TextBlock>(); bool few = c.Series.Count <= 8;
            for (int i = 0; i < c.Series.Count; i++)
            {
                var v = c.Series[i].Item2.Where(x => x != null).Select(x => x.Value).ToArray();
                var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 22, 2) };
                sp.Children.Add(new Border { Width = 20, Height = 9, CornerRadius = new CornerRadius(2), Background = B(Analysis.Palette[i % Analysis.Palette.Length]), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 8, 0) });
                sp.Children.Add(Txt(c.Series[i].Item1, 14, "#D6CEDF"));
                var val = Txt(few && v.Length > 0 ? $"  {Analysis.NumText(v.Average())}{U1(c.Unit)}  ({Analysis.NumText(v.Min())}–{Analysis.NumText(v.Max())})" : "", 14, "#ADA4BC"); sp.Children.Add(val); valueOf.Add(val);
                legend.Children.Add(sp);
            }
            var hint = Txt("Move the mouse over the chart to read a moment.", 12.5, "#877D98"); hint.Margin = new Thickness(0, 0, 0, 4); root.Children.Add(hint);
            var cv = new Canvas { Height = 220, Background = Brushes.Transparent, ClipToBounds = true }; root.Children.Add(cv);
            const double x0 = 78, top = 8, bottomPad = 30; double xmax = Math.Max(1, c.Xs[c.Xs.Length - 1]);
            var cross = new Line { Stroke = B("#EEE8F2"), StrokeThickness = 1, Opacity = 0.55, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
            var dots = c.Series.Select((s, i) => new Ellipse { Width = 9, Height = 9, Fill = B(Analysis.Palette[i % Analysis.Palette.Length]), Stroke = B("#120F18"), StrokeThickness = 1.5, Visibility = Visibility.Collapsed, IsHitTestVisible = false }).ToList();
            var tipText = new TextBlock { FontSize = 13.5, Foreground = B("#EEE8F2"), LineHeight = 20 };
            var tip = new Border { Background = B("#2A2238"), BorderBrush = B("#4A3F5C"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7), Padding = new Thickness(10, 7, 10, 8), Child = tipText, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
            Action draw = () =>
            {
                double W = cv.ActualWidth, H = cv.Height; if (W < 160) return; double w = W - x0 - 14, h = H - top - bottomPad;
                cv.Children.Clear(); int div = Math.Abs(c.YMax - 100) < 0.01 ? 4 : 3;
                for (int k = 0; k <= div; k++)
                {
                    double y = top + h - h * k / div; cv.Children.Add(new Line { X1 = x0, X2 = x0 + w, Y1 = y, Y2 = y, Stroke = B("#2A2433"), StrokeThickness = 1 });
                    var t = Txt(Analysis.NumText(c.YMax * k / div) + U1(c.Unit), 14, "#C4BBD1"); t.Width = x0 - 10; t.TextAlignment = TextAlignment.Right; Canvas.SetLeft(t, 0); Canvas.SetTop(t, y - 10); cv.Children.Add(t);
                }
                int step = xmax > 600 ? 120 : xmax > 240 ? 60 : xmax > 90 ? 30 : xmax > 40 ? 10 : xmax > 12 ? 5 : 2;
                for (int sx = 0; sx <= xmax; sx += step) { var t = Txt(sx + " s", 14, "#C4BBD1"); t.Measure(new Size(200, 40)); Canvas.SetLeft(t, Math.Min(x0 + w * sx / xmax - 10, W - t.DesiredSize.Width - 2)); Canvas.SetTop(t, top + h + 6); cv.Children.Add(t); }
                for (int i = 0; i < c.Series.Count; i++)
                {
                    var ys = c.Series[i].Item2; PointCollection pts = null; var stroke = B(Analysis.Palette[i % Analysis.Palette.Length]);
                    Action flush = () => { if (pts != null && pts.Count > 1) cv.Children.Add(new Polyline { Points = pts, Stroke = stroke, StrokeThickness = c.Series.Count > 8 ? 1.4 : 2, StrokeLineJoin = PenLineJoin.Round, IsHitTestVisible = false }); pts = null; };
                    for (int k = 0; k < ys.Length && k < c.Xs.Length; k++)
                    {
                        if (ys[k] == null) { flush(); continue; }
                        if (pts == null) pts = new PointCollection(); pts.Add(new Point(x0 + w * c.Xs[k] / xmax, top + h - h * Math.Min(ys[k].Value, c.YMax) / c.YMax));
                    }
                    flush();
                }
                cv.Children.Add(cross); foreach (var d in dots) cv.Children.Add(d); cv.Children.Add(tip);
            };
            cv.SizeChanged += (s, e) => draw(); cv.Loaded += (s, e) => draw();
            cv.MouseLeave += (s, e) => { cross.Visibility = tip.Visibility = Visibility.Collapsed; foreach (var d in dots) d.Visibility = Visibility.Collapsed; };
            cv.MouseMove += (s, e) =>
            {
                double W = cv.ActualWidth, H = cv.Height, w = W - x0 - 14, h = H - top - bottomPad; var p = e.GetPosition(cv);
                if (p.X < x0 - 4 || p.X > x0 + w + 4) { cross.Visibility = tip.Visibility = Visibility.Collapsed; foreach (var d in dots) d.Visibility = Visibility.Collapsed; return; }
                double at = (p.X - x0) / w * xmax; int idx = 0; double best = double.MaxValue; for (int k = 0; k < c.Xs.Length; k++) { double dd = Math.Abs(c.Xs[k] - at); if (dd < best) { best = dd; idx = k; } }
                double cx = x0 + w * c.Xs[idx] / xmax; cross.X1 = cross.X2 = cx; cross.Y1 = top; cross.Y2 = top + h; cross.Visibility = Visibility.Visible;
                var lines = new List<string> { $"At {c.Xs[idx]:0.##} s" };
                var shown = c.Series.Select((sr, i) => new { sr.Item1, V = idx < sr.Item2.Length ? sr.Item2[idx] : null, i }).Where(x => x.V != null).OrderByDescending(x => x.V.Value).ToList();
                foreach (var x in shown) lines.Add($"{x.Item1}: {Analysis.NumText(x.V.Value)}{U1(c.Unit)}");
                for (int i = 0; i < dots.Count; i++)
                {
                    var v = idx < c.Series[i].Item2.Length ? c.Series[i].Item2[idx] : null; if (v == null || c.Series.Count > 8) { dots[i].Visibility = Visibility.Collapsed; continue; }
                    Canvas.SetLeft(dots[i], cx - 4.5); Canvas.SetTop(dots[i], top + h - h * Math.Min(v.Value, c.YMax) / c.YMax - 4.5); dots[i].Visibility = Visibility.Visible;
                }
                tipText.Text = string.Join("\n", lines); tip.Visibility = Visibility.Visible; tip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                double tx = cx + 14; if (tx + tip.DesiredSize.Width > W - 4) tx = cx - 14 - tip.DesiredSize.Width; Canvas.SetLeft(tip, Math.Max(2, tx)); Canvas.SetTop(tip, Math.Max(2, Math.Min(p.Y - 20, H - tip.DesiredSize.Height - 2)));
            };
        }

        static void Bars(StackPanel root, Analysis.ChartSpec c)
        {
            if (c.Rows.Count == 0) return;
            double max = c.Rows.Max(r => r.Item2), total = c.Rows.Sum(r => r.Item2); if (!(max > 0)) max = 1; if (!(total > 0)) total = 1;   // (all zero: empty bars, not NaN widths)
            var g = new Grid { Margin = new Thickness(0, 10, 0, 0) }; g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MaxWidth = 430 }); g.ColumnDefinitions.Add(new ColumnDefinition()); root.Children.Add(g);
            for (int i = 0; i < c.Rows.Count; i++)
            {
                g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(28) }); var r = c.Rows[i];
                var hit = new Border { Background = Brushes.Transparent, CornerRadius = new CornerRadius(5) }; Grid.SetRow(hit, i); Grid.SetColumnSpan(hit, 2); g.Children.Add(hit);
                var name = Txt(r.Item1, 14, "#D6CEDF"); name.TextTrimming = TextTrimming.CharacterEllipsis; name.VerticalAlignment = VerticalAlignment.Center; name.Margin = new Thickness(6, 0, 14, 0); name.IsHitTestVisible = false; Grid.SetRow(name, i); g.Children.Add(name);
                var line = new Grid { IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center }; line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.004, r.Item2 / max), GridUnitType.Star) }); line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.0001, 1 - r.Item2 / max), GridUnitType.Star) });
                line.Children.Add(new Border { Height = 13, MinWidth = 3, CornerRadius = new CornerRadius(2), Background = B(Analysis.Palette[i % Analysis.Palette.Length]) });
                var val = Txt(Analysis.NumText(r.Item2) + U1(c.Unit), 15, "#EEE8F2", true); val.Margin = new Thickness(10, 0, 6, 0); Grid.SetColumn(val, 1); line.Children.Add(val);
                Grid.SetRow(line, i); Grid.SetColumn(line, 1); g.Children.Add(line);
                hit.ToolTip = Tip($"{r.Item1}\n{Analysis.NumText(r.Item2)}{U1(c.Unit)} · {100 * r.Item2 / max:0}% of the largest · {100 * r.Item2 / total:0}% of the ones shown"); Quick(hit);
                hit.MouseEnter += (s, e) => ((Border)s).Background = B("#1F1A29"); hit.MouseLeave += (s, e) => ((Border)s).Background = Brushes.Transparent;
            }
            if (c.More > 0) { var t = Txt($"and {c.More} smaller ones, in the table below", 13, "#A39AB3"); t.Margin = new Thickness(6, 6, 0, 0); root.Children.Add(t); }
        }

        static void Hist(StackPanel root, Analysis.ChartSpec c)
        {
            var sorted = c.Ms.OrderBy(v => v).ToArray(); double hi = Math.Min(sorted[sorted.Length - 1], sorted[(int)(sorted.Length * 0.995)] * 1.15), lo = sorted[0]; int bins = 50; var count = new int[bins];
            foreach (var v in c.Ms) count[(int)Math.Min(bins - 1, Math.Max(0, (v - lo) / Math.Max(0.001, hi - lo) * bins))]++;
            int max = Math.Max(1, count.Max()); var cv = new Canvas { Height = 230, Background = Brushes.Transparent, Margin = new Thickness(0, 8, 0, 0) }; root.Children.Add(cv);
            Action draw = () =>
            {
                double W = cv.ActualWidth; if (W < 160) return; cv.Children.Clear(); double x0 = 10, w = W - 20, top = 44, h = 150;
                for (int i = 0; i < bins; i++)
                {
                    double a = lo + (hi - lo) * i / bins, b = lo + (hi - lo) * (i + 1) / bins; double bh = h * count[i] / max;
                    var slot = new Border { Width = w / bins, Height = h, Background = Brushes.Transparent }; Canvas.SetLeft(slot, x0 + w * i / bins); Canvas.SetTop(slot, top);
                    var bar = new Border { Height = Math.Max(count[i] > 0 ? 2 : 0, bh), Margin = new Thickness(1, 0, 1, 0), VerticalAlignment = VerticalAlignment.Bottom, Background = B("#F2709C"), CornerRadius = new CornerRadius(2, 2, 0, 0) }; slot.Child = bar;
                    slot.ToolTip = Tip($"{a:0.0}–{b:0.0} ms  ({(b > 0 ? (1000 / b).ToString("0.0", U.Inv) : "…")}–{(a > 0 ? (1000 / a).ToString("0.0", U.Inv) : "…")} fps)\n{count[i]} frames · {100.0 * count[i] / c.Ms.Length:0.#}% of all" + (i == bins - 1 ? "\n(includes everything slower)" : "")); Quick(slot);
                    slot.MouseEnter += (s, e) => bar.Background = B("#FFB36B"); slot.MouseLeave += (s, e) => bar.Background = B("#F2709C"); cv.Children.Add(slot);
                }
                cv.Children.Add(new Line { X1 = x0, X2 = x0 + w, Y1 = top + h, Y2 = top + h, Stroke = B("#3A3247"), StrokeThickness = 1 });
                int row = 0;
                foreach (var mk in new[] { Tuple.Create(0.5, "Median", "#4FD1C5"), Tuple.Create(0.9, "90%", "#FFB36B"), Tuple.Create(0.99, "99%", "#C6A7FF") })
                {
                    double v = sorted[Math.Min(sorted.Length - 1, (int)(sorted.Length * mk.Item1))]; if (v > hi) continue; double x = x0 + w * (v - lo) / Math.Max(0.001, hi - lo);
                    cv.Children.Add(new Line { X1 = x, X2 = x, Y1 = row * 14, Y2 = top + h, Stroke = B(mk.Item3), StrokeThickness = 2, IsHitTestVisible = false });
                    var t = Txt($"{mk.Item2} {v:0.0} ms", 13, mk.Item3, true); t.IsHitTestVisible = false; Canvas.SetLeft(t, Math.Min(x + 6, W - 120)); Canvas.SetTop(t, row * 14 - 3); cv.Children.Add(t); row++;
                }
                for (int k = 0; k <= 5; k++) { double v = lo + (hi - lo) * k / 5; var t = Txt($"{v:0} ms · {(v > 0 ? (1000 / v).ToString("0", U.Inv) : "…")} fps", 14, "#C4BBD1"); Canvas.SetLeft(t, x0 + w * k / 5 - (k == 5 ? 104 : k == 0 ? 0 : 50)); Canvas.SetTop(t, top + h + 8); cv.Children.Add(t); }
            };
            cv.SizeChanged += (s, e) => draw(); cv.Loaded += (s, e) => draw();
        }
    }
}
