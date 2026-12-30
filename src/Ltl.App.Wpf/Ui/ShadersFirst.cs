// Play of a build that has no shaders in the Lab, while this PC has some for it (TakeOver.cs): they are copied first, then it starts.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    public partial class MainUi
    {
        string taking; int takingPct;   // (the build that shaders are being copied for, and how far that is)
        void PlayMoreAgain() { playMoreSig = null; FillPlayMore(FindBuild(playPick), playPick); }

        // Play of a build without shaders: first a copy of those that are on this PC already, on a worker, then it starts. false: nothing to look for.
        readonly HashSet<string> shadersLooked = new HashSet<string>();
        bool ShadersFirst(KnownBuild k, string mode)
        {
            if (taking == k.Name) return true; if (taking != null || Runner.Current != null || shadersLooked.Contains(k.Name)) return false; var all = (allBuilds ?? new List<KnownBuild>()).ToList();
            try { if (TakeOver.Find(k, all, maybe: true) == null) return false; } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Diagnostics.Skipped(e); return false; }
            if (!Runner.BeginCleanup("copying the shaders")) return false;
            shadersLooked.Add(k.Name); taking = k.Name; takingPct = 0; PlayMoreAgain(); bool said = false;
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    TakeOver.Begin(k, all, part => { if (!said) { said = true; win.Dispatcher.BeginInvoke(new Action(() => Toast("Copying shaders before Play", $"{U.PrettyFull(k.Name)} starts by itself when they are there. This can take a few minutes", Txt2C, null, 60))); } int now = (int)(part * 100); if (now <= takingPct) return; takingPct = now; win.Dispatcher.BeginInvoke(new Action(PlayMoreAgain)); });
                }
                catch (Exception e) { Diagnostics.Log("copy shaders before Play", e); }
                finally { Runner.Cleaning = false; }
                win.Dispatcher.BeginInvoke(new Action(() =>
                {
                    taking = null; shaderAt.Remove(k.Name); PlayMoreAgain(); if (U.GameRunning()) return;
                    try { StartPlay(k, mode); SafeRefresh(); } catch (Exception e) { Msg($"Could not start {k.Name}: {e.Message}", "Play"); }
                }));
            });
            return true;
        }
    }
}
