// What the overlay's window (Ui/Overlay.cs, shared with the Windows app) asks of Linux; the work itself is LinuxOverGame.cs.
using System;
using Sight = Ltl.LinuxOverGame.Sight;

namespace Ltl
{
    sealed class OverGame : IDisposable
    {
        readonly Window w; readonly LinuxOverGame over; Viewbox holder; UIElement body;
        public OverGame(Window w, int pid, Action pressed) { this.w = w; w.UseLayoutRounding = false; Avalonia.Media.TextOptions.SetTextHintingMode(w, Avalonia.Media.TextHintingMode.None); Avalonia.Media.TextOptions.SetTextRenderingMode(w, Avalonia.Media.TextRenderingMode.Antialias);   // (grey smoothing, as Windows draws on a see-through window: coloured edges are for a known background)
            over = new LinuxOverGame(Handle, pid, pressed); }
        public IntPtr Handle => w.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        public double Scale => Application.Screens.Primary?.Scaling ?? 1;
        public Sight None => default;
        public Sight See() => over.See();
        public void Key(bool on) { if (!on) over.Key(false, 0, 0); else if (OverlayKey.Parse(OverlayKey.InUse(), out var mods, out var vk)) over.Key(true, mods, vk); }
        // The overlay's panel, and how high it may be: a higher one is shrunk.
        public UIElement Body(UIElement panel) => holder = new Viewbox { Child = body = panel, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
        public void Fit(double room) => holder.MaxHeight = room > 100 ? room * Scale / w.RenderScaling : double.PositiveInfinity;   // (room: by the main screen's scale; the window is drawn by its own)
        public void Raise() => over.Raise();
        public void Dispose() => over.Dispose();
    }
}
