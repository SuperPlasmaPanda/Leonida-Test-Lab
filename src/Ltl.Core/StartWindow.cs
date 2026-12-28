// Some builds open a small window of their own before the game's: "Preparing graphics programs", with a "Play now" button. A key of the
// Lab's presses that button and cuts the shaders short (Golden Hour 0.7.1.3, 26 Dec 2026: 9% made), and the overlay has nothing to show there.
// Such a window is told from the game's by the card: the program holds next to none of its memory (44 MB; a game's start screen holds
// over 1 GB) while the game isn't drawn yet.
using System;

namespace Ltl
{
    static class StartWindow
    {
        internal const int DrawnMb = 200, SmallHeight = 700, NoFrames = 20;
        // cardMb: the card's memory the program holds; 0 or less: not told. height: of its window; 0: not told.
        internal static bool Drawn(double cardMb) => cardMb >= DrawnMb;
        internal static bool Is(double cardMb, int height) => !Drawn(cardMb) && height > 0 && height < SmallHeight;

        // The overlay shows once the game draws: frames were counted. Where frames can't be counted it goes by the card alone, after a while.
        internal sealed class Game
        {
            double since = -1; public bool Draws { get; private set; }
            public bool Look(double secs, bool frames, double cardMb, int height)
            {
                if (Draws) return true; if (cardMb > 0 ? !Drawn(cardMb) : height < SmallHeight) { since = -1; return false; }
                if (since < 0) since = secs; return Draws = frames || secs - since >= NoFrames;
            }
        }
    }
}
