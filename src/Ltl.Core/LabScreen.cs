// What the runner and the agent ask of the Lab's window, when there is one. The window puts itself here when it opens;
// a program without one (an agent, the console) has NoScreen, which agrees to nothing and shows nothing.
using System;

namespace Ltl
{
    interface ILabScreen
    {
        bool Open { get; }
        bool AskPack(Engine e);                       // may this build pack be downloaded
        bool AskFetch(string title, string words);    // may a build's own tool download what it needs
        string BenchOverlayMode { get; }
        void BenchOverlayOn(int pid, string label);
        void BenchOverlayOff();
        IntPtr OverlayWindow { get; }                 // IntPtr.Zero: not shown
        void WithoutOverlay(Action take);
        bool OnItsThread { get; }                     // called on the window's own thread: do nothing slow
        void Later(Action redraw);                    // on the window's thread, when it is free
    }

    static class LabScreen { public static ILabScreen Now = new NoScreen(); }

    sealed class NoScreen : ILabScreen
    {
        public bool Open => false;
        public bool AskPack(Engine e) => false;
        public bool AskFetch(string title, string words) => false;
        public string BenchOverlayMode => OverlayModes.Of("BenchOverlay", "detailed");
        public void BenchOverlayOn(int pid, string label) { }
        public void BenchOverlayOff() { }
        public IntPtr OverlayWindow => IntPtr.Zero;
        public void WithoutOverlay(Action take) => take();
        public bool OnItsThread => false;
        public void Later(Action redraw) { }
    }

    // The overlay's modes in Settings.txt. A value that is none of them (BenchOverlay=1) is the default, never a panel with
    // most of it missing.
    static class OverlayModes
    {
        public static string Of(string key, string otherwise) => Pick(Lab.Get(key, otherwise), otherwise);
        internal static string Pick(string set, string otherwise) { set = (set ?? "").Trim().ToLowerInvariant(); return set == "off" || set == "small" || set == "detailed" ? set : set == "0" ? "off" : otherwise; }
        // What the overlay's key does in a game: off, small, detailed, off again.
        public static string Next(string mode) => mode == "off" ? "small" : mode == "small" ? "detailed" : "off";
        // The mode in a game: what the key last chose there, over the setting it was pressed under; else the setting.
        public static string InGame(string set, string pressed, string pressedOver) => pressed != null && set == pressedOver ? pressed : set;
        // How the key works, for the Play settings: from what a game starts with.
        public static string KeyHint(string start, string key) => start == "off" ? $"Press {key} in the game to show it, again for more detail, and once more to hide it."
            : start == "small" ? $"Shown from the start. Press {key} in the game for more detail, and again to hide it." : $"Shown from the start. Press {key} in the game to hide it.";
    }
}
