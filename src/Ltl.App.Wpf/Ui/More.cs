// What helps when optimizing: is a gap real or noise, the fair A/B test (A and B again in turns),
// "Benchmark again", the check for busy background programs, notes, the settings that differ, and the
// numbers as text.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace Ltl
{
    public partial class MainUi
    {
        // Assess the repeated runs only after verifying they are comparable.
        string Verdict(BoardRow a, BoardRow b, out bool real) => Setups.VerdictOf(a, b, out real);
        // A question with a line to type in: the text, or null when cancelled.
        string Ask(string text, string title, string initial, string yes, Window owner = null)
        {
            var body = "<TextBlock x:Name=\"Text\" TextWrapping=\"Wrap\" FontSize=\"13\" Foreground=\"#D9CFE3\"/><TextBox x:Name=\"In\" Margin=\"0,12,0,0\" MaxLength=\"120\"/><StackPanel Orientation=\"Horizontal\" HorizontalAlignment=\"Right\" Margin=\"0,20,0,0\">"
                + "<Button x:Name=\"No\" Content=\"Cancel\" Style=\"{StaticResource Btn}\" Margin=\"0,0,8,0\"/>"
                + $"<Button x:Name=\"Yes\" Content=\"{SecurityElement.Escape(yes)}\" Style=\"{{StaticResource Btn}}\" Background=\"#FFA45C\" Foreground=\"#120F18\" FontWeight=\"SemiBold\" MinWidth=\"72\"/></StackPanel>";
            var d = (Window)XamlReader.Parse(Res("Dialog.xaml").Replace("{TITLE}", SecurityElement.Escape(title)).Replace("Width=\"640\"", "Width=\"520\"").Replace("{BODY}", body));
            if (owner != null && owner.IsVisible) d.Owner = owner;
            else if (win != null && win.IsVisible) d.Owner = win;
            else d.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ((TextBlock)d.FindName("Text")).Text = text; var box = (TextBox)d.FindName("In"); box.Text = initial ?? ""; string result = null;
            ((Button)d.FindName("DlgClose")).Click += (s, e) => d.Close();
            ((Button)d.FindName("No")).Click += (s, e) => d.Close();
            ((Button)d.FindName("Yes")).Click += (s, e) => { result = box.Text; d.Close(); };
            d.KeyDown += (s, e) => { if (e.Key == Key.Escape) d.Close(); else if (e.Key == Key.Enter) { result = box.Text; d.Close(); } };
            d.ContentRendered += (s, e) => { box.Focus(); box.SelectAll(); };
            d.ShowDialog(); return result;
        }

        // Before a benchmark is queued: programs busy in the background spoil the numbers. True: go on.
        // (the half-second processor sample is taken in the background; the window stays free meanwhile)
        bool busyChecking;
        void BusyThen(Action go)
        {
            if (Runner.Current != null || U.GameRunning() || Lab.Get("BusyCheck", "1") == "0") { go(); return; }
            if (busyChecking) { Toast("One moment", "Still looking at what else runs on this PC. Press it again when that is done.", WarnC, null); return; } busyChecking = true;
            System.Threading.Tasks.Task.Run(() =>
            {
                List<string> busy; try { busy = Busy.List(); } catch { busy = new List<string>(); }
                win.Dispatcher.BeginInvoke(new Action(() => { busyChecking = false; if (busy.Count == 0 || Box("Busy in the background right now:\n\n" + string.Join("\n", busy.Take(6)) + "\n\nThe numbers can come out lower or jumpier than they should. Close these first, or queue anyway.", "Before the benchmark", "Queue anyway")) go(); }));
            });
        }

        public static bool CanAgain(BoardRow r) { string p; return r != null && Setups.AgainLines(r, Setups.NextRun(r), "", out p) != null; }
        void BenchAgain(BoardRow r)
        {
            var lines = Setups.AgainLines(r, Setups.NextRun(r), $"Benchmark of {r.Build} again ({r.Key})", out var problem);
            if (lines == null) { Box(problem, "Benchmark again"); return; }
            lines.Add(LockedTest.FromWindow); if (Runner.CheckBenchmark(lines).Older is string older && !Box(older, "Benchmark again", "Test anyway")) return;
            BusyThen(() => { Data.Enqueue($"t{DateTime.Now:yyyyMMddHHmmssfff}-01.txt", lines); SafeRefresh(); EnsureRunner(false); });
        }

        // queued: what follows once its runs are in the queue.
        void AbTest(Action queued = null)
        {
            var a = cmp[0]; var b = cmp[1]; if (a == null || b == null) return;
            int rounds = Lab.GetInt("AbRounds", 3, 2, 5);
            var unlike = RunTools.Mismatch(a.Tools, b.Tools);
            double minutes = rounds * new[] { a, b }.Sum(r => Setups.AgainLines(r, 1, "", out _) is { } l ? SpinLength.MinutesOf(l) : 6);
            if (!Box((unlike != null ? $"A and B are on different leaderboards: {unlike}. Each is run again with its own tools, so the answer compares unlike runs.\n\n" : "") + $"A ({a.Key}) and B ({b.Key}) are run again in turns: A, B, B, A, and so on, {rounds} times each.\n\n{rounds * 2} runs, about {Math.Round(minutes)} minutes. Taking turns is what makes it fair: heat and background work hit both the same. The new runs join each setup, and Compare then says from these runs " + (rounds < 3 ? "and the older ones " : "") + "whether the gap is real or noise." + (Os.Helper.Running() ? "" : "\n\n" + AdminNote), "Fair A/B test", "Start")) return;
            BusyThen(() => { if (Setups.QueueAb(a, b, rounds, out var problem) == null) { Box(problem, "Fair A/B test"); return; } queued?.Invoke(); SafeRefresh(); EnsureRunner(false); });
        }

        // The numbers as text, for Discord or a GitHub post. (Every frame of every run is read for it: off the window's thread)
        void CopyText()
        {
            var a = cmp[0]; var b = cmp[1]; if (a == null || b == null) return;
            System.Threading.Tasks.Task.Run(() =>
            {
                string text = null, problem = null; try { text = CompareExport.ChatText(a, b); } catch (Exception ex) { Diagnostics.Log("comparison as text", ex, a.Key + " " + b.Key); problem = ex.Message; }
                win.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (text != null) try { Clipboard.SetText(text); } catch (Exception ex) { problem = ex.Message; }
                    if (problem == null) Toast("Copied", "The comparison as text, ready to paste into a chat or a GitHub post", GoodC, null);
                    else Box("Could not copy: " + problem, "Copy as text");
                }));
            });
        }

        // So an AI program finds the Test Lab by itself: at each start the Test Lab writes where it is into
        // its own folder. ".mcp.json" (Claude Code), ".cursor\mcp.json" (Cursor) and ".vscode\mcp.json" (VS Code)
        // are read by those programs when they are opened in this folder, and AGENTS.md's examples get this
        // PC's path. Nothing outside the Test Lab's folder is touched.
        public static string AgentJson(bool vscode = false)
        {
            var exe = Words.LabProgram.Replace("\\", "\\\\");
            return vscode ? "{\n  \"servers\": {\n    \"leonida-test-lab\": {\n      \"type\": \"stdio\",\n      \"command\": \"" + exe + "\",\n      \"args\": [\"agent\", \"mcp\"]\n    }\n  }\n}\n"
                : "{\n  \"mcpServers\": {\n    \"leonida-test-lab\": {\n      \"command\": \"" + exe + "\",\n      \"args\": [\"agent\", \"mcp\"]\n    }\n  }\n}\n";
        }
        // The Lab's own entry put into such a file; the person's other servers stay. null: nothing to write (it is right already, or it
        // is no plain JSON, such as one with comments: left as it is).
        internal static string WithOwnServer(string had, string ours)
        {
            if (had == ours) return null; if (had.Trim() == "") return ours;
            try
            {
                // (a strict reader that keeps everything else as it is written, numbers too)
                if (JsonNode.Parse(had) is not JsonObject now) return null; var mine = JsonNode.Parse(ours).AsObject(); var key = mine.First().Key;
                if (now[key] is not JsonObject servers) now[key] = servers = new JsonObject();
                var name = "leonida-test-lab"; var entry = mine[key][name];
                if (JsonNode.DeepEquals(servers[name], entry)) return null;
                if (now.Count == 1 && servers.All(s => s.Key == name)) return ours;
                servers[name] = entry.DeepClone(); return now.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + "\n";
            }
            catch (Exception skipped) { Diagnostics.Skipped(skipped); return null; }
        }
        public static void WriteAgentFiles()
        {
            Action<string, string> put = (rel, text) =>
            {
                try { var f = Path.Combine(Lab.Root, rel); if (File.Exists(f)) { text = WithOwnServer(File.ReadAllText(f), text); if (text == null) return; } Directory.CreateDirectory(Path.GetDirectoryName(f)); if (File.Exists(f)) File.SetAttributes(f, FileAttributes.Normal); File.WriteAllText(f + ".new", text); File.Move(f + ".new", f, true); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            };
            string was = null; try { was = Json.S(Json.At(Json.At(Json.Parse(U.Read(Path.Combine(Lab.Root, ".mcp.json"))), "mcpServers"), "leonida-test-lab"), "command"); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }   // (where the Lab was when it last wrote these)
            put(".mcp.json", AgentJson()); put(".cursor/mcp.json", AgentJson()); put(".vscode/mcp.json", AgentJson(true));
            // (hidden, so the folder stays tidy: AI programs find them all the same)
            foreach (var h in new[] { ".mcp.json", ".cursor", ".vscode" }) { try { var hp = Path.Combine(Lab.Root, h); if (File.Exists(hp) || Directory.Exists(hp)) File.SetAttributes(hp, File.GetAttributes(hp) | FileAttributes.Hidden); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
            var md = Path.Combine(Lab.Root, "AGENTS.md"); if (!File.Exists(md)) return;
            var old = File.ReadAllText(md); string exe = Words.LabProgram;
            var now = Regex.Replace(old, @"[A-Za-z]:\\\\[^""\r\n]*?Leonida Test Lab\.exe", m => exe.Replace("\\", "\\\\"));
            now = Regex.Replace(now, @"[A-Za-z]:\\(?!\\)[^""\r\n]*?Leonida Test Lab\.exe", m => exe);
            if (Os.Name == "Linux" && !string.IsNullOrEmpty(was) && was != exe) now = now.Replace(was, exe);   // (a Linux path has no start and end of its own to find it by)
            now = Regex.Replace(now, @"Replace `[^`\r\n]*` with where the Test Lab is\.", "These lines have this PC's path already (the Test Lab writes it at each start). Opened in this folder, Claude Code, Cursor and VS Code find the Test Lab by themselves (.mcp.json).");
            if (now != old) File.WriteAllText(md, now);
        }

        // Updates: the newest release on the Test Lab's GitHub page (Settings.txt: UpdateRepo=owner/name)
        // against this version; a newer one opens its download page. Nothing is downloaded or replaced by itself.
        // The GitHub notes of every published release newer than this one, newest first, as "## Version x" sections
        // (each release's install lines, "Already on ..." and the zip's SHA-256, left out: the box has its own)
        public static string NotesSince()
        {
            var sb = new System.Text.StringBuilder();
            foreach (var r in Updates.Releases().Where(r => Updates.IsNewer(r.Version)))
            {
                var body = string.Join("\n", r.Notes.Replace("\r", "").Split('\n').Where(l => !l.StartsWith("Already on ") && !l.StartsWith("SHA-256 of the zip"))).Trim();
                sb.Append($"## Version {r.Number}\n\n{(body == "" ? "No notes." : body)}\n\n");
            }
            return sb.ToString().Trim();
        }
        // (asked beside the window: with a slow or no connection the answer can take a minute, and the window stood still)
        void CheckUpdate(Button b, Window owner)
        {
            string page = "https://github.com/" + Updates.Repo + "/releases", newer = null; Exception bad = null; b.IsEnabled = false;
            System.Threading.Tasks.Task.Run(() => { try { newer = Updates.NewerVersion(out page); } catch (Exception ex) { bad = ex; } })
                .ContinueWith(t => b.Dispatcher.BeginInvoke(new Action(() => { b.IsEnabled = true; UpdateAnswer(newer, page, bad, owner); })));
        }
        void UpdateAnswer(string newer, string page, Exception bad, Window owner)
        {
            if (bad == null)
            {
                if (newer == null) { Box($"This is the newest version ({Updates.Mine}).", "Updates", owner: owner); return; }
                if (!Box($"Version {newer} is out (this is {Updates.Mine}).\n\nUpdate now downloads it, checks it and restarts the Test Lab. Your builds, results and settings stay.", "Updates", "Update now", owner: owner)) return;
                if (owner != null && owner != win) owner.Close(); win.Dispatcher.BeginInvoke(new Action(() => UpdateLab()));   // (its steps show in a window of their own)
            }
            else
            {
                if (Box("Could not look for a newer version (" + bad.Message + ").\n\nOpen the Test Lab's GitHub page to look yourself?", "Updates", "Open the page", owner: owner)) U.Open(page, "");
            }
        }

        // The tools: each one's maker, licence, what it is for, how it is got, and whether it is on this PC. Open-source
        // ones come with the Test Lab or from their own release; the rest are got from their maker (Tools.cs).
        void ToolsDialog(Window owner = null)
        {
            var rows = string.Concat(Tools.All.Select((t, i) =>
                $"<Border Background=\"#1B1724\" CornerRadius=\"6\" Padding=\"12,6\" Margin=\"0,0,0,4\"><DockPanel>"
                + $"<Button x:Name=\"Get{i}\" DockPanel.Dock=\"Right\" Style=\"{{StaticResource Btn}}\" VerticalAlignment=\"Center\" Margin=\"10,0,0,0\"/>"
                + (RunTools.IsUsable(t.Id) ? $"<CheckBox x:Name=\"Use{i}\" DockPanel.Dock=\"Right\" Content=\"Use in every run\" VerticalAlignment=\"Center\" Margin=\"14,0,0,0\"/>" : $"<TextBlock DockPanel.Dock=\"Right\" Width=\"0\"/>")
                + $"<TextBlock x:Name=\"State{i}\" DockPanel.Dock=\"Right\" VerticalAlignment=\"Center\" Margin=\"10,0,0,0\"/>"
                + $"<StackPanel><TextBlock Text=\"{SecurityElement.Escape(t.Name)}\" Foreground=\"#EEE8F2\" FontWeight=\"SemiBold\"/>"
                + $"<TextBlock Text=\"{SecurityElement.Escape(char.ToUpper(t.What[0]) + t.What.Substring(1) + ".")}\" Foreground=\"#A39AB3\" TextWrapping=\"Wrap\" Margin=\"0,2,0,0\"/></StackPanel>"
                + "</DockPanel></Border>"));
            var body = "<StackPanel><TextBlock Text=\"The tools the Test Lab uses, or that open what it records. Get it downloads one straight from its maker and installs it.\" Foreground=\"#A39AB3\" TextWrapping=\"Wrap\"/>"
                + $"<TextBlock Text=\"{SecurityElement.Escape(RunTools.CostLine)}\" Foreground=\"#FFB36B\" TextWrapping=\"Wrap\" Margin=\"0,2,0,10\"/>"
                + rows + "<DockPanel Margin=\"0,14,0,0\"><Button x:Name=\"Done\" DockPanel.Dock=\"Right\" Content=\"Done\" Style=\"{StaticResource Btn}\" Background=\"#FFA45C\" Foreground=\"#120F18\" FontWeight=\"SemiBold\" MinWidth=\"72\"/><TextBlock/></DockPanel></StackPanel>";
            var d = (Window)XamlReader.Parse(Res("Dialog.xaml").Replace("{TITLE}", "Tools").Replace("Width=\"640\"", "Width=\"760\"").Replace("{BODY}", body));
            // (Opened from Settings: owned by Settings, the window that is enabled, so its buttons take clicks.)
            if (owner != null && owner.IsVisible) d.Owner = owner; else if (win != null && win.IsVisible) d.Owner = win; else d.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            for (int i = 0; i < Tools.All.Count; i++)
            {
                var t = Tools.All[i]; var st = (TextBlock)d.FindName("State" + i); var b = (Button)d.FindName("Get" + i);
                bool here = t.Here; st.Text = here ? "On this PC" : "Not on this PC"; st.Foreground = Brush(here ? "#4FD1C5" : "#A39AB3");
                // "Use in every run": the tools a run can use (PresentMon always: the leaderboards are its numbers).
                var use = d.FindName("Use" + i) as CheckBox;
                Action showUse = () =>
                {
                    if (use == null) return; bool h = t.Here || RunTools.ReadsItself(t.Id);
                    bool ok = RunTools.Offered(t.Id);   // (AMD's profiler: only with an AMD card)
                    use.IsChecked = RunTools.On(t.Id); use.IsEnabled = !RunTools.IsTimer(t.Id) && ((h && ok) || RunTools.On(t.Id));   // (on but gone from this PC: it can still be turned off)
                    use.ToolTip = (RunTools.IsTimer(t.Id) ? "" : !ok ? "Only for AMD cards: the card games draw on here is not AMD's. " : h ? "" : "Not on this PC: get it first. ") + char.ToUpper(RunTools.InRuns(t.Id)[0]) + RunTools.InRuns(t.Id).Substring(1) + ".";
                };
                if (use != null)
                {
                    ToolTipService.SetShowOnDisabled(use, true); showUse();
                    use.Click += (s, e) => { RunTools.Set(t.Id, use.IsChecked == true); if (RunTools.IsCapture(t.Id)) ShowBoard(RunTools.GlobalSet()); };
                }
                b.Content = !here && t.Installable ? "Get it" : "Source";
                b.Click += (s, e) =>
                {
                    if (t.Here || !t.Installable) { U.Open(t.Page); return; }
                    // Straight from the maker, on a thread of its own: the window stays usable, the row shows how it goes.
                    b.IsEnabled = false; st.Foreground = Brush("#D9CFE3");
                    Action<string> say = m => d.Dispatcher.BeginInvoke(new Action(() => st.Text = m));
                    new System.Threading.Thread(() =>
                    {
                        string res; bool page = false;
                        try { res = Tools.Install(t, say, out page); } catch (Exception ex) { res = "Not installed: " + ex.Message; page = true; }
                        d.Dispatcher.BeginInvoke(new Action(() =>
                        {
                            bool now = t.Here; st.Text = now ? "On this PC" : res; st.Foreground = Brush(now ? "#4FD1C5" : "#E8A14A");
                            b.IsEnabled = true; b.Content = now ? "Source" : "Get it";
                            if (page && !now) U.Open(t.Page);
                            // Installed: asked once whether to use it in every run (and the box follows the answer).
                            if (now) { OfferUse(t.Id, d); showUse(); }
                        }));
                    }) { IsBackground = true }.Start();
                };
            }
            ((Button)d.FindName("DlgClose")).Click += (s, e) => d.Close();
            ((Button)d.FindName("Done")).Click += (s, e) => d.Close();
            d.KeyDown += (s, e) => { if (e.Key == Key.Escape) d.Close(); };
            d.ShowDialog();
        }

        // After a tool is installed: "<name> is installed. Use it in every run?" with the honest cost; yes turns it on
        // (ToolOn.<id>=1) and the leaderboards switch to the board those runs go on.
        void OfferUse(string id, Window owner = null)
        {
            var t = Tools.Get(id); if (t == null || !RunTools.IsUsable(id) || RunTools.On(id) || !t.Here) return;
            if (!Box($"{t.Name} is installed. Use it in every run?\n\nEach run then gets {RunTools.InRuns(id)}.\n\n{RunTools.CostLine}\n\nYou can change this any time: Settings > Advanced.", "Use in every run?", "Use in every run", false, owner)) return;
            RunTools.Set(id, true); if (RunTools.IsCapture(id)) ShowBoard(RunTools.GlobalSet());
        }


        // The marks (Settings.xaml, Why) in a page, and what each does: its words come at once, and a click on it does not press the line it is in.
        static IEnumerable<TextBlock> Marks(DependencyObject o, Style why)
        {
            foreach (var c in LogicalTreeHelper.GetChildren(o).OfType<DependencyObject>()) { if (c is TextBlock t) { if (t.Style == why) yield return t; } else foreach (var x in Marks(c, why)) yield return x; }
        }
        static void Explains(TextBlock mark) { ToolTipService.SetInitialShowDelay(mark, 80); ToolTipService.SetShowOnDisabled(mark, true); mark.MouseLeftButtonDown += (s, e) => e.Handled = true; }

        // The cog: the Test Lab's own settings.
        // check: a self-check that gets the window in place of a person
        void SettingsDialog() => SettingsDialog(null);
        void SettingsDialog(Action<Window> check)
        {
            var body = Res("Settings.xaml").Replace("{FLASH}", Shell.FlashWords).Replace("{OS}", Os.Name).Replace("{COMPILER_FILES}", SecurityElement.Escape(Words.CompilerFiles)).Replace("{KEEP_FREE}", KeptDownloads.FreeGb.ToString()).Replace("{AWAY}", Away.Minutes.ToString());
            var d = (Window)XamlReader.Parse(Res("Dialog.xaml").Replace("{TITLE}", "Settings").Replace("Width=\"640\"", "Width=\"760\"").Replace("{BODY}", body));
            if (win != null && win.IsVisible) d.Owner = win; else d.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            foreach (var tab in ((Panel)d.FindName("Tabs")).Children.OfType<RadioButton>())
            {
                var page = (FrameworkElement)d.FindName((string)tab.Tag);
                tab.Checked += (s, e) => page.Visibility = Visibility.Visible; tab.Unchecked += (s, e) => page.Visibility = Visibility.Collapsed;
            }
            var why = (Style)d.FindResource("Why"); foreach (var mark in Marks((DependencyObject)d.FindName("Pages"), why)) Explains(mark);
            var intro = (CheckBox)d.FindName("Intro"); intro.IsChecked = StraightIn.On; var minPlay = (CheckBox)d.FindName("MinPlay"); minPlay.IsChecked = Lab.Get("MinPlay", "0") == "1"; var restPlay = (CheckBox)d.FindName("RestorePlay"); restPlay.IsChecked = Lab.Get("RestorePlay", "1") == "1";
            var overlaySeg = (Panel)d.FindName("OverlaySeg"); SegSet(overlaySeg, Array.IndexOf(new[] { "off", "small", "detailed" }, OverlayMode));
            var benchOverlaySeg = (Panel)d.FindName("BenchOverlaySeg"); SegSet(benchOverlaySeg, Array.IndexOf(new[] { "off", "small", "detailed" }, BenchOverlayMode));
            var overlayKey = (TextBox)d.FindName("OverlayKeyBox"); overlayKey.Text = OverlayKey.InUse();
            var overlayParts = (WrapPanel)d.FindName("OverlayParts"); var hidden = ("," + Lab.Get("OverlayHide", "") + ",");
            foreach (var p in OverlayParts.All) overlayParts.Children.Add(new CheckBox { Content = p[1], Tag = p[0], IsChecked = !hidden.Contains("," + p[0] + ","), Margin = new Thickness(0, 0, 16, 6) });
            var partsState = (TextBlock)d.FindName("PartsState"); var partsBtn = (Button)d.FindName("PartsBtn");
            Action countParts = () => { int on = overlayParts.Children.OfType<CheckBox>().Count(x => x.IsChecked == true), all = OverlayParts.All.Length; partsState.Text = on == all ? $"All {all} parts" : $"{on} of {all} parts"; };
            foreach (var box in overlayParts.Children.OfType<CheckBox>()) box.Click += (s, e) => countParts(); countParts();
            partsBtn.Click += (s, e) => { bool open = overlayParts.Visibility != Visibility.Visible; overlayParts.Visibility = open ? Visibility.Visible : Visibility.Collapsed; partsBtn.Content = open ? "Close" : "Choose…"; };
            var compBox = (CheckBox)d.FindName("Comp"); compBox.IsChecked = Lab.Get("Compile", "0") == "1";
            var rules = (CheckBox)d.FindName("Rules"); rules.IsChecked = BuildRules.On; rules.Click += (s, e) => BuildRules.Turn(rules.IsChecked == true);
            var keepDl = (CheckBox)d.FindName("KeepDl"); keepDl.IsChecked = KeptDownloads.On; keepDl.Click += (s, e) => Lab.Set("KeepDownloads", keepDl.IsChecked == true ? "1" : "0");
            ((TextBlock)d.FindName("KeptState")).Text = KeptDownloads.Status();
            ((Button)d.FindName("KeptOpen")).Click += (s, e) => { Directory.CreateDirectory(KeptDownloads.Folder); Os.Desktop.OpenFolder(KeptDownloads.Folder); };
            ((Button)d.FindName("Upd")).Click += (s, e) => CheckUpdate((Button)s, d);
            // The Benchmark page: starts small (NewStart=1), full, or advanced. (advanced mode shows everything anyway, so NewStart stays as it was)
            var small = (RadioButton)d.FindName("StartSmall"); var full = (RadioButton)d.FindName("ShowAll"); var advMode = (RadioButton)d.FindName("AdvMode");
            (AdvancedMode ? advMode : Lab.Get("NewStart", "0") == "1" ? small : full).IsChecked = true;
            Action<bool, string> benchPage = (advanced, newStart) => { if (advanced != AdvancedMode) SetAdvanced(advanced); if (newStart != null) Lab.Set("NewStart", newStart); benchSig = null; SafeRefresh(); };
            small.Click += (s, e) => benchPage(false, "1"); full.Click += (s, e) => benchPage(false, "0"); advMode.Click += (s, e) => benchPage(true, null);
            var reports = (CheckBox)d.FindName("Reports"); reports.IsChecked = BugReport.On;
            var share = (CheckBox)d.FindName("Share"); share.IsChecked = Community.On;
            var statsBox = (CheckBox)d.FindName("StatsBox"); statsBox.IsChecked = Stats.On;
            if (Report.Preview) foreach (var box in new[] { share, statsBox }) { box.IsEnabled = false; box.ToolTip = "Off in a preview."; ToolTipService.SetShowOnDisabled(box, true); }
            statsBox.Click += (s, e) => { Lab.SetMany(new Dictionary<string, string> { ["ShareStats"] = statsBox.IsChecked == true ? "1" : "0", ["StatsAsked"] = "1" }); if (statsBox.IsChecked == true) System.Threading.Tasks.Task.Run(() => Stats.SendPending()); };
            share.Click += (s, e) => { Community.Answer(share.IsChecked == true); System.Threading.Tasks.Task.Run(() => { try { Community.FollowAnswer(); } catch (Exception ex) { Diagnostics.Log("the answer about sharing", ex); } }); };
            reports.Click += (s, e) =>
            {
                // (the first time, and once more for a yes from before 4.0: what a report holds, before anything is sent)
                if (reports.IsChecked == true && (Lab.Get("ReportsFull", "0") != "1" || Lab.Get("ReportsMore", "0") != "1"))
                {
                    if (!Box("A report holds the build and its version, the setting and what the game's log says about it, and your graphics card, driver, processor, memory and " + Os.Name + " version.\n\nA crash report also holds the crash record, the settings the game was started with and the last 60 lines of the game's log. It says how far the game got, its first errors, its last 30 seconds (memory, card, fps), what changed since it last worked, your free space and kind of drive, and which known overlays are open (such as Discord). Reports are public, on the Test Lab's GitHub page.\n\nNever your name or your PC's name, your folders, saves or pictures. \"See all\u2026\" there shows every one.", "Send bug reports", "Turn on", false, d)) { reports.IsChecked = false; return; }
                    Lab.SetMany(new Dictionary<string, string> { ["ReportsExplained"] = "1", ["ReportsFull"] = "1", ["ReportsFullAsked"] = "1", ["ReportsMore"] = "1", ["ReportsMoreAsked"] = "1" });
                }
                Lab.SetMany(new Dictionary<string, string> { ["SendBugReports"] = reports.IsChecked == true ? "1" : "0", ["ReportsAsked"] = "1" });   // (an answer in Settings counts: the first-start question is not asked)
                if (reports.IsChecked == true) System.Threading.Tasks.Task.Run(() => BugReport.SendPending());
            };
            ((Button)d.FindName("ReportsShow")).Click += (s, e) => d.Dispatcher.BeginInvoke(new Action(ReportsWindow));
            ((Button)d.FindName("ReportsWrite")).Click += (s, e) => d.Dispatcher.BeginInvoke(new Action(BugForm));
            int waits = Directory.Exists(BugReport.Outbox) ? Directory.GetFiles(BugReport.Outbox, "*.json").Length : 0;
            ((TextBlock)d.FindName("ReportsState")).Text = (waits > 0 ? $"{waits} waiting · " : "") + $"{BugReport.SentToday()} automatic sent today";
            // (After the click is over: a window opened inside the button's own click handler did not take mouse clicks.)
            // Tools in every run (ToolOn.<id>): saved at once, so the Tools window and agents' set_tool agree with it.
            var useTools = (Panel)d.FindName("UseTools"); var wprRow = (FrameworkElement)d.FindName("WprRow");
            // (WPR's own choice only while it is on. The recorder on Linux has one kind: threads, code and files together)
            Action showWpr = () => wprRow.Visibility = Os.Name != "Linux" && RunTools.On("wpr") ? Visibility.Visible : Visibility.Collapsed;
            Action fillTools = () =>
            {
                useTools.Children.Clear();
                foreach (var id in RunTools.Usable.Where(x => !RunTools.IsTimer(x) && (RunTools.Offered(x) || RunTools.On(x))))   // (the timer is always on: nothing to choose)
                {
                    var t = Tools.Get(id); bool h = t.Here || RunTools.ReadsItself(id);
                    var words = new StackPanel { Orientation = Orientation.Horizontal };
                    words.Children.Add(new TextBlock { Text = id == "nvidia-smi" ? "Read the graphics card in every run" : id == "wpr" ? $"Record every run with {(Os.Name == "Linux" ? "the Lab's recorder" : RunTools.Recorder)}" : $"Use {t.Name} in every run", Style = (Style)d.FindResource("Says") });
                    var mark = new TextBlock { Style = why, ToolTip = t.Name + ": " + RunTools.InRuns(id) + "." + (RunTools.IsCapture(id) ? " " + RunTools.CostLine : "") + (h ? "" : " Not on this PC: All tools > Get it.") }; words.Children.Add(mark); Explains(mark);
                    var cb = new CheckBox { Content = words, Tag = id, IsChecked = RunTools.On(id), IsEnabled = h || RunTools.On(id), Style = (Style)d.FindResource("SwitchLine"), MinHeight = 42 };
                    cb.Click += (s2, e2) => { RunTools.Set(id, cb.IsChecked == true); if (RunTools.IsCapture(id)) ShowBoard(RunTools.GlobalSet()); showWpr(); };
                    useTools.Children.Add(cb);
                }
                showWpr();
            };
            fillTools();
            // WPR's profiles (WprProfiles): what its trace records.
            var wprSeg = (StackPanel)d.FindName("WprSeg");
            foreach (var o in new[] { Tuple.Create("CPU + memory", "CPU,VirtualAllocation"), Tuple.Create("CPU", "CPU"), Tuple.Create("Memory", "VirtualAllocation"), Tuple.Create("GPU", "GPU"), Tuple.Create("Disk", "DiskIO,FileIO") })
            {
                var rb = new RadioButton { Content = o.Item1, GroupName = "WprSeg", IsChecked = RunTools.WprProfiles == o.Item2, ToolTip = "WPR profiles: " + o.Item2 };
                rb.Checked += (s2, e2) => Lab.Set("WprProfiles", o.Item2); wprSeg.Children.Add(rb);
            }
            ((Button)d.FindName("ToolsBtn")).Click += (s, e) => d.Dispatcher.BeginInvoke(new Action(() => { ToolsDialog(d); fillTools(); }));
            var game = (TextBlock)d.FindName("Game"); game.Text = Lab.GameDir;
            var runs = (Panel)d.FindName("Runs"); SegSet(runs, Lab.GetInt("DefaultRuns", 1, 1, 5) - 1);
            var rounds = (Panel)d.FindName("Rounds"); SegSet(rounds, Lab.GetInt("AbRounds", 3, 2, 5) - 2);
            var warm = (CheckBox)d.FindName("Warm"); warm.IsChecked = Lab.Get("WarmUp", "1") != "0";
            var busy = (CheckBox)d.FindName("Busy"); busy.IsChecked = Lab.Get("BusyCheck", "1") != "0";
            var flash = (CheckBox)d.FindName("Flash"); flash.IsChecked = Lab.Get("DoneFlash", "1") != "0"; var sound = (CheckBox)d.FindName("Sound"); sound.IsChecked = Lab.Get("DoneSound", "0") == "1";
            var away = (CheckBox)d.FindName("Away"); if (!Away.Offered) away.Visibility = Visibility.Collapsed; away.IsChecked = Away.On; away.Click += (s, e) => { Away.Turn(away.IsChecked == true); SafeRefresh(); };
            ((TextBlock)d.FindName("Ver")).Text = "Version " + Report.Version;
            ((Button)d.FindName("Change")).Click += (s, e) =>
            {
                var p = FolderPick.Ask(d, "Pick your GTA VI game folder (the one with game_scarlett_master.exe in it)", Lab.GameDir); if (p == null) return;
                if (!Lab.GameOk(p)) { try { p = Directory.GetDirectories(p).FirstOrDefault(Lab.GameOk) ?? p; } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
                if (!Lab.GameOk(p)) { Box("There is no game_scarlett_master.exe in that folder. Pick the folder that has it.", "Game folder"); return; }
                Lab.SetGameDir(p); game.Text = Lab.GameDir;
            };
            // (shown only when a PS5 build pack is on this PC: someone who runs VIctory forks never sees it)
            if (!Engine.All.Any(en => en.Ps5) && Lab.Ps5Dir == "") ((FrameworkElement)d.FindName("Ps5Row")).Visibility = Visibility.Collapsed;
            var gamePs5 = (TextBlock)d.FindName("GamePs5"); gamePs5.Text = Lab.Ps5Dir == "" ? "Not set" : Lab.Ps5Dir;
            ((Button)d.FindName("ChangePs5")).Click += (s, e) =>
            {
                var p = FolderPick.Ask(d, "Pick your PS5 GTA VI folder (the one with eboot.bin in it)", Lab.Ps5Dir == "" ? null : Lab.Ps5Dir); if (p == null) return;
                if (!Lab.Ps5Ok(p)) { try { p = Directory.GetDirectories(p).FirstOrDefault(Lab.Ps5Ok) ?? p; } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
                if (!Lab.Ps5Ok(p)) { Box("There is no eboot.bin in that folder. Pick the folder of your PS5 copy that has it (an unpacked dump, not a .pkg file).", "PS5 game folder"); return; }
                Lab.SetPs5Dir(p); gamePs5.Text = Lab.Ps5Dir;
            };
            ((Button)d.FindName("Folder")).Click += (s, e) => Os.Desktop.OpenFolder(Lab.Root);
            ((Button)d.FindName("Ai")).Click += (s, e) => { try { Clipboard.SetText(AgentJson()); ((Button)s).Content = "Copied"; } catch (Exception skipped) { Diagnostics.Skipped(skipped); } };
            Func<Dictionary<string, string>> chosen = () => new Dictionary<string, string>
                {
                    ["DefaultRuns"] = (SegIndex(runs) + 1).ToString(),
                    ["AbRounds"] = (SegIndex(rounds) + 2).ToString(),
                    ["WarmUp"] = warm.IsChecked == true ? "1" : "0",
                    ["BusyCheck"] = busy.IsChecked == true ? "1" : "0",
                    ["Compile"] = compBox.IsChecked == true ? "1" : "0",
                    [StraightIn.Setting] = intro.IsChecked == true ? "1" : "0",
                    ["MinPlay"] = minPlay.IsChecked == true ? "1" : "0",
                    ["RestorePlay"] = restPlay.IsChecked == true ? "1" : "0",
                    ["Overlay"] = new[] { "off", "small", "detailed" }[Math.Max(0, SegIndex(overlaySeg))],
                    ["BenchOverlay"] = new[] { "off", "small", "detailed" }[Math.Max(0, SegIndex(benchOverlaySeg))],
                    ["OverlayHide"] = string.Join(",", overlayParts.Children.OfType<CheckBox>().Where(x => x.IsChecked != true).Select(x => (string)x.Tag)),
                    ["OverlayKey"] = OverlayKey.Parse(overlayKey.Text, out _, out _) ? overlayKey.Text.Trim() : OverlayKey.InUse(),   // (one that can't be read: the key stays)
                    ["DoneFlash"] = flash.IsChecked == true ? "1" : "0",
                    ["DoneSound"] = sound.IsChecked == true ? "1" : "0"
                };
            // (each choice is saved as it is made, and only what was changed here: all of them were written at closing, so whatever an AI
            //  agent or another of the Lab's windows had set in the meantime was put back to what this window opened with)
            var saved = chosen();
            Action save = () =>
            {
                var now = chosen(); var changed = now.Where(x => saved[x.Key] != x.Value).ToDictionary(x => x.Key, x => x.Value); if (changed.Count == 0) return;
                Lab.SetMany(changed); saved = now;
            };
            d.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((s, e) => save()));
            ((Button)d.FindName("DlgClose")).Click += (s, e) => d.Close();
            d.KeyDown += (s, e) => { if (e.Key == Key.Escape) d.Close(); };
            d.Closing += (s, e) => save();
            if (check != null) { d.Show(); try { check(d); } finally { d.Close(); } return; }
            if (shareQuiet) { d.Show(); d.Close(); return; }
            d.ShowDialog(); TourIfWaiting();
        }
    }
}
