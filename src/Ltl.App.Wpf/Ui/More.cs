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
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace Ltl
{
    public partial class MainUi
    {
        bool cmpReal = true;

        // Assess the repeated runs only after verifying they are comparable.
        string Verdict(BoardRow a, BoardRow b, out bool real) { var t = Setups.VerdictOf(a, b, out real); cmpReal = real; return t; }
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
            if (busyChecking) return; busyChecking = true;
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
            BusyThen(() => { Data.Enqueue($"t{DateTime.Now:yyyyMMddHHmmssfff}-01.txt", lines); SafeRefresh(); EnsureRunner(false); });
        }

        void AbTest()
        {
            var a = cmp[0]; var b = cmp[1]; if (a == null || b == null) return;
            int rounds = Lab.GetInt("AbRounds", 3, 2, 5);
            var unlike = RunTools.Mismatch(a.Tools, b.Tools);
            if (!Box((unlike != null ? $"A and B are on different leaderboards: {unlike}. Each is run again with its own tools, so the answer compares unlike runs.\n\n" : "") + $"A ({a.Key}) and B ({b.Key}) are run again in turns: A, B, A, B, and so on, {rounds} times each.\n\n{rounds * 2} runs, about {rounds * 7} minutes. Taking turns is what makes it fair: heat and background work hit both the same. The new runs join each setup, and Compare then says whether the gap is real or noise." + (Os.Helper.Running() ? "" : "\n\n" + AdminNote), "Fair A/B test", "Start")) return;
            BusyThen(() => { if (Setups.QueueAb(a, b, rounds, out var problem) == null) { Box(problem, "Fair A/B test"); return; } SafeRefresh(); EnsureRunner(false); });
        }

        // The numbers as text, for Discord or a GitHub post.
        string CompareText()
        {
            var a = cmp[0]; var b = cmp[1]; if (a == null || b == null) return "";
            var rows = (E<ItemsControl>("CmpTable").ItemsSource as List<CmpRow>) ?? new List<CmpRow>();
            Func<BoardRow, string> who = r => $"{r.Key} (Series {r.Mode}, {r.Build}, {r.Runs} run{(r.Runs != 1 ? "s" : "")}{(string.IsNullOrEmpty(r.Note) ? "" : ", " + r.Note)})";
            var t = new StringBuilder();
            t.AppendLine("A: " + who(a)); t.AppendLine("B: " + who(b));
            bool real; t.AppendLine(Verdict(a, b, out real)); t.AppendLine("```");
            int w = Math.Max(14, rows.Count > 0 ? rows.Max(r => r.Name.Length) : 0);
            t.AppendLine("".PadRight(w) + "A".PadLeft(8) + "B".PadLeft(8) + "B vs A".PadLeft(9));
            foreach (var r in rows) t.AppendLine(r.Name.PadRight(w) + r.A.PadLeft(8) + r.B.PadLeft(8) + r.Diff.PadLeft(9));
            t.AppendLine("```"); t.Append("Leonida Test Lab " + Report.Version);
            return t.ToString();
        }
        void CopyText()
        {
            var t = CompareText(); if (t == "") return;
            try { Clipboard.SetText(t); Box("Copied: the numbers as text, ready to paste into Discord or a GitHub post.", "Copy as text"); }
            catch (Exception ex) { Box("Could not copy: " + ex.Message, "Copy as text"); }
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
        public static void WriteAgentFiles()
        {
            Action<string, string> put = (rel, text) =>
            {
                try { var f = Path.Combine(Lab.Root, rel); if (File.Exists(f) && File.ReadAllText(f) == text) return; Directory.CreateDirectory(Path.GetDirectoryName(f)); if (File.Exists(f)) File.SetAttributes(f, FileAttributes.Normal); File.WriteAllText(f, text); } catch { }
            };
            string was = null; try { was = Json.S(Json.At(Json.At(Json.Parse(U.Read(Path.Combine(Lab.Root, ".mcp.json"))), "mcpServers"), "leonida-test-lab"), "command"); } catch { }   // (where the Lab was when it last wrote these)
            put(".mcp.json", AgentJson()); put(".cursor/mcp.json", AgentJson()); put(".vscode/mcp.json", AgentJson(true));
            // (hidden, so the folder stays tidy: AI programs find them all the same)
            foreach (var h in new[] { ".mcp.json", ".cursor", ".vscode" }) { try { var hp = Path.Combine(Lab.Root, h); if (File.Exists(hp) || Directory.Exists(hp)) File.SetAttributes(hp, File.GetAttributes(hp) | FileAttributes.Hidden); } catch { } }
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
        public static string NotesSince(string mine)
        {
            Version.TryParse(mine, out var me); var sb = new System.Text.StringBuilder();
            foreach (var r in Updates.Releases().Where(r => me == null || r.Version > me))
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
                if (newer == null) { Box($"This is the newest version ({Report.Version}).", "Updates", owner: owner); return; }
                if (Box($"Version {newer} is out (this is {Report.Version}).\n\nIts download page opens in your browser. Unzip it over this folder: your builds, results and settings stay.", "Updates", "Open the download page", owner: owner)) U.Open(page, "");
            }
            else
            {
                if (Box("Could not look for a newer version (" + bad.Message + ").\n\nOpen the Test Lab's GitHub page to look yourself?", "Updates", "Open the page", owner: owner)) U.Open(page, "");
            }
        }

        // Asked once, the first time the window opens (Settings.txt: FirstRunAsked=1 afterwards): turn on advanced mode.
        // It downloads nothing: PresentMon comes with the Test Lab; Windows' own recorder and nvidia-smi (with NVIDIA's
        // driver) are already on the PC. Then the Tools window, where Windows Performance Analyzer and the like can be got from their makers.
        // Not now: the cog has the same choice later.
        // preview: shown as it is on a first start, for a picture (window request open first-run); its answer changes nothing.
        void FirstRunOffer(bool preview = false)
        {
            try
            {
                if (!preview)
                {
                    if (Lab.Get("FirstRunAsked", "0") == "1") return;
                    Lab.Set("FirstRunAsked", "1");
                    if (AdvancedMode) return;
                }
                var tools = Os.Name == "Linux" ? "Nothing is downloaded. The frame timer comes with the Test Lab, and nvidia-smi with NVIDIA's driver.\n\n"
                    : "Nothing is downloaded. PresentMon comes with the Test Lab; Windows Performance Recorder, and nvidia-smi with NVIDIA's driver, are already on Windows.\n\n"
                    + "Next, a list of the other tools that open what it records (Windows Performance Analyzer; Radeon GPU Profiler on an AMD card). They are not open source: \"Get it\" downloads each one straight from its maker, checks its signature and installs it, only if you want it.\n\n";
                var text = "Turn on advanced mode?\n\n"
                    + "Advanced mode adds the Analysis window: charts and breakdowns of every run (where each frame's time goes, the CPU, the graphics card, memory, stutters and their causes).\n\n"
                    + tools
                    + "You can change this later in Settings (the cog).";
                if (!Box(text, "Advanced mode", "Turn it on") || preview) return;
                Lab.Set("Advanced", "1");
                SafeRefresh();
                ToolsDialog();
            }
            catch (Exception e) { U.Log(Lab.R("window-errors.txt"), DateTime.Now.ToString("s") + " first-run offer: " + e.Message); }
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
            if (!Box($"{t.Name} is installed. Use it in every run?\n\nEach run then gets {RunTools.InRuns(id)}.\n\n{RunTools.CostLine}\n\nYou can change this any time: Settings > Tools in every run.", "Use in every run?", "Use in every run", false, owner)) return;
            RunTools.Set(id, true); if (RunTools.IsCapture(id)) ShowBoard(RunTools.GlobalSet());
        }


        // The cog: the Test Lab's own settings.
        void SettingsDialog()
        {
            Func<string, string, string> row = (title, hint) => $"<TextBlock Text=\"{title}\" Style=\"{{StaticResource Lbl}}\" Margin=\"0,16,0,0\"/><TextBlock Text=\"{SecurityElement.Escape(hint)}\" Foreground=\"#A39AB3\" TextWrapping=\"Wrap\" Margin=\"0,3,0,6\"/>";
            Func<string, int, string> combo = (n, from) => $"<Border Style=\"{{StaticResource SegBox}}\"><StackPanel x:Name=\"{n}\" Orientation=\"Horizontal\">" + string.Concat(Enumerable.Range(from, 6 - from).Select(i => $"<RadioButton GroupName=\"{n}\" Content=\"{i}\"/>")) + "</StackPanel></Border>";
            // (the choices scroll on a screen that is too low for them, so the buttons under them are always there)
            var body = $"<ScrollViewer VerticalScrollBarVisibility=\"Auto\" MaxHeight=\"{Math.Max(300, (int)SystemParameters.WorkArea.Height - 190)}\">" + "<Grid Margin=\"0,0,8,0\"><Grid.ColumnDefinitions><ColumnDefinition Width=\"*\"/><ColumnDefinition Width=\"32\"/><ColumnDefinition Width=\"*\"/></Grid.ColumnDefinitions><StackPanel><TextBlock Text=\"GAME FOLDER (XBOX SERIES FILES)\" Style=\"{StaticResource Lbl}\"/><DockPanel Margin=\"0,6,0,0\"><Button x:Name=\"Change\" DockPanel.Dock=\"Right\" Content=\"Change…\" Style=\"{StaticResource Btn}\" Margin=\"8,0,0,0\"/><TextBox x:Name=\"Game\" IsReadOnly=\"True\"/></DockPanel><TextBlock x:Name=\"Ps5Lbl\" Text=\"PS5 GAME FOLDER\" Style=\"{StaticResource Lbl}\" Margin=\"0,14,0,0\"/><DockPanel x:Name=\"Ps5Row\" Margin=\"0,6,0,0\"><Button x:Name=\"ChangePs5\" DockPanel.Dock=\"Right\" Content=\"Change…\" Style=\"{StaticResource Btn}\" Margin=\"8,0,0,0\"/><TextBox x:Name=\"GamePs5\" IsReadOnly=\"True\" ToolTip=\"For PS5 builds (Kyty, AnyPS5): the folder of your PS5 copy that has eboot.bin in it.\"/></DockPanel>"
                + row("BENCHMARK", "What the Benchmark window starts with.")
                + "<StackPanel Orientation=\"Horizontal\"><TextBlock Text=\"Runs\" Foreground=\"#EEE8F2\" VerticalAlignment=\"Center\" Margin=\"0,0,8,0\"/>" + combo("Runs", 1) + "<CheckBox x:Name=\"Warm\" Content=\"Warm-up run first (not counted)\" Margin=\"24,0,0,0\" VerticalAlignment=\"Center\"/></StackPanel>"
                + row("TIMED SECONDS", "How long each run is timed. Longer: steadier numbers, a longer wait; 20 s is the quick one; 44 s is two full turns of the spinning camera (one turn is 22 s and the frame rate differs by a third with the direction), so every run sees the same views. For new benchmarks only; compare runs timed the same length (What differs shows it as TIMED).")
                + "<Border Style=\"{StaticResource SegBox}\"><StackPanel x:Name=\"Timed\" Orientation=\"Horizontal\"><RadioButton GroupName=\"Timed\" Content=\"20 s\"/><RadioButton GroupName=\"Timed\" Content=\"44 s\"/><RadioButton GroupName=\"Timed\" Content=\"60 s\"/><RadioButton GroupName=\"Timed\" Content=\"90 s\"/></StackPanel></Border>"
                + row("FAIR A/B TEST", "How many times A and B are each run, in turns. More rounds: a surer answer, a longer wait (about 7 minutes per round).")
                + combo("Rounds", 2)
                + row("BEFORE A BENCHMARK", "Programs busy in the background make the numbers lower and jumpier.")
                + "<CheckBox x:Name=\"Busy\" Content=\"Warn me when other programs are busy\"/>"
                + row("WHEN THE TESTS ARE DONE", "When the last queued test has finished.")
                + "<StackPanel Orientation=\"Horizontal\"><CheckBox x:Name=\"Flash\" Content=\"" + Shell.FlashWords + "\"/><CheckBox x:Name=\"Sound\" Content=\"Play a sound\" Margin=\"24,0,0,0\"/></StackPanel>"
                + "</StackPanel><StackPanel Grid.Column=\"2\" Margin=\"0,-16,0,0\">"
                + row("COMPILING", "A build is compiled once, and again only when its source code changes; otherwise the game as built is used. Off: nothing is ever compiled unless you tick Compile when adding a build. On: for people changing the code. What compiling needs (" + Words.CompilerFiles + ", " + Words.CompilerSize + ") is downloaded once into Tools.")
                + "<CheckBox x:Name=\"Comp\" Content=\"Compile source code when it is new or was changed\"/>"
                + row("PLAYING", "For Play only (benchmarks always skip them). A build without its own switch for it gets Enter pressed for the first 40 seconds instead.")
                + "<CheckBox x:Name=\"Intro\" Content=\"Skip the intro videos\"/>" + "<CheckBox x:Name=\"MinPlay\" Content=\"Minimize the Test Lab while playing\" Margin=\"0,6,0,0\"/>" + "<CheckBox x:Name=\"RestorePlay\" Content=\"Bring it back when the game closes\" Margin=\"0,6,0,0\"/>"
                + row("OVERLAY", "Live readings in a box over the game's corner. In benchmarks it reads only what the run records anyway, so it does not change the result; the run is marked as having had it. In Play its key shows and hides it.")
                + "<TextBlock Text=\"Benchmarks\" Foreground=\"#A39AB3\" Margin=\"0,0,0,6\"/><Border Style=\"{StaticResource SegBox}\" HorizontalAlignment=\"Left\"><StackPanel x:Name=\"BenchOverlaySeg\" Orientation=\"Horizontal\"><RadioButton GroupName=\"BenchOverlaySeg\" Content=\"Off\"/><RadioButton GroupName=\"BenchOverlaySeg\" Content=\"Small\"/><RadioButton GroupName=\"BenchOverlaySeg\" Content=\"Detailed\"/></StackPanel></Border><TextBlock Text=\"Play, at the start\" Foreground=\"#A39AB3\" Margin=\"0,12,0,6\"/><Border Style=\"{StaticResource SegBox}\" HorizontalAlignment=\"Left\"><StackPanel x:Name=\"OverlaySeg\" Orientation=\"Horizontal\"><RadioButton GroupName=\"OverlaySeg\" Content=\"Off\"/><RadioButton GroupName=\"OverlaySeg\" Content=\"Small\"/><RadioButton GroupName=\"OverlaySeg\" Content=\"Detailed\"/></StackPanel></Border><StackPanel Orientation=\"Horizontal\" Margin=\"0,10,0,0\"><TextBlock Text=\"Key in Play\" Foreground=\"#A39AB3\" VerticalAlignment=\"Center\" Margin=\"0,0,10,0\"/><TextBox x:Name=\"OverlayKeyBox\" Width=\"110\" MaxLength=\"24\" ToolTip=\"~ (default), a letter, F1 to F24, or with Ctrl+, Shift+ or Alt+ in front\"/></StackPanel>"
                + "<TextBlock Text=\"Sections of the detailed overlay\" Foreground=\"#A39AB3\" Margin=\"0,12,0,6\"/><WrapPanel x:Name=\"OverlayParts\" MaxWidth=\"460\" HorizontalAlignment=\"Left\"/>"
                + row("MODE", "Simple: fps, picture and result. Advanced: adds the Analysis window (right-click a test) with charts and breakdowns of every run.")
                + "<CheckBox x:Name=\"AdvMode\" Content=\"Advanced mode\"/>"
                + row("BUG REPORTS", "When a setting doesn't apply, a game crashes or the Test Lab errs, a report goes to its public GitHub page so it gets fixed. For a crash it holds the end of the game's log. No names, folders, saves or pictures; at most 5 a day.")
                + "<CheckBox x:Name=\"Reports\" Content=\"Send bug reports automatically\"/>"
                + "<CheckBox x:Name=\"StatsBox\" Content=\"Share anonymous stats\" Margin=\"0,6,0,0\" ToolTip=\"Crashes by build and card, warm-up times, the settings you play with, how Play sessions end, stutter causes, video memory use and Lab steps that fail. No names, folders, log text, saves or pictures. What went out: Results\\Internal\\stats\\sent.jsonl\"/>"
                + "<StackPanel Orientation=\"Horizontal\" Margin=\"0,8,0,0\"><Button x:Name=\"ReportsWrite\" Content=\"Report a bug or request…\" Style=\"{StaticResource Btn}\" ToolTip=\"Write one in your own words (the bug button in the title bar does the same)\"/><Button x:Name=\"ReportsShow\" Content=\"See reports…\" Style=\"{StaticResource Btn}\" Margin=\"8,0,0,0\" ToolTip=\"Every report: waiting to be sent and sent\"/><TextBlock x:Name=\"ReportsState\" Foreground=\"#7E7590\" FontSize=\"11\" VerticalAlignment=\"Center\" Margin=\"12,0,0,0\"/></StackPanel>"
                + row("COMMUNITY BOARD", "Fair, uncapped benchmark runs (Run a test > Community test) go to the public community board, so people can see how builds run on their card. Only your PC's parts (graphics card, CPU, RAM, driver, " + Os.Name + " version), the build and the numbers. No names, folders, saves or pictures.")
                + "<CheckBox x:Name=\"Share\" Content=\"Share my benchmark results\"/>"
                + row("TOOLS IN EVERY RUN", "Used by every run unless a test says otherwise. " + RunTools.CostLine)
                + "<WrapPanel x:Name=\"UseTools\"/>"
                + "<StackPanel x:Name=\"WprRow\" Orientation=\"Horizontal\" Margin=\"0,8,0,0\"><TextBlock Text=\"WPR records\" Foreground=\"#EEE8F2\" VerticalAlignment=\"Center\" Margin=\"0,0,8,0\"/><Border Style=\"{StaticResource SegBox}\"><StackPanel x:Name=\"WprSeg\" Orientation=\"Horizontal\"/></Border></StackPanel>"

                + "<StackPanel Orientation=\"Horizontal\" Margin=\"0,16,0,0\"><Button x:Name=\"ToolsBtn\" Content=\"All tools…\" Style=\"{StaticResource Btn}\" Margin=\"8,0,0,0\" ToolTip=\"Every tool the Test Lab uses or works beside" + (Os.Name == "Linux" ? "" : " (Windows Performance Analyzer, Radeon GPU Profiler...)") + ": where each comes from and whether it is on this PC\"/></StackPanel>"
                + "</StackPanel></Grid></ScrollViewer>"
                + "<DockPanel Margin=\"0,22,0,0\"><Button x:Name=\"Done\" DockPanel.Dock=\"Right\" Content=\"Done\" Style=\"{StaticResource Btn}\" Background=\"#FFA45C\" Foreground=\"#120F18\" FontWeight=\"SemiBold\" MinWidth=\"72\"/><Button x:Name=\"Folder\" DockPanel.Dock=\"Left\" Content=\"Open the Test Lab's folder\" Style=\"{StaticResource Btn}\"/><Button x:Name=\"Upd\" DockPanel.Dock=\"Left\" Content=\"Check for updates\" Style=\"{StaticResource Btn}\" Margin=\"8,0,0,0\" ToolTip=\"Looks at the Test Lab's GitHub page for a newer version\"/><Button x:Name=\"Ai\" DockPanel.Dock=\"Left\" Content=\"Copy the AI setup\" Style=\"{StaticResource Btn}\" Margin=\"8,0,0,0\" ToolTip=\"For an AI program to use the Test Lab. Claude Code, Cursor and VS Code find it by themselves when opened in the Test Lab's folder; for any other, paste this into its MCP settings.\"/><TextBlock/></DockPanel><TextBlock x:Name=\"Ver\" Foreground=\"#877D98\" FontSize=\"11\" Margin=\"0,12,0,0\"/>";
            var d = (Window)XamlReader.Parse(Res("Dialog.xaml").Replace("{TITLE}", "Settings").Replace("Width=\"640\"", "Width=\"960\"").Replace("{BODY}", body));
            if (win != null && win.IsVisible) d.Owner = win; else d.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            var intro = (CheckBox)d.FindName("Intro"); intro.IsChecked = Lab.Get("SkipIntros", "0") == "1"; var minPlay = (CheckBox)d.FindName("MinPlay"); minPlay.IsChecked = Lab.Get("MinPlay", "0") == "1"; var restPlay = (CheckBox)d.FindName("RestorePlay"); restPlay.IsChecked = Lab.Get("RestorePlay", "1") == "1";
            var overlaySeg = (Panel)d.FindName("OverlaySeg"); SegSet(overlaySeg, Array.IndexOf(new[] { "off", "small", "detailed" }, OverlayMode));
            var benchOverlaySeg = (Panel)d.FindName("BenchOverlaySeg"); SegSet(benchOverlaySeg, Array.IndexOf(new[] { "off", "small", "detailed" }, BenchOverlayMode));
            var overlayKey = (TextBox)d.FindName("OverlayKeyBox"); overlayKey.Text = OverlayKey.InUse();
            var overlayParts = (WrapPanel)d.FindName("OverlayParts"); var hidden = ("," + Lab.Get("OverlayHide", "") + ",");
            foreach (var p in OverlayParts.All) overlayParts.Children.Add(new CheckBox { Content = p[1], Tag = p[0], IsChecked = !hidden.Contains("," + p[0] + ","), Margin = new Thickness(0, 0, 16, 6) });
            var compBox = (CheckBox)d.FindName("Comp"); compBox.IsChecked = Lab.Get("Compile", "0") == "1";
            ((Button)d.FindName("Upd")).Click += (s, e) => CheckUpdate((Button)s, d);
            var advMode = (CheckBox)d.FindName("AdvMode"); advMode.IsChecked = AdvancedMode;
            var reports = (CheckBox)d.FindName("Reports"); reports.IsChecked = BugReport.On;
            var share = (CheckBox)d.FindName("Share"); share.IsChecked = Community.On;
            var statsBox = (CheckBox)d.FindName("StatsBox"); statsBox.IsChecked = Stats.On;
            statsBox.Click += (s, e) => { Lab.SetMany(new Dictionary<string, string> { ["ShareStats"] = statsBox.IsChecked == true ? "1" : "0", ["StatsAsked"] = "1" }); if (statsBox.IsChecked == true) System.Threading.Tasks.Task.Run(() => Stats.SendPending()); };
            share.Click += (s, e) => { Lab.Set("ShareResults", share.IsChecked == true ? "1" : "0"); if (share.IsChecked == true) System.Threading.Tasks.Task.Run(() => Community.SendPending()); };
            reports.Click += (s, e) =>
            {
                // (the first time, and once more for a yes from before 3.1.0: what a report holds, before anything is sent)
                if (reports.IsChecked == true && Lab.Get("ReportsFull", "0") != "1")
                {
                    if (!Box("A report holds the build and its version, the setting and what the game's log says about it, and your graphics card, driver, processor, memory and " + Os.Name + " version.\n\nA crash report also holds the crash record, the settings the game was started with and the last 60 lines of the game's log. Reports are public, on the Test Lab's GitHub page.\n\nNever your name or your PC's name, your folders, saves or pictures. See reports shows every one.", "Send bug reports", "Turn on", false, d)) { reports.IsChecked = false; return; }
                    Lab.SetMany(new Dictionary<string, string> { ["ReportsExplained"] = "1", ["ReportsFull"] = "1", ["ReportsFullAsked"] = "1" });
                }
                Lab.SetMany(new Dictionary<string, string> { ["SendBugReports"] = reports.IsChecked == true ? "1" : "0", ["ReportsAsked"] = "1" });   // (an answer in Settings counts: the first-start question is not asked)
                if (reports.IsChecked == true) System.Threading.Tasks.Task.Run(() => BugReport.SendPending());
            };
            ((Button)d.FindName("ReportsShow")).Click += (s, e) => d.Dispatcher.BeginInvoke(new Action(ReportsWindow));
            ((Button)d.FindName("ReportsWrite")).Click += (s, e) => d.Dispatcher.BeginInvoke(new Action(BugForm));
            int waits = Directory.Exists(BugReport.Outbox) ? Directory.GetFiles(BugReport.Outbox, "*.json").Length : 0;
            ((TextBlock)d.FindName("ReportsState")).Text = (waits > 0 ? $"{waits} waiting · " : "") + $"{BugReport.SentToday()} automatic sent today";
            advMode.Click += (s, e) =>
            {
                                Lab.Set("Advanced", advMode.IsChecked == true ? "1" : "0"); SafeRefresh();
            };
            // (After the click is over: a window opened inside the button's own click handler did not take mouse clicks.)
            // Tools in every run (ToolOn.<id>): saved at once, so the Tools window and agents' set_tool agree with it.
            var useTools = (WrapPanel)d.FindName("UseTools");
            Action fillTools = () =>
            {
                useTools.Children.Clear();
                foreach (var id in RunTools.Usable.Where(x => RunTools.Offered(x) || RunTools.On(x)))
                {
                    var t = Tools.Get(id); bool h = t.Here || RunTools.ReadsItself(id);
                    var cb = new CheckBox { Content = id == "presentmon" ? "PresentMon" : id == "wpr" ? RunTools.Recorder : id == "rgp" ? "Radeon GPU Profiler" : RunTools.ReadsItself(id) ? "Card readings" : t.Name, IsChecked = RunTools.On(id), IsEnabled = !RunTools.IsTimer(id) && (h || RunTools.On(id)), Margin = new Thickness(0, 0, 18, 4),
                        ToolTip = t.Name + ": " + RunTools.InRuns(id) + "." + (h || RunTools.IsTimer(id) ? "" : " Not on this PC: All tools > Get it.") };
                    ToolTipService.SetShowOnDisabled(cb, true);
                    cb.Click += (s2, e2) => { RunTools.Set(id, cb.IsChecked == true); if (RunTools.IsCapture(id)) ShowBoard(RunTools.GlobalSet()); };
                    useTools.Children.Add(cb);
                }
            };
            fillTools();
            // WPR's profiles (WprProfiles): what its trace records. (The recorder on Linux has one kind: threads, code and files together.)
            var wprSeg = (StackPanel)d.FindName("WprSeg"); if (Os.Name == "Linux") ((StackPanel)d.FindName("WprRow")).Visibility = Visibility.Collapsed;
            foreach (var o in new[] { Tuple.Create("CPU + memory", "CPU,VirtualAllocation"), Tuple.Create("CPU", "CPU"), Tuple.Create("Memory", "VirtualAllocation"), Tuple.Create("GPU", "GPU"), Tuple.Create("Disk", "DiskIO,FileIO") })
            {
                var rb = new RadioButton { Content = o.Item1, GroupName = "WprSeg", IsChecked = RunTools.WprProfiles == o.Item2, ToolTip = "WPR profiles: " + o.Item2 };
                rb.Checked += (s2, e2) => Lab.Set("WprProfiles", o.Item2); wprSeg.Children.Add(rb);
            }
            ((Button)d.FindName("ToolsBtn")).Click += (s, e) => d.Dispatcher.BeginInvoke(new Action(() => { ToolsDialog(d); fillTools(); }));
            var game = (TextBox)d.FindName("Game"); game.Text = Lab.GameDir;
            var runs = (Panel)d.FindName("Runs"); SegSet(runs, Lab.GetInt("DefaultRuns", 1, 1, 5) - 1);
            var rounds = (Panel)d.FindName("Rounds"); SegSet(rounds, Lab.GetInt("AbRounds", 3, 2, 5) - 2);
            var warm = (CheckBox)d.FindName("Warm"); warm.IsChecked = Lab.Get("WarmUp", "1") != "0";
            var busy = (CheckBox)d.FindName("Busy"); busy.IsChecked = Lab.Get("BusyCheck", "1") != "0";
            var timed = (Panel)d.FindName("Timed");
            var durations = new List<int> { 20, 44, 60, 90 };
            int seconds = Lab.GetInt("TimedSeconds", 20, 10, 180);
            if (!durations.Contains(seconds))
            {
                durations.Add(seconds);
                timed.Children.Add(new RadioButton { GroupName = "Timed", Content = seconds + " s" });
            }
            SegSet(timed, durations.IndexOf(seconds));
            var flash = (CheckBox)d.FindName("Flash"); flash.IsChecked = Lab.Get("DoneFlash", "1") != "0"; var sound = (CheckBox)d.FindName("Sound"); sound.IsChecked = Lab.Get("DoneSound", "0") == "1";
            ((TextBlock)d.FindName("Ver")).Text = "Leonida Test Lab " + Report.Version + " · github.com/" + Updates.Repo;
            ((Button)d.FindName("Change")).Click += (s, e) =>
            {
                var p = FolderPick.Ask(d, "Pick your GTA VI game folder (the one with game_scarlett_master.exe in it)", Lab.GameDir); if (p == null) return;
                if (!Lab.GameOk(p)) { try { p = Directory.GetDirectories(p).FirstOrDefault(Lab.GameOk) ?? p; } catch { } }
                if (!Lab.GameOk(p)) { Box("There is no game_scarlett_master.exe in that folder. Pick the folder that has it.", "Game folder"); return; }
                Lab.SetGameDir(p); game.Text = Lab.GameDir;
            };
            // (shown only when a PS5 build pack is on this PC: someone who runs VIctory forks never sees it)
            if (!Engine.All.Any(en => en.Ps5) && Lab.Ps5Dir == "") { ((FrameworkElement)d.FindName("Ps5Lbl")).Visibility = Visibility.Collapsed; ((FrameworkElement)d.FindName("Ps5Row")).Visibility = Visibility.Collapsed; }
            var gamePs5 = (TextBox)d.FindName("GamePs5"); gamePs5.Text = Lab.Ps5Dir == "" ? "Not set" : Lab.Ps5Dir;
            ((Button)d.FindName("ChangePs5")).Click += (s, e) =>
            {
                var p = FolderPick.Ask(d, "Pick your PS5 GTA VI folder (the one with eboot.bin in it)", Lab.Ps5Dir == "" ? null : Lab.Ps5Dir); if (p == null) return;
                if (!Lab.Ps5Ok(p)) { try { p = Directory.GetDirectories(p).FirstOrDefault(Lab.Ps5Ok) ?? p; } catch { } }
                if (!Lab.Ps5Ok(p)) { Box("There is no eboot.bin in that folder. Pick the folder of your PS5 copy that has it (an unpacked dump, not a .pkg file).", "PS5 game folder"); return; }
                Lab.SetPs5Dir(p); gamePs5.Text = Lab.Ps5Dir;
            };
            ((Button)d.FindName("Folder")).Click += (s, e) => Os.Desktop.OpenFolder(Lab.Root);
            ((Button)d.FindName("Ai")).Click += (s, e) => { try { Clipboard.SetText(AgentJson()); ((Button)s).Content = "Copied"; } catch { } };
            Action save = () =>
            {
                Lab.SetMany(new Dictionary<string, string>
                {
                    ["DefaultRuns"] = (SegIndex(runs) + 1).ToString(),
                    ["AbRounds"] = (SegIndex(rounds) + 2).ToString(),
                    ["TimedSeconds"] = durations[Math.Max(0, SegIndex(timed))].ToString(),
                    ["WarmUp"] = warm.IsChecked == true ? "1" : "0",
                    ["BusyCheck"] = busy.IsChecked == true ? "1" : "0",
                    ["Compile"] = compBox.IsChecked == true ? "1" : "0",
                    ["SkipIntros"] = intro.IsChecked == true ? "1" : "0",
                    ["MinPlay"] = minPlay.IsChecked == true ? "1" : "0",
                    ["RestorePlay"] = restPlay.IsChecked == true ? "1" : "0",
                    ["Overlay"] = new[] { "off", "small", "detailed" }[Math.Max(0, SegIndex(overlaySeg))],
                    ["BenchOverlay"] = new[] { "off", "small", "detailed" }[Math.Max(0, SegIndex(benchOverlaySeg))],
                    ["OverlayHide"] = string.Join(",", overlayParts.Children.OfType<CheckBox>().Where(x => x.IsChecked != true).Select(x => (string)x.Tag)),
                    ["OverlayKey"] = OverlayKey.Parse(overlayKey.Text, out _, out _) ? overlayKey.Text.Trim() : "~",
                    ["DoneFlash"] = flash.IsChecked == true ? "1" : "0",
                    ["DoneSound"] = sound.IsChecked == true ? "1" : "0"
                });
            };
            ((Button)d.FindName("DlgClose")).Click += (s, e) => d.Close();
            ((Button)d.FindName("Done")).Click += (s, e) => d.Close();
            d.KeyDown += (s, e) => { if (e.Key == Key.Escape) d.Close(); };
            d.Closing += (s, e) => save();
            if (shareQuiet) { d.Show(); d.Close(); return; }
            d.ShowDialog();
        }

        // The settings a setup ran with (its last run).
        // What differs (Setups.BuildDiffs), as the table's rows.
        static List<DiffRow> BuildDiffs(BoardRow a, BoardRow b, out string note) => Setups.BuildDiffs(a, b, out note).Select(d => d.Head
            ? new DiffRow { Name = d.Name, Sub = d.Sub, HeadVis = Visibility.Visible, RowVis = Visibility.Collapsed }
            : new DiffRow { Name = d.Name, A = d.A, B = d.B, Diff = d.Diff, DiffColor = Brush(d.Colour) }).ToList();
        string diffsFor;
        void FillDiffs()
        {
            var a = cmp[0]; var b = cmp[1];
            string key = (a?.Mode + a?.Labels) + ">" + (b?.Mode + b?.Labels) + ">" + a?.Note + b?.Note; if (key == diffsFor) return; diffsFor = key;
            var rows = new List<DiffRow>(); string note;
            Action<string, string> head = (t, sub) => rows.Add(new DiffRow { Name = t, Sub = sub, HeadVis = Visibility.Visible, RowVis = Visibility.Collapsed });
            Action<string, string, string, string, string> line = (n, va, vb, diff, col) => rows.Add(new DiffRow { Name = n, A = va, B = vb, Diff = diff ?? "", DiffColor = Brush(col ?? "#A39AB3") });
            Func<Dictionary<string, string>, string, string> val = (s, k) => s.TryGetValue(k, out var v) && v != "" ? v : "not set";
            TB("SetHeadA").Text = a != null ? "A · " + Shown(a.Key) : ""; TB("SetHeadB").Text = b != null ? "B · " + Shown(b.Key) : "";
            if (a != null && b != null)
            {
                win.Cursor = Cursors.Wait;
                try { rows = BuildDiffs(a, b, out note); }
                catch (Exception ex) { note = "Could not read everything: " + ex.Message; }
                finally { win.Cursor = null; }
            }
            else if (a != null || b != null)
            {
                var one = a ?? b; var so = Setups.SettingsOf(one);
                head($"EVERYTHING {one.Key.ToUpperInvariant()} RAN WITH: {so.Count(k => k.Value != "")} SETTINGS", "From its launcher and from the test. What is not listed runs at the build's own default.");
                foreach (var k in so.Keys.OrderBy(k => k)) if (val(so, k) != "not set") line(k, a != null ? val(so, k) : "", b != null ? val(so, k) : "", null, null);
                note = "Mark a second build to see everything that differs between the two.";
            }
            else note = "Mark two builds on a leaderboard to see everything that differs between them: the builds, the settings, every result, the frame times and the game's warnings.";
            TB("SetNote").Text = note; ui["SetHead"].Visibility = rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            E<ItemsControl>("SetTable").ItemsSource = rows;
        }
    }
}
