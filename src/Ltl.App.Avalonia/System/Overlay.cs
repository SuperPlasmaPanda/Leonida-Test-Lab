// The overlay's window on Linux: not written yet. It says so when it is asked for (the runner notes it in its events), and
// everything else about the overlay (its settings, its key) is the shared Ui/OverlayChoice.cs.
using System;
using System.Diagnostics;

namespace Ltl
{
    public sealed class Overlay : Window
    {
        public Overlay(Process game, string bench = null) => throw new NotOnThisSystem(Os.Name, "the overlay over the game");
        public static IntPtr Shown => IntPtr.Zero;
    }
}
