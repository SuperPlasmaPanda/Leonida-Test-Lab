// The Lab's window as the runner and the agent see it (ILabScreen). It is there from the start of the program; what it
// is asked while no window is open does what it always did then.
using System;
using System.Windows;
using System.Windows.Threading;

namespace Ltl
{
    sealed class WindowScreen : ILabScreen
    {
        public bool Open => MainUi.Current != null;
        public bool AskPack(Engine e) => MainUi.AskPack(e);
        public string BenchOverlayMode => MainUi.BenchOverlayMode;
        public void BenchOverlayOn(int pid, string label) => MainUi.BenchOverlayOn(pid, label);
        public void BenchOverlayOff() => MainUi.BenchOverlayOff();
        public IntPtr OverlayWindow => Overlay.Shown;
        public void WithoutOverlay(Action take) => MainUi.WithoutOverlay(take);
        public bool OnItsThread => Application.Current?.Dispatcher.CheckAccess() == true;
        public void Later(Action redraw) => Application.Current?.Dispatcher.BeginInvoke(redraw, DispatcherPriority.Background);
        public string OpenCapture(string kind, string label) => MainUi.OpenCapture(kind, label);
    }
}
