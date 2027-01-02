// Another version of a build that is here already (TakeOver.cs): the question whether it takes over the shaders, Play settings and note, and,
// once it has worked, whether the other version goes. Each is asked once, as a message in the corner, and stays as a button on the build's Play page.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Ltl
{
    public partial class MainUi
    {
        readonly Dictionary<string, TakeOver.Offer> takeOffers = new Dictionary<string, TakeOver.Offer>(); readonly HashSet<string> takeAsked = new HashSet<string>(), takeTell = new HashSet<string>();
        string taking; int takingPct;   // (the build that shaders are being copied for, and how far that is)
        void PlayMoreAgain() { playMoreSig = null; FillPlayMore(FindBuild(playPick), playPick); }

        // What a build could take over: looked for on a worker, once, and never while a run is timed. tell: it was just added, so the person is asked.
        void TakeOfferLater(KnownBuild k, bool tell = false)
        {
            if (tell) takeTell.Add(k.Name); if (takeOffers.TryGetValue(k.Name, out var known)) { Tell(k, known); return; }
            if (Runner.Current != null || Runner.Cleaning || !takeAsked.Add(k.Name)) return;
            var all = (allBuilds ?? new List<KnownBuild>()).ToList();
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                TakeOver.Offer o = null; try { o = TakeOver.For(k, all); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                win.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!takeAsked.Contains(k.Name)) return; takeOffers[k.Name] = o; Tell(k, o); if (o != null) PlayMoreAgain();   // (not of a list of builds from before)
                }));
            });
        }
        void Tell(KnownBuild k, TakeOver.Offer o)
        {
            if (!takeTell.Remove(k.Name) || o == null) return;
            Toast($"You have {U.PrettyFull(o.From.Name)} already", o.Any ? $"Click to give {U.PrettyFull(k.Name)} a copy of {o.What(Bytes)}" : "Click to see what this version could take over", AccC, () => TakeOverAsk(k), 60);
        }
        // Another build came or went, or something was taken: what was found is looked for again.
        void TakeAnew() { takeOffers.Clear(); takeAsked.Clear(); }

        void TakeOverAsk(KnownBuild k)
        {
            if (!takeOffers.TryGetValue(k.Name, out var o) || o == null) return; string its = U.PrettyFull(k.Name), old = U.PrettyFull(o.From.Name);
            if (!o.Any) { Msg($"{its} could take over a copy of {old}'s shaders, but there is {o.NoRoom}.", "Another version"); TakeAnew(); PlayMoreAgain(); return; }
            if (Runner.GameHold() != null || Runner.Current != null || warming != null || U.GameRunning()) { Msg("Wait until the test, the warm-up or the game going on is over.", "Another version"); return; }
            var text = $"Copy {old}'s {o.What(Bytes).Substring(4)} to {its}?\n\n"
                + (o.Shaders > 0 ? $"Shaders that are the same in both versions then don't have to be made again. How many that are depends on the build. The rest is made as always, when you press Warm up or while you play.\n\n" : "")
                + (o.NoRoom != null ? $"Its shaders are left out: {o.NoRoom}.\n\n" : "") + (o.Settings ? "Settings that only one version knows are left out.\n\n" : "") + $"{old} keeps all of its own.";
            if (!Box(text, "Another version", "Copy", no: "Not now")) return;
            if (taking != null || !Runner.BeginCleanup("copying the shaders")) { Toast("Not now", "The Test Lab is busy. Try again in a moment.", Txt2C, null); return; }   // (no game starts meanwhile)
            taking = k.Name; takingPct = 0; PlayMoreAgain();
            System.Threading.Tasks.Task.Run(() =>
            {
                string wrong = null;
                try { wrong = TakeOver.Take(k, o, part => { int now = (int)(part * 100); if (now > takingPct) { takingPct = now; win.Dispatcher.BeginInvoke(new Action(PlayMoreAgain)); } }); }
                catch (Exception e) { wrong = e.Message; Diagnostics.Log("take over from another version", e); }
                finally { Runner.Cleaning = false; }
                win.Dispatcher.BeginInvoke(new Action(() =>
                {
                    taking = null; TakeAnew(); shaderAt.Remove(k.Name); cardsSig = null; PlayMoreAgain();
                    if (wrong != null) Toast($"Nothing was copied to {its}", wrong, BadC, null, 60);
                    else Toast($"{its} has {old}'s {(o.Shaders > 0 ? "shaders" : o.Settings ? "Play settings" : "note")}", o.Shaders > 0 ? "Press Warm up to make the ones that are missing" : "", GoodC, null, 10);
                }));
            });
        }

        // A person starts a build that has no shaders, and none were found on this PC (Max, 30 Dec 2026: "unable to find shader, select folder or start
        // from scratch"): asked before go, until they chose. Never where nobody may be there to answer: an agent's request, the shader line, a queued test.
        void AskShaders(KnownBuild k, Action go, Window owner = null)
        {
            if (!TakeOver.Nothing(k, allBuilds ?? new List<KnownBuild>())) { go(); return; }
            var way = Choose($"No shaders for {U.PrettyFull(k.Name)} were found on this PC.\n\nDo you have them in another folder, such as another copy of this build? Then select it, and the Lab copies them.\n\nIf not, start from scratch. Making them can take from minutes to hours, but only once.", "No shaders found", "Select folder", false, owner, "Start from scratch");
            if (way == true) ShadersFrom(k, go, owner); else if (way == false) { TakeOver.Told(k.Name, null, "done"); go(); }
        }

        // Shaders in a folder nothing names, picked by the person: looked for in it on a worker, asked once, then copied.
        void ShadersFrom(KnownBuild k, Action then = null, Window owner = null)   // then: what they were asked for; no folder: the question again
        {
            var folder = FolderPick.Ask(owner ?? win, "Pick the folder of the other copy of this build, or its shader folder", Path.GetDirectoryName(Paths.Bare(k.Dir))); if (folder == null) { if (then != null) AskShaders(k, then, owner); return; } string its = U.PrettyFull(k.Name);
            Toast("Looking for shaders…", folder, Txt2C, null);
            System.Threading.Tasks.Task.Run(() =>
            {
                (ShaderPlaces.Place At, long Size, long Had)? found = null; string wrong = null; try { found = TakeOver.Pick(k, folder); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { wrong = e.Message; }
                win.Dispatcher.BeginInvoke(new Action(() => { if (found is { } f) UsePicked(k, f.At, f.Size, f.Had, then); else { Box(wrong ?? $"No shaders for {its} are in\n\n{folder}\n\nPick the folder of the other copy of the build, or the folder named \"cache\" it keeps its shaders in.", "Shaders from another folder", owner: owner); if (then != null) AskShaders(k, then, owner); } }));
            });
        }
        void UsePicked(KnownBuild k, ShaderPlaces.Place at, long size, long had, Action then)
        {
            string its = U.PrettyFull(k.Name);
            // (asked for by the question already: not a second time)
            if (then == null && !Box($"Copy {Bytes(size)} of shaders to {its}?\n\n{at.Dir}\n\n" + (had > 0 ? $"They replace the {Bytes(had)} it has in the Lab now. " : "") + "Nothing in that folder is changed. Shaders that don't fit this build are made as always.", "Shaders from another folder", "Copy")) return;
            if (taking != null || Runner.GameHold() != null || Runner.Current != null || warming != null || U.GameRunning() || !Runner.BeginCleanup("copying the shaders")) { Toast("Not now", "The Test Lab is busy. Try again in a moment.", Txt2C, null); return; }
            taking = k.Name; takingPct = 0; PlayMoreAgain(); Toast($"Copying {Bytes(size)} of shaders", $"{its} gets them from {at.Dir}" + (then != null ? ". It goes on by itself when they are there" : ""), Txt2C, null, 60);
            System.Threading.Tasks.Task.Run(() =>
            {
                string wrong; try { wrong = TakeOver.Use(k, at, part => { int now = (int)(part * 100); if (now > takingPct) { takingPct = now; win.Dispatcher.BeginInvoke(new Action(PlayMoreAgain)); } }); } finally { Runner.Cleaning = false; }
                win.Dispatcher.BeginInvoke(new Action(() =>
                {
                    taking = null; TakeAnew(); shaderAt.Remove(k.Name); PlayMoreAgain();
                    if (wrong != null) Toast($"Nothing was copied to {its}", wrong, BadC, null, 60); else if (then != null) then(); else Toast($"{its} has the shaders", "Press Warm up to make the ones that are missing", GoodC, null, 10);
                }));
            });
        }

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
                    taking = null; TakeAnew(); shaderAt.Remove(k.Name); PlayMoreAgain(); if (U.GameRunning()) return;
                    try { StartPlay(k, mode); SafeRefresh(); } catch (Exception e) { Msg($"Could not start {k.Name}: {e.Message}", "Play"); }
                }));
            });
            return true;
        }

        // Copied shaders and a warm-up that failed: most likely it has nothing to do with them, but the person can rule it out.
        void CopiedAndFailed(KnownBuild k)
        {
            if (TakeOver.Of(k.Name) is not { State: "copied" } from) return;
            Toast("Try it without the copied shaders?", $"Some of its shaders came from {U.PrettyFull(from.From)}. Click to delete them and let it make its own", WarnC, () =>
            { if (Box($"Delete the shaders of {U.PrettyFull(k.Name)}, which came from {U.PrettyFull(from.From)}?\n\nIt then makes all of them itself. {U.PrettyFull(from.From)} keeps its own.", "Copied shaders", "Delete", true)) ClearShaders(k.Name, CacheOf(k)); }, 60);
        }

        // Called on every refresh: a version that took something over has worked once its shaders were made, a test was finished or it was played for 5 minutes.
        void TakenOverTick()
        {
            if (Runner.Current != null || taking != null || !ListsIn) return;
            foreach (var name in TakeOver.Open())
            {
                if (TakeOver.Of(name) is not { State: "copied" } t || FindBuild(name) is not { } k || !Worked(k, t.When)) continue;
                TakeOver.Told(name, t.From, "worked"); PlayMoreAgain(); if (OldOf(k) is not { } old) continue;
                Toast($"{U.PrettyFull(name)} works", $"Do you still need {U.PrettyFull(old.Name)}? Click to remove it", GoodC, () => RemoveOld(k), 60);
            }
        }
        bool Worked(KnownBuild k, DateTime since) => DateTime.TryParse(Lab.Get("ShaderWarm:" + k.Name, ""), out var warm) && warm > since || (runs ?? new List<Row>()).Any(r => r.Fps > 0 && r.Started > since && k.Is(r.Build)) || Sessions().Any(s => s.Start > since && s.Ok && s.Secs >= 300 && k.Is(s.Build));
        // The version a build took over from, while that one is still shown and the person was not asked about it.
        KnownBuild OldOf(KnownBuild k) => TakeOver.Of(k.Name) is { State: "worked" } t && (allBuilds ?? new List<KnownBuild>()).FirstOrDefault(b => string.Equals(b.Name, t.From, StringComparison.OrdinalIgnoreCase)) is { } old && !IsHidden(old.Name, old) ? old : null;

        // By the same question and the same rules as "Delete build" (DeleteBuild); then its shaders, which that leaves.
        void RemoveOld(KnownBuild k)
        {
            if (OldOf(k) is not { } old) return; string dir = BuildFolder(old), cache = CacheOf(old);
            var known = (allBuilds ?? new List<KnownBuild>()).Append(new KnownBuild { Settings = U.Lines(PlaySets.FileOf(old.Name)).ToArray() }).ToList();   // (where saves may be, also once the build and its Play settings are gone)
            if (Runner.Current != null || warming != null || U.GameRunning()) { Msg("Wait until the test, the warm-up or the game going on is over.", "Remove a version"); return; }
            TakeOver.Told(k.Name, old.Name, "done"); PlayMoreAgain();   // (asked once; "Delete build" stays in the build's menu)
            DeleteBuild(old.Name, old, new[] { "X", "S" }.SelectMany(s => boards[s]).Where(r => r.Build == old.Name && !r.Archived).Select(r => Tuple.Create(r.Mode, r.Key)).Distinct().ToList());
            if (dir != null && Directory.Exists(dir) && !HiddenBuild.Has(HiddenBuild.All(), old.Name)) return;   // (kept)
            if (OtherLab.Borrowed(Lab.Cache)) return;
            long size = TakeOver.ShadersIn(cache); if (size > 0 && Box($"Delete the shaders of {U.PrettyFull(old.Name)} too ({Bytes(size)})?\n\n{U.PrettyFull(k.Name)} has its own copy. If you add {U.PrettyFull(old.Name)} again, it has to make them anew.", "Remove a version", "Delete", true, no: "Keep them")) ClearShaders(old.Name, cache, known);
        }

        // The button on a build's Play page for whichever of the two is open; null: neither.
        Button VersionTool(KnownBuild k)
        {
            if (taking == k.Name) return Tool($"Copying shaders {takingPct}%", "\uE8C8", null, "From the other version of this build. Tests and games wait until it is done");
            if (OldOf(k) is { } old) return Tool($"Remove {U.PrettyFull(old.Name)}", "\uE711", () => RemoveOld(k), $"This version works, so {U.PrettyFull(old.Name)} may go. You are asked first");
            TakeOfferLater(k); return !(shaderSize.TryGetValue(k.Name, out var has) && has >= TakeOver.Some) && takeOffers.TryGetValue(k.Name, out var o) && o != null && (o.Shaders > 0 || o.NoRoom != null) ? Tool($"Copy from {U.PrettyFull(o.From.Name)}", "\uE8C8", () => TakeOverAsk(k), o.Any ? $"Give this version a copy of {o.What(Bytes)}" : "There is not enough room for its shaders") : null;
        }
    }
}
