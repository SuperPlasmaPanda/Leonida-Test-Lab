// What the runner and the agent ask of the Lab's window, when there is one. The window puts itself here when it opens;
// a program without one (an agent, the console) has NoScreen, which agrees to nothing and shows nothing.
using System;

namespace Ltl
{
    interface ILabScreen
    {
        bool Open { get; }
        bool AskPack(Engine e);                       // may this build pack be downloaded
        string BenchOverlayMode { get; }
        void BenchOverlayOn(int pid, string label);
        void BenchOverlayOff();
        IntPtr OverlayWindow { get; }                 // IntPtr.Zero: not shown
        void WithoutOverlay(Action take);
        bool OnItsThread { get; }                     // called on the window's own thread: do nothing slow
        void Later(Action redraw);                    // on the window's thread, when it is free
        string OpenCapture(string kind, string label); // a run's capture, in the program made for it; what happened, in words
    }

    static class LabScreen { public static ILabScreen Now = new NoScreen(); }

    sealed class NoScreen : ILabScreen
    {
        public bool Open => false;
        public bool AskPack(Engine e) => false;
        public string BenchOverlayMode => Lab.Get("BenchOverlay", "detailed");
        public void BenchOverlayOn(int pid, string label) { }
        public void BenchOverlayOff() { }
        public IntPtr OverlayWindow => IntPtr.Zero;
        public void WithoutOverlay(Action take) => take();
        public bool OnItsThread => false;
        public void Later(Action redraw) { }
        public string OpenCapture(string kind, string label) => throw new NotOnThisSystem(Os.Name, "opening a capture in PIX, Windows Performance Analyzer or Radeon GPU Profiler");
    }
}
