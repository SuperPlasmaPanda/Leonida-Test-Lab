// Whether the overlay is on, over a benchmark or while playing, its key and its parts: what Settings and the runner ask.
// The overlay's own window is Overlay.cs.
using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows;

namespace Ltl
{
    public partial class MainUi
    {
        Overlay overlay;
        public static string OverlayMode => OverlayModes.Of("Overlay", "off");
        // Over benchmark runs: on (detailed) unless turned off; it reads only what the run records anyway.
        public static string BenchOverlayMode => OverlayModes.Of("BenchOverlay", "detailed");

        // Play started: the overlay's (hidden) window and its key, for as long as the game runs.
        void OverlayStart(Process game, string bench = null, bool barsStay16x9 = false) { try { overlay?.Close(); overlay = new Overlay(game, bench, barsStay16x9); } catch (Exception ex) { Runner.Event("overlay: not started: " + ex.Message); } }
        void OverlayStop() { try { overlay?.Close(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } overlay = null; }

        // Over a benchmark run's game, from the runner (BenchOverlay: detailed unless set off), and gone when it ends. The run is
        // marked in its tools file, so its results say the overlay was on.
        internal static void BenchOverlayOn(int pid, string label)
        {
            var ui = Current; if (ui == null || ui.win == null) return;   // (off: its window is there all the same, unseen, for the key that stops the test)
            try
            {
                var p = Process.GetProcessById(pid);
                ui.win.Dispatcher.BeginInvoke(new Action(() => ui.OverlayStart(p, label)));
                if (BenchOverlayMode != "off") U.Write(Lab.R(label + "-overlay.txt"), BenchOverlayMode == "detailed" ? "overlay=on (detailed: shown over the game; the card's heaviest work from the Lab's card timer where that is on; a build's own hook is not read in detail for it; frame times from the run's own PresentMon)" : "overlay=on (small: shown over the game; reads the run's own frame times, nothing more captured)");   // (into its tools file: WriteTools)
            }
            catch (Exception ex) { Runner.Event($"{label}: overlay: not started: {ex.Message}"); }
        }
        // Stops the test from inside its game, which stays above every other window: with one screen the Lab can't be reached there.
        internal const string StopKey = "Esc"; internal const int StopHoldMs = 2000;
        internal static void StopByKey(string label) { var ui = Current; ui?.win?.Dispatcher.BeginInvoke(new Action(() => ui.StopTest(label))); }
        // The tests that wait are paused, or the next one's game would be in front again at once.
        void StopTest(string label)
        {
            // (the touch can have ended the run by itself while the key was held: the tests that wait, its repeat among them, are paused all the same)
            Runner.Event($"{label}: stopped by holding {StopKey}");
            QueuePause.On(); int wait = MoveAll(Lab.Queue, Lab.Paused).Count;
            if (Following.Name is string first && label.StartsWith(first + "-"))
            {
                // (its page goes with it: without a word the test looked lost, a tester, 30 Dec 2026)
                var build = U.Pretty(Following.Build)[0]; StopFirstTest(first);
                Toast("Test stopped", $"{build} is still in your builds. Nothing was counted: start its test again when you like", Txt2C, null);
            }
            else { if (Runner.Current == label) Skip(); SafeRefresh(); Toast("Test stopped", wait == 0 ? "Nothing else is waiting" : $"{wait} waiting {(wait == 1 ? "test is" : "tests are")} paused: \"Resume\" goes on", Txt2C, null); }
            if (win.WindowState == WindowState.Minimized) win.WindowState = WindowState.Normal; win.Activate();
        }
        // A picture of the screen (the last way the runner has of the game's own) is taken without the overlay on it.
        internal static void WithoutOverlay(Action take)
        {
            var ui = Current; Overlay o = ui?.overlay; bool hid = false;
            try { if (o != null) ui.win.Dispatcher.Invoke(new Action(() => { o.Aside = true; if (o.IsVisible) { o.Opacity = 0; hid = true; } })); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            if (hid) Thread.Sleep(60);   // (the screen as it is once the window has gone)
            try { take(); } finally { if (o != null) { o.Aside = false; if (hid) try { ui.win.Dispatcher.BeginInvoke(new Action(() => o.Opacity = 1)); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } } }
        }
        internal static void BenchOverlayOff() { var ui = Current; if (ui?.win == null) return; try { ui.win.Dispatcher.BeginInvoke(new Action(() => { if (ui.overlay != null && Runner.PlayPid == 0) ui.OverlayStop(); })); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
    }

    // The overlay's key in Play: "~", "F8", "Ctrl+Shift+O"... (setting OverlayKey).
    static class OverlayKey
    {
        static string Shown() { var k = Lab.Get("OverlayKey", "~").Trim(); return k == "`" ? "~" : k; }
        // (a key in Settings.txt that is none: "~", as Settings itself keeps)
        public static string InUse() => Parse(Shown(), out _, out _) ? Shown() : "~";
        public static bool Parse(string text, out uint mods, out uint vk)
        {
            mods = 0; vk = 0; if (string.IsNullOrWhiteSpace(text)) return false;
            var parts = text.Trim() == "+" ? new[] { "+" } : text.Split('+').Select(x => x.Trim()).ToArray();
            for (int i = 0; i < parts.Length - 1; i++)
                switch (parts[i].ToLowerInvariant()) { case "ctrl": case "control": mods |= 2; break; case "shift": mods |= 4; break; case "alt": mods |= 1; break; case "win": mods |= 8; break; default: return false; }
            var k = parts[parts.Length - 1];
            if (k == "~" || k == "`" || k.Equals("tilde", StringComparison.OrdinalIgnoreCase)) { vk = 0xC0; return true; }
            if (k.Equals("esc", StringComparison.OrdinalIgnoreCase)) { vk = 0x1B; return true; } // (Windows' own name for it is Escape)
            if (k.Length == 1 && char.IsAsciiLetterOrDigit(k[0])) { vk = char.ToUpperInvariant(k[0]); return true; }
            var fm = System.Text.RegularExpressions.Regex.Match(k, @"^[Ff](\d{1,2})$"); if (fm.Success && int.TryParse(fm.Groups[1].Value, out var fn) && fn >= 1 && fn <= 24) { vk = (uint)(0x6F + fn); return true; }
            if (Enum.TryParse<Key>(k, true, out var key)) { vk = (uint)KeyInterop.VirtualKeyFromKey(key); return vk != 0; }
            return false;
        }
    }

    static class OverlayParts
    {
        // The sections a person switched off in Settings (OverlayHide, a comma list of their ids: OverlaySections).
        public static readonly string[][] All = {
            new[] { "graph", "Frame-time graph" }, new[] { "limits", "What limits the frame" }, new[] { "screen", "On the screen" }, new[] { "card", "Graphics card" },
            new[] { "given", "What the game asks of the card" }, new[] { "cpu", "CPU and memory" }, new[] { "cores", "Each CPU thread" }, new[] { "build", "The build's own counts" },
            new[] { "cardtime", "Card time per frame" }, new[] { "stutters", "Stutters" } };
    }
}
