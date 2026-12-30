// A controller in Play: the D-pad or left stick moves between the library cards (the card under the ring is picked),
// Cross / A plays it, Options / Start opens its settings (Advanced), Circle / B goes back. Only while this window is in
// front, Play is shown and no game is running. The controller itself is read by Pad (Pad.cs).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace Ltl
{
    [Flags] enum PadB { None = 0, Up = 1, Down = 2, Left = 4, Right = 8, Ok = 16, Back = 32, Menu = 64 }

    public partial class MainUi
    {
        Border padCard; CardRing padRing; PadB padLast; DateTime padNext = DateTime.MinValue, gameCheck = DateTime.MinValue; volatile bool gameOn, lookingForGame; volatile string foreignGame, testHold;   // (a game the Lab did not start, and why no test may start: as of the last look)
        // Is a game running? Asked of Windows every 2 s at most, beside the window: while a game closes and gives its memory back, the answer
        // can take seconds, and the window must not stand still for it.
        Func<bool> anyGame = U.GameRunning;   // (another one in its check)
        void LookForGame()
        {
            if (lookingForGame || (DateTime.UtcNow - gameCheck).TotalSeconds < 2) return; gameCheck = DateTime.UtcNow; lookingForGame = true;
            System.Threading.Tasks.Task.Run(() =>
            {
                var took = System.Diagnostics.Stopwatch.StartNew();
                try { gameOn = anyGame(); foreignGame = U.ForeignGame(); testHold = Runner.GameHold(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                finally { lookingForGame = false; }
                if (took.ElapsedMilliseconds > StandstillWatch.Limit) StandstillWatch.Note($"looking for a running game took {took.Elapsed.TotalSeconds.ToString("0.0", U.Inv)} s; the window did not wait for it");
            });
        }
        bool GameOn => gameOn || (playProc != null && !playProc.HasExited);
        void WirePad()
        {
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
            t.Tick += (s, e) => StandstillWatch.While("the controller", () =>
            {
                LookForGame();
                bool live = win.IsActive && playMode && !GameOn && win.WindowState != WindowState.Minimized;
                Pad.Listen(live);
                if (!live) { if (padCard != null) Ring(null); padLast = PadB.None; return; }
                var b = Pad.Now(); var pressed = b & ~padLast; var dir = b & (PadB.Up | PadB.Down | PadB.Left | PadB.Right);
                if (dir != 0 && ((pressed & dir) != 0 || DateTime.UtcNow >= padNext)) { padNext = DateTime.UtcNow.AddMilliseconds((pressed & dir) != 0 ? 320 : 130); Move(dir); }
                if ((pressed & PadB.Ok) != 0 && padCard?.Tag is string build) PlayBuild(build);
                if ((pressed & PadB.Menu) != 0 && padCard != null) { var adv = E<ToggleButton>("PlayAdvBtn"); adv.IsChecked = true; ((FrameworkElement)ui["PlayAdv"]).BringIntoView(); }
                if ((pressed & PadB.Back) != 0) { var adv = E<ToggleButton>("PlayAdvBtn"); if (adv.IsChecked == true) adv.IsChecked = false; else Ring(null); }
                padLast = b;
            });
            t.Start();
            win.Closing += (s, e) => Pad.Listen(false);
        }
        List<Border> Cards()
        {
            var o = new List<Border>(); var ic = (ItemsControl)ui["BuildCards"];
            void walk(DependencyObject d) { for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) { var c = VisualTreeHelper.GetChild(d, i); if (c is Border b && b.Tag is string && b.IsVisible) o.Add(b); else walk(c); } }
            walk(ic); return o;
        }
        void Ring(Border card)
        {
            padRing?.Remove();
            padCard = card; padRing = null; if (card == null) return;
            var tag = (string)card.Tag;
            playPick = tag; playPicked = true; Lab.Set("PlayPick", playPick); SafeRefresh();
            // (the pick makes the cards again: the ring goes on the new copy of the card, once it is laid out)
            win.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (playPick != tag) return;
                var c = Cards().FirstOrDefault(x => (string)x.Tag == tag) ?? card;
                padRing?.Remove();
                padCard = c; padRing = null;
                padRing = CardRing.Around(c);
                c.BringIntoView();
            }), DispatcherPriority.Loaded);
        }
        void Move(PadB dir)
        {
            var cards = Cards(); if (cards.Count == 0) return;
            if (padCard == null || !cards.Contains(padCard))
            {
                // (the cards are made again after each pick: carry on from the picked card's new copy, not from the start)
                var again = padCard == null ? null : cards.FirstOrDefault(c => (string)c.Tag == playPick);
                if (again == null) { Ring(cards.FirstOrDefault(c => (string)c.Tag == playPick) ?? cards[0]); return; }
                padRing?.Remove(); padCard = again; padRing = CardRing.Around(again);
            }
            var root = (Visual)ui["BuildCards"];
            Func<Border, Point> mid = c => c.TransformToAncestor(root).Transform(new Point(c.ActualWidth / 2, c.ActualHeight / 2));
            var at = mid(padCard); Border best = null; double bestD = double.MaxValue;
            foreach (var c in cards.Where(c => c != padCard))
            {
                var p = mid(c); double dx = p.X - at.X, dy = p.Y - at.Y;
                bool ok = dir.HasFlag(PadB.Right) ? dx > 10 : dir.HasFlag(PadB.Left) ? dx < -10 : dir.HasFlag(PadB.Down) ? dy > 10 : dy < -10;
                if (!ok) continue;
                double main = dir.HasFlag(PadB.Right) || dir.HasFlag(PadB.Left) ? Math.Abs(dx) : Math.Abs(dy), side = dir.HasFlag(PadB.Right) || dir.HasFlag(PadB.Left) ? Math.Abs(dy) : Math.Abs(dx);
                double d = main + side * 3; if (d < bestD) { bestD = d; best = c; }
            }
            if (best != null) Ring(best);
        }
    }
}
