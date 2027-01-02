// Compare pictures: A and B's pictures of each part of the benchmark (PartPictures; older runs: of the deck) on top of each other, with a
// divider to drag: left of it is A, right of it is B. Both are zoomed and moved together. Or B with everything grey that is the same in A.
// Ui/PictureQuality.cs shows the picture test's runs in the same window.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Ltl
{
    public partial class MainUi
    {
        // A run's picture, in a window of the Test Lab's own (Esc or a click on it closes it).
        void ShowPicture(string path, string title)
        {
            BitmapSource src;
            try
            {
                src = GameCrop.Pic(path, 0);   // the game alone: no title bar or black bars
            }
            catch (Exception e) { Box("The picture could not be opened:\n" + e.Message, "Picture"); return; }
            var wa = SystemParameters.WorkArea; double ar = src.PixelWidth / (double)src.PixelHeight;
            double w = Math.Min(Math.Min(1600, src.PixelWidth), wa.Width - 80), h = Math.Min(w / ar, wa.Height - 130); w = h * ar;
            var xaml = Res("Dialog.xaml").Replace("{TITLE}", System.Security.SecurityElement.Escape(title)).Replace("Width=\"640\"", $"Width=\"{(int)w + 42}\"")
                .Replace("{BODY}", $"<Grid x:Name=\"Host\" Width=\"{(int)w}\" Height=\"{(int)h}\" ClipToBounds=\"True\" Background=\"#120F18\" Cursor=\"Hand\"><Image x:Name=\"Pic\" Stretch=\"Uniform\"/></Grid><TextBlock Text=\"Wheel: zoom in and out. Drag: move. Double click: fit.\" Foreground=\"#A39AB3\" Margin=\"0,10,0,0\"/>");
            var d = (Window)XamlReader.Parse(xaml); d.Owner = win; try { d.Icon = win.Icon; } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            ((Button)d.FindName("DlgClose")).Click += (s, e) => d.Close();
            var host = (Grid)d.FindName("Host"); var img = (Image)d.FindName("Pic"); img.Source = src;
            // Zoom around the pointer (wheel), move (drag), fit again (double click).
            double zoom = 1, ox = 0, oy = 0; Point? from = null; double fx = 0, fy = 0;
            Action apply = () =>
            {
                zoom = Math.Max(1, Math.Min(12, zoom)); ox = Math.Min(0, Math.Max(w - w * zoom, ox)); oy = Math.Min(0, Math.Max(h - h * zoom, oy));
                img.RenderTransform = Paint.Zoomed(zoom, ox, oy);
            };
            host.MouseWheel += (s, e) =>
            {
                var p0 = e.GetPosition(host); double z = e.Delta > 0 ? 1.25 : 0.8, nz = Math.Max(1, Math.Min(12, zoom * z));
                ox = p0.X - (p0.X - ox) * nz / zoom; oy = p0.Y - (p0.Y - oy) * nz / zoom; zoom = nz; apply(); e.Handled = true;
            };
            host.MouseLeftButtonDown += (s, e) => { if (e.ClickCount >= 2) { zoom = 1; ox = oy = 0; apply(); return; } from = e.GetPosition(host); fx = ox; fy = oy; host.CaptureMouse(); };
            host.MouseMove += (s, e) => { if (from == null || !host.IsMouseCaptured) return; var p1 = e.GetPosition(host); ox = fx + p1.X - from.Value.X; oy = fy + p1.Y - from.Value.Y; apply(); };
            host.MouseLeftButtonUp += (s, e) => { from = null; host.ReleaseMouseCapture(); };
            d.KeyDown += (s, e) => { if (e.Key == Key.Escape) d.Close(); };
            d.ShowDialog();
        }

        Action<double> sliderAt;   // (window request "slider": the divider at a share of the width)
        void PictureSlider()
        {
            var a = cmp[0]; var b = cmp[1]; if (a == null || b == null) return;
            var ofB = PartPictures.Of(b.Labels).ToDictionary(p => p.Name, p => p.File);
            var parts = PartPictures.Of(a.Labels).Where(p => ofB.ContainsKey(p.Name)).Select(p => (p.Name, A: (Func<ImageSource>)(() => Paint.Picture(p.File)), B: (Func<ImageSource>)(() => Paint.Picture(ofB[p.Name])))).ToList();
            // (runs from before there was one of each part: the deck's)
            if (parts.Count == 0) { var pa = PicOf(a); var pb = PicOf(b); if (pa == null || pb == null) { Msg("One of the two has no picture of its run (older runs kept none).", "Compare pictures"); return; } parts.Add(("Deck", () => pa, () => pb)); }
            var (na, nb) = SliderNames(a, b); PictureSlider($"{na}  against  {nb}", $"A  {na} \u00B7 {a.Fps} fps", $"B  {nb} \u00B7 {b.Fps} fps", parts);
        }
        // The two builds as the rest of the page names them, with their versions; two tests of one build also by the test's name.
        static (string A, string B) SliderNames(BoardRow a, BoardRow b)
        {
            var two = new[] { a, b }; string name(BoardRow r) => string.IsNullOrEmpty(r.Build) ? r.Key : NameAmong(r, two, true, true); string na = name(a), nb = name(b);
            return na == nb ? ($"{na} ({a.Key})", $"{nb} ({b.Key})") : (na, nb);
        }
        // check: a self-check that gets the window (shown out of sight) in place of a person.
        internal sealed class SliderView { public Window W; public Grid Host; public Image A, B, Marks; public CheckBox Changes; public Func<bool> Busy; public List<Button> Parts; public TextBlock Note; public Action<double> Divide; public Action<double, Point> Zoom; }
        // What the window shows. More: said under the pictures.
        sealed class SliderSides { public string A = "", B = "", More = ""; public List<(string Name, Func<ImageSource> A, Func<ImageSource> B)> Parts = new List<(string, Func<ImageSource>, Func<ImageSource>)>(); }
        void PictureSlider(string title, string nameA, string nameB, List<(string Name, Func<ImageSource> A, Func<ImageSource> B)> parts, Action<SliderView> check = null) => PictureSlider(title, new SliderSides { A = nameA, B = nameB, Parts = parts }, null, check);
        // bar: what stands above the pictures, given the window and what shows other sides in it.
        void PictureSlider(string title, SliderSides sides, Func<Window, Action<SliderSides>, UIElement> bar, Action<SliderView> check = null)
        {
            double ar = 16 / 9.0; if (sides.Parts.Count > 0) try { var first = (BitmapSource)sides.Parts[0].A(); ar = first.PixelWidth / (double)first.PixelHeight; } catch (Exception e) { Box("The picture could not be opened:\n" + e.Message, "Compare pictures"); return; }   // the pictures' own shape
            var wa = SystemParameters.WorkArea;
            double w = Math.Min(1280, wa.Width - 80), h = Math.Min(w / ar, wa.Height - (bar == null ? 200 : 260)); w = h * ar;
            var xaml = Res("Dialog.xaml").Replace("{TITLE}", System.Security.SecurityElement.Escape(title)).Replace("Width=\"640\"", $"Width=\"{(int)w + 42}\"")
                .Replace("{BODY}", $"<StackPanel><Border x:Name=\"Bar\"/><WrapPanel x:Name=\"Parts\"/><Grid x:Name=\"Host\" Width=\"{(int)w}\" Height=\"{(int)h}\" ClipToBounds=\"True\" Cursor=\"SizeWE\" Background=\"#120F18\"/><TextBlock x:Name=\"Note\" TextWrapping=\"Wrap\" Foreground=\"#ADA4BC\" FontSize=\"12\" Margin=\"0,10,0,0\"/></StackPanel>");
            var d = (Window)XamlReader.Parse(xaml); if (check == null) d.Owner = win; try { d.Icon = win.Icon; } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            ((Button)d.FindName("DlgClose")).Click += (s, e) => d.Close();
            var host = (Grid)d.FindName("Host"); var note = (TextBlock)d.FindName("Note"); var row = (WrapPanel)d.FindName("Parts"); w = (int)w; h = (int)h;
            Image image() => new Image { Stretch = Stretch.Uniform, Width = w, Height = h, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            var imgA = image(); var imgB = image(); var marks = image(); var layerB = new Grid(); layerB.Children.Add(imgB);   // (B's layer is cut at the line, the picture in it is moved)
            var line = new Rectangle { Width = 2, Fill = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, Opacity = 0.9 };
            var knob = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(17), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = "\uE76B \uE76C", FontFamily = LabFont.Icons, FontSize = 9, Foreground = Brush("#120F18"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            Func<string, string, HorizontalAlignment, Border> tag = (t, col, al) => new Border { Background = Brush(col), CornerRadius = new CornerRadius(13), Padding = new Thickness(10, 4, 12, 4), Margin = new Thickness(12), HorizontalAlignment = al, VerticalAlignment = VerticalAlignment.Top,
                Child = new TextBlock { Text = t, Foreground = Brush("#120F18"), FontWeight = FontWeights.Bold, FontSize = 12 } };
            var tagA = tag("", ColA, HorizontalAlignment.Left); var tagB = tag("", ColB, HorizontalAlignment.Right);
            foreach (UIElement el in new UIElement[] { imgA, layerB, marks, line, knob, tagA, tagB }) host.Children.Add(el);
            var changes = new CheckBox { Content = "Show changes", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 10), ToolTip = "B's picture, in colour only where it differs from A's" };

            // Both pictures are zoomed and moved as one; the line stays where it is in the window.
            double at = w / 2, zoom = 1, ox = 0, oy = 0, fx = 0, fy = 0; Point? from = null; bool onLine = true;
            void Lay()
            {
                ox = Math.Min(0, Math.Max(w - w * zoom, ox)); oy = Math.Min(0, Math.Max(h - h * zoom, oy));
                foreach (var i in new[] { imgA, imgB, marks }) i.RenderTransform = Paint.Zoomed(zoom, ox, oy);
                layerB.Clip = new RectangleGeometry(new Rect(at, 0, Math.Max(0, w - at), h));   // (a new one each time: on Linux a changed one is not drawn again)
                line.Margin = new Thickness(at - 1, 0, 0, 0); knob.Margin = new Thickness(at - 17, 0, 0, 0);
            }
            void Divide(double x) { at = Math.Max(0, Math.Min(w, x)); Lay(); }
            void Zoom(double by, Point p) { double next = Math.Max(1, Math.Min(12, zoom * by)); ox = p.X - (p.X - ox) * next / zoom; oy = p.Y - (p.Y - oy) * next / zoom; zoom = next; Lay(); }
            var buttons = new List<Button>(); int shown = 0, asked = 0; bool busy = false;
            void Show(int i)
            {
                var parts = sides.Parts; shown = i; int mine = ++asked; busy = false; marks.Source = null; foreach (var el in new UIElement[] { layerB, line, knob, tagA, tagB }) el.Visibility = parts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                if (parts.Count == 0) { imgA.Source = imgB.Source = null; note.Text = sides.More; return; }
                try
                {
                    var a = (BitmapSource)parts[i].A(); var b = (BitmapSource)parts[i].B(); imgA.Source = a; imgB.Source = b;
                    note.Text = "Drag the line: left of it is A, right of it is B. Wheel: zoom both. Drag the picture while zoomed: move both. Double click: fit."
                        + (a.PixelWidth == b.PixelWidth && a.PixelHeight == b.PixelHeight ? "" : $"\nThe two were drawn at different sizes ({a.PixelWidth} x {a.PixelHeight} and {b.PixelWidth} x {b.PixelHeight}), so one looks softer for that alone.") + (sides.More == "" ? "" : "\n" + sides.More);
                    if (changes.IsChecked == true) Mark(a, b, mine);
                }
                catch (Exception e) { imgA.Source = imgB.Source = null; note.Text = "The pictures could not be opened: " + e.Message; }
                for (int n = 0; n < buttons.Count; n++) buttons[n].Opacity = n == i ? 1 : 0.55;
            }
            void Mark(BitmapSource a, BitmapSource b, int mine)
            {
                if (a.PixelWidth != b.PixelWidth || a.PixelHeight != b.PixelHeight) { note.Text += "\nChanges can't be marked in pictures of two sizes."; return; }
                busy = true; var before = note.Text; note.Text += "\nLooking for changes\u2026";
                System.Threading.Tasks.Task.Run(() =>
                {
                    int[] px = null; string failed = null; try { px = PictureTest.Marked(Paint.Pixels(a), Paint.Pixels(b), a.PixelWidth, out _); } catch (Exception e) { failed = e.Message; }
                    d.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (mine != asked) return; busy = false; if (failed != null) { note.Text = before + "\nThe changes could not be marked: " + failed; return; }
                        marks.Source = Paint.Of(px, a.PixelWidth); foreach (var el in new UIElement[] { layerB, line, knob }) el.Visibility = Visibility.Collapsed;
                        note.Text = before + "\nIn colour: where B differs from A. It doesn't say which one is right. Leaves, water and people can differ a little by themselves.";
                    }));
                });
            }
            void Fill(SliderSides now)
            {
                var was = shown < sides.Parts.Count ? sides.Parts[shown].Name : null; sides = now; var parts = now.Parts; ((TextBlock)tagA.Child).Text = now.A; ((TextBlock)tagB.Child).Text = now.B; row.Children.Clear(); buttons.Clear();
                for (int i = 0; i < parts.Count && parts.Count > 1; i++) { int mine = i; var x = Flat(parts[i].Name, "\uE8B9", () => Show(mine), "Both builds at the same moment of this part"); x.Margin = new Thickness(0, 0, 6, 10); AutomationProperties.SetName(x, parts[i].Name); buttons.Add(x); row.Children.Add(x); }
                if (parts.Count > 0) row.Children.Add(changes); Show(Math.Max(0, parts.FindIndex(p => p.Name == was)));   // (the same spot of other builds)
            }
            changes.Click += (s, e) => Show(shown); if (bar != null) ((Border)d.FindName("Bar")).Child = bar(d, Fill);
            Fill(sides); Lay(); sliderAt = f => Divide(f * w); d.Closed += (s, e) => { asked++; sliderAt = null; };
            host.MouseWheel += (s, e) => { Zoom(e.Delta > 0 ? 1.25 : 0.8, e.GetPosition(host)); e.Handled = true; };
            host.MouseLeftButtonDown += (s, e) =>
            {
                if (e.ClickCount >= 2) { zoom = 1; Lay(); return; }
                var p = e.GetPosition(host); onLine = marks.Source == null && (zoom == 1 || Math.Abs(p.X - at) < 20); from = p; fx = ox; fy = oy; host.CaptureMouse(); if (onLine) Divide(p.X);
            };
            host.MouseMove += (s, e) => { if (from == null || !host.IsMouseCaptured) return; var p = e.GetPosition(host); if (onLine) { Divide(p.X); return; } ox = fx + p.X - from.Value.X; oy = fy + p.Y - from.Value.Y; Lay(); };
            host.MouseLeftButtonUp += (s, e) => { from = null; host.ReleaseMouseCapture(); };
            d.KeyDown += (s, e) => { if (e.Key == Key.Escape) d.Close(); };
            if (check == null) { d.ShowDialog(); return; }
            d.WindowStartupLocation = WindowStartupLocation.Manual; d.Left = -4000; d.Top = -4000; d.ShowActivated = false; d.Show(); d.UpdateLayout();
            try { check(new SliderView { W = d, Host = host, A = imgA, B = imgB, Marks = marks, Changes = changes, Busy = () => busy, Parts = buttons, Note = note, Divide = Divide, Zoom = Zoom }); } finally { d.Close(); }
        }
    }
}
