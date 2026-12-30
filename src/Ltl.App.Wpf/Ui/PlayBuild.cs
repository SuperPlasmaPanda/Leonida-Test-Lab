// What the Play page can do with one build beside playing it: its changelog, and what its own launcher offers
// (controls, the NVIDIA fix, zipped logs).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Ltl
{
    public partial class MainUi
    {
        // ---------------- changelog: a notes file shipped with the build ----------------
        static string Changelog(KnownBuild k)
        {
            try
            {
                foreach (var d in new[] { k.Dir, Data.TreeOf(k.Dir), Path.GetDirectoryName(k.Exe) }.Where(x => !string.IsNullOrEmpty(x) && Directory.Exists(x)).Distinct())
                    foreach (var f in Directory.GetFiles(d)) if (Regex.IsMatch(Path.GetFileName(f), @"^(changelog|changes|release[-_ ]?notes|patch[-_ ]?notes|whats[-_ ]?new)(\.(md|txt))?$", RegexOptions.IgnoreCase)) return f;
            }
            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            return null;
        }

        // ---------------- what the build's own launcher offers, found in its program (DESIGN.md: "GTA build launchers") ----------------
        void SetOverride(string build, string key, string value)
        {
            try
            {
                var f = PlaySetFile(build);
                // (no file of its own yet: it starts from what it inherits from its older version, which writing one would end)
                var start = File.Exists(f) ? U.Lines(f).ToList() : MainUi.PlayOverrides(build).Select(kv => kv.Key + "=" + kv.Value).ToList();
                var lines = start.Where(l => l.Trim() != "" && !l.Trim().StartsWith("#") && !l.Trim().StartsWith(key + "=", StringComparison.OrdinalIgnoreCase)).ToList();
                if (value != null) lines.Add(key + "=" + value);
                WritePlaySets(build, lines);
                setsFor = null; playMoreSig = null; ShowBest();
            }
            catch (Exception e) { Msg("Could not save: " + e.Message, "Play settings"); }
        }
        static string Family(string exe) => ExeWords.Has(exe, "DARNER_ASPECT") ? "darner" : ExeWords.Has(exe, "LARP_") ? "larp" : ExeWords.Has(exe, "VICTORY_") ? "victory" : "";
        void BuildHelpers(KnownBuild k)
        {
            var exe = k.Exe; var fam = Family(exe);
            // (what the game gets: the player's pick, else the build's own launcher's; a pick that is the build's own is not kept)
            string own(string key) => U.Key(k.Settings, key); string now(string key) => PlayOverrides(k.Name).TryGetValue(key, out var v) ? v : own(key) ?? "";
            void pick(string key, string value, string none) => SetOverride(k.Name, key, value == (own(key) ?? none) ? null : value);
            // NVIDIA shader heap fix for the 0x887A0005 (-2005270523) device-lost crash, after asking: the Test Lab's helper
            // writes the build's setting into the driver's profile (NvHeap.cs); the build's program is never run as administrator
            bool nv = Os.Name == "Windows" && GpuIsNvidia() && NvKind(exe, () => win.Dispatcher.BeginInvoke(new Action(() => { playMoreSig = null; FillPlayMore(FindBuild(playPick), playPick); }))) != NvHeapSetting.Kind.None;
            var keys = Controls(exe, fam);
            var hb = Tool("Helpers", "\uE90F", null, "What this build's own program offers: crash fixes, start-up choices, its keys in game");
            hb.Click += (s, e) =>
            {
                var m = new ContextMenu { PlacementTarget = hb, Placement = PlacementMode.Bottom };
                Action<string, Action, bool, string> add = (h, a, on, tip) => { var i = new MenuItem { Header = h, IsEnabled = on, ToolTip = tip }; i.Click += (s2, e2) => a(); m.Items.Add(i); };
                if (nv)
                {
                    add("Fix NVIDIA crash (shader heap)…", () => NvFix(k, false), true, "For the \"device lost\" crash (0x887A0005 / -2005270523): raises the NVIDIA driver's shader heap for this game. Re-apply after a driver update");
                    add("Undo the NVIDIA fix…", () => NvFix(k, true), true, "Puts the driver's setting back to its default");
                    m.Items.Add(new Separator());
                }
                string dred = fam == "darner" ? "DARNER_D3D12_DRED" : "LARP_D3D12_DRED";
                if (ExeWords.Has(exe, dred)) { var on = now(dred) == "1"; var i = new MenuItem { Header = "Crash breadcrumbs (DRED)", IsCheckable = true, IsChecked = on, ToolTip = "When the card crashes, the log says what it was drawing. A little slower: for chasing a crash, then turn it off" }; i.Click += (s2, e2) => pick(dred, on ? "0" : "1", "0"); m.Items.Add(i); }
                if (ExeWords.Has(exe, "LARP_KEEP_GRAPHICS_PIPELINES")) { var on = now("LARP_KEEP_GRAPHICS_PIPELINES") == "1"; var i = new MenuItem { Header = "Keep graphics pipelines", IsCheckable = true, IsChecked = on, ToolTip = "LARP_KEEP_GRAPHICS_PIPELINES=1: pipelines stay made for the whole session (fewer repeat stutters, more memory)" }; i.Click += (s2, e2) => pick("LARP_KEEP_GRAPHICS_PIPELINES", on ? "0" : "1", "0"); m.Items.Add(i); }
                if (ExeWords.Has(exe, "zip-logs")) add("Logs for a bug report (zip)", () => ZipLogs(k), Runner.Current == null, "The build's own zip-logs: its logs in one zip, for its makers");
                // what is made before the game starts (larp family: LARP_WARM), a choice of three
                if (ExeWords.Has(exe, "LARP_WARM"))
                {
                    if (m.Items.Count > 0) m.Items.Add(new Separator());
                    var cur = now("LARP_WARM") is { Length: > 0 } w0 ? w0 : "off";
                    m.Items.Add(new MenuItem { Header = new TextBlock { Text = "BEFORE THE GAME STARTS", FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = Brush(Txt3C) }, IsHitTestVisible = false, Cursor = Cursors.Arrow });
                    foreach (var o in new[] { Tuple.Create("off", "Make nothing (default)", "The game makes pipelines as it needs them"), Tuple.Create("used", "Make the pipelines used before", "A short wait at start, fewer stutters"), Tuple.Create("all", "Make every pipeline", "The longest wait, the fewest stutters") })
                    { var v = o.Item1; var i = new MenuItem { Header = o.Item2, ToolTip = o.Item3 + " (LARP_WARM=" + v + ")", IsCheckable = true, IsChecked = v == cur }; i.Click += (s2, e2) => pick("LARP_WARM", v, "off"); m.Items.Add(i); }
                }
                // the keys in game: a quiet list, not greyed-out menu items
                if (keys != "")
                {
                    if (m.Items.Count > 0) m.Items.Add(new Separator());
                    var kp = new StackPanel { Margin = new Thickness(8, 2, 8, 4) };
                    kp.Children.Add(new TextBlock { Text = "KEYS IN GAME", FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = Brush(Txt3C), Margin = new Thickness(0, 0, 0, 6) });
                    foreach (var l in keys.Split('\n'))
                    {
                        var km = Regex.Match(l, @"^(\S+)\s+(.*)$"); if (!km.Success) continue;
                        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
                        row.Children.Add(new Border { Background = Brush("#2E2839"), BorderBrush = Brush("#3A3346"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 1, 6, 1), MinWidth = 34, Child = new TextBlock { Text = km.Groups[1].Value, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = Brush(TxtC), HorizontalAlignment = HorizontalAlignment.Center } });
                        row.Children.Add(new TextBlock { Text = km.Groups[2].Value, FontSize = 12.5, Foreground = Brush(Txt2C), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
                        kp.Children.Add(row);
                    }
                    m.Items.Add(new MenuItem { Header = kp, IsHitTestVisible = false, Cursor = Cursors.Arrow, Padding = new Thickness(0) });
                }
                if (m.Items.Count == 0) m.Items.Add(new MenuItem { Header = "Nothing extra found in this build's program", IsEnabled = false });
                Shell.OpenMenu(m);
            };
            playTools.Children.Add(hb);
        }
        static bool GpuIsNvidia() { CurrentDriver(); return driverMaker == "nvidia"; }   // (the card games draw on, not any card of the PC)
        static string Controls(string exe, string fam)
        {
            var l = new List<string>();
            if (fam == "darner") { l.Add("F1  settings menu (aspect ratio, shader heap, preload)"); l.Add("F2  what limits fps"); }
            else if (fam == "victory") { l.Add("F1  settings menu"); l.Add("F3  stats panel"); }
            else if (fam == "larp") { l.Add("F10  settings"); l.Add("F9  performance panel"); if (ExeWords.Has(exe, "first_person") || ExeWords.Has(exe, "LARP_FIRST_PERSON")) l.Add("F7  first person"); if (ExeWords.Has(exe, "LARP_VEHICLE_CAMERA")) l.Add("F8  vehicle camera"); }
            return string.Join("\n", l);
        }
        // Which NVIDIA fix a build's program has. The whole program (a few hundred MB) is searched for it, so once per program and,
        // with later, on a worker: None for now, and later() when it is known.
        static readonly Dictionary<string, NvHeapSetting.Kind?> nvKinds = new Dictionary<string, NvHeapSetting.Kind?>();
        static NvHeapSetting.Kind NvKind(string exe, Action later = null)
        {
            try
            {
                var key = exe + "|" + File.GetLastWriteTimeUtc(exe).Ticks;
                lock (nvKinds) { if (nvKinds.TryGetValue(key, out var known) && (known != null || later != null)) return known ?? NvHeapSetting.Kind.None; nvKinds[key] = null; }   // (null: being read)
                NvHeapSetting.Kind read() { NvHeapSetting.Kind kind; try { kind = NvHeapSetting.KindFor(exe); } catch { kind = NvHeapSetting.Kind.None; } lock (nvKinds) nvKinds[key] = kind; return kind; }
                if (later == null) return read();
                System.Threading.ThreadPool.QueueUserWorkItem(_ => { if (read() != NvHeapSetting.Kind.None) later(); });
            }
            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            return NvHeapSetting.Kind.None;
        }
        void NvFix(KnownBuild k, bool undo)
        {
            var name = U.Pretty(k.Name)[0]; var file = Path.GetFileName(k.Exe);
            var size = NvKind(k.Exe) == NvHeapSetting.Kind.Bit ? "the larger size this build asks for" : "2048 MB";
            if (!Box(undo ? $"Put the NVIDIA driver's shader heap for {name} back to its default?\n\nThe Test Lab takes {file} out of the driver profile a build made for it. The driver goes by the program's name, so this is for every build whose program is {file}."
                : $"Raise the NVIDIA driver's shader heap for {name} to {size}?\n\nThis is the build's own fix for the \"device lost\" crash (0x887A0005 / -2005270523). It changes one setting in the NVIDIA driver's profile for the game (setting 0x001ABC0F), nothing else. The Test Lab writes it itself; the build's program is not run. The driver goes by the program's name, so it is for every build whose program is {file}.\nA driver update can reset it: apply it again after one.", "NVIDIA fix", undo ? "Undo" : "Apply")) return;
            var exe = k.Exe;
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                string res;
                try { res = Os.Helper.Ensure() ? Os.Helper.Request(undo ? "nvprofile-remove" : "nvprofile", new[] { exe }, 20000) : "error: the Test Lab's helper did not start"; }
                catch (Exception e) { res = "error: " + e.Message; }
                bool ok = res.StartsWith("ok", StringComparison.OrdinalIgnoreCase);
                win.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (ok) Lab.Set("NvFix:" + k.Name, undo ? "" : (CurrentDriver() ?? "") + "|" + DateTime.Now.ToString("s"));
                    Toast(ok ? (undo ? "NVIDIA fix undone" : "NVIDIA fix applied") : "NVIDIA fix not done", ok ? name + (undo ? "" : ": re-apply after a driver update") : res, ok ? GoodC : res.StartsWith("skip") ? WarnC : BadC, null);
                }));
            });
        }
        void ZipLogs(KnownBuild k)
        {
            var log = Lab.R(System.IO.Path.Combine("play", k.Name + "-zip-logs.log")); Directory.CreateDirectory(Path.GetDirectoryName(log));
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                int id; try { id = Os.Processes.Start(k.Exe, "zip-logs", Path.GetDirectoryName(k.Exe), log, log + ".err", GameStart.Of(k, StartFor.Play).Block(), own: true); Os.Processes.WatchExit(id); }   // (Play's own environment: some builds keep their logs in a folder it names)
                catch (Exception e) { win.Dispatcher.BeginInvoke(new Action(() => Toast("Logs not zipped", e.Message, WarnC, null))); return; }   // (a worker's error would close the Test Lab)
                var t0 = DateTime.Now;
                while (Os.Processes.Alive(id) && (DateTime.Now - t0).TotalSeconds < 120) System.Threading.Thread.Sleep(500);
                bool busy = Os.Processes.Alive(id); int? code = busy ? null : Os.Processes.ExitCode(id); bool bad = busy || (code ?? 0) != 0;
                win.Dispatcher.BeginInvoke(new Action(() => Toast((busy ? "Still zipping the logs: " : bad ? "Logs not zipped: " : "Logs zipped: ") + U.Pretty(k.Name)[0], bad ? "Click to see what it says" : "Click to see where", bad ? WarnC : GoodC, () => ShowLabText("zip-logs", () => U.Read(log) + "\r\n" + U.Read(log + ".err")))));
            });
        }
    }
}
