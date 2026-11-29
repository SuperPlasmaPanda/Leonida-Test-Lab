// Compare pictures: A and B's deck screenshots on top of each other, with a divider to drag: left of
// it is A, right of it is B.
using System;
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
            System.Windows.Media.Imaging.BitmapSource src;
            try
            {
                var bi = new System.Windows.Media.Imaging.BitmapImage(); bi.BeginInit(); bi.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad; bi.UriSource = new Uri(path); bi.EndInit(); bi.Freeze();
                int top = (int)Math.Ceiling(bi.PixelHeight * 0.045); src = new System.Windows.Media.Imaging.CroppedBitmap(bi, new Int32Rect(0, top, bi.PixelWidth, bi.PixelHeight - top));   // without the game window's title bar
            }
            catch (Exception e) { Box("The picture could not be opened:\n" + e.Message, "Picture"); return; }
            var wa = SystemParameters.WorkArea; double ar = src.PixelWidth / (double)src.PixelHeight;
            double w = Math.Min(Math.Min(1600, src.PixelWidth), wa.Width - 80), h = Math.Min(w / ar, wa.Height - 130); w = h * ar;
            var xaml = Res("Dialog.xaml").Replace("{TITLE}", System.Security.SecurityElement.Escape(title)).Replace("Width=\"640\"", $"Width=\"{(int)w + 42}\"")
                .Replace("{BODY}", $"<Grid x:Name=\"Host\" Width=\"{(int)w}\" Height=\"{(int)h}\" ClipToBounds=\"True\" Background=\"#120F18\" Cursor=\"Hand\"><Image x:Name=\"Pic\" Stretch=\"Uniform\"/></Grid><TextBlock Text=\"Wheel: zoom in and out. Drag: move. Double click: fit.\" Foreground=\"#8D839C\" Margin=\"0,10,0,0\"/>");
            var d = (Window)XamlReader.Parse(xaml); d.Owner = win; try { d.Icon = win.Icon; } catch { }
            ((Button)d.FindName("DlgClose")).Click += (s, e) => d.Close();
            var host = (Grid)d.FindName("Host"); var img = (Image)d.FindName("Pic"); img.Source = src;
            // Zoom around the pointer (wheel), move (drag), fit again (double click).
            double zoom = 1, ox = 0, oy = 0; Point? from = null; double fx = 0, fy = 0;
            Action apply = () =>
            {
                zoom = Math.Max(1, Math.Min(12, zoom)); ox = Math.Min(0, Math.Max(w - w * zoom, ox)); oy = Math.Min(0, Math.Max(h - h * zoom, oy));
                img.RenderTransform = new MatrixTransform(zoom, 0, 0, zoom, ox, oy);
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
            var pa = PicOf(a); var pb = PicOf(b);
            if (pa == null || pb == null) { Msg("One of the two has no picture on the deck (older runs kept none).", "Compare pictures"); return; }
            var wa = SystemParameters.WorkArea; double ar = ((System.Windows.Media.Imaging.BitmapSource)pa).PixelWidth / (double)((System.Windows.Media.Imaging.BitmapSource)pa).PixelHeight;   // the pictures' own shape
            double w = Math.Min(1280, wa.Width - 80), h = Math.Min(w / ar, wa.Height - 150); w = h * ar;
            var xaml = Res("Dialog.xaml").Replace("{TITLE}", System.Security.SecurityElement.Escape($"{a.Key}  against  {b.Key}")).Replace("Width=\"640\"", $"Width=\"{(int)w + 42}\"")
                .Replace("{BODY}", $"<Grid x:Name=\"Host\" Width=\"{(int)w}\" Height=\"{(int)h}\" ClipToBounds=\"True\" Cursor=\"SizeWE\" Background=\"#120F18\"/><TextBlock Text=\"Drag across the picture: left of the line is A, right of it is B.\" Foreground=\"#8D839C\" Margin=\"0,10,0,0\"/>");
            var d = (Window)XamlReader.Parse(xaml); d.Owner = win; try { d.Icon = win.Icon; } catch { }
            ((Button)d.FindName("DlgClose")).Click += (s, e) => d.Close();
            var host = (Grid)d.FindName("Host");
            var imgA = new Image { Source = pa, Stretch = Stretch.UniformToFill }; var imgB = new Image { Source = pb, Stretch = Stretch.UniformToFill };
            var clip = new RectangleGeometry(); imgB.Clip = clip;
            var line = new Rectangle { Width = 2, Fill = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, Opacity = 0.9 };
            var knob = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(17), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = " ", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 9, Foreground = Brush("#120F18"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            Func<string, string, HorizontalAlignment, Border> tag = (t, col, al) => new Border { Background = Brush(col), CornerRadius = new CornerRadius(13), Padding = new Thickness(10, 4, 12, 4), Margin = new Thickness(12), HorizontalAlignment = al, VerticalAlignment = VerticalAlignment.Top,
                Child = new TextBlock { Text = t, Foreground = Brush("#120F18"), FontWeight = FontWeights.Bold, FontSize = 12 } };
            foreach (UIElement el in new UIElement[] { imgA, imgB, line, knob, tag($"A  {a.Key} · {a.Fps} fps", ColA, HorizontalAlignment.Left), tag($"B  {b.Key} · {b.Fps} fps", ColB, HorizontalAlignment.Right) }) host.Children.Add(el);
            Action<double> set = x =>
            {
                x = Math.Max(0, Math.Min(w, x));
                clip.Rect = new Rect(x, 0, Math.Max(0, w - x), h); line.Margin = new Thickness(x - 1, 0, 0, 0); knob.Margin = new Thickness(x - 17, 0, 0, 0);
            };
            set(w / 2); sliderAt = f => set(f * w); d.Closed += (s, e) => sliderAt = null;
            host.MouseLeftButtonDown += (s, e) => { host.CaptureMouse(); set(e.GetPosition(host).X); };
            host.MouseMove += (s, e) => { if (e.LeftButton == MouseButtonState.Pressed) set(e.GetPosition(host).X); };
            host.MouseLeftButtonUp += (s, e) => host.ReleaseMouseCapture();
            d.KeyDown += (s, e) => { if (e.Key == Key.Escape) d.Close(); };
            d.ShowDialog();
        }
    }
}
