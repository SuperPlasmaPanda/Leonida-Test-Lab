// The window's own message boxes (in its look), and "Clean up space": what each build takes on the
// disk (BuildSpace), and what else the Lab keeps there. The person picks what goes, and is asked once more.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using Path = System.IO.Path;

namespace Ltl
{
    public partial class MainUi
    {
        // A message (ok) or a question (yes text given): true when confirmed.
        // owner: the window it belongs to (a dialog opened from another dialog), else the main window.
        bool Box(string text, string title, string yes = null, bool danger = false, Window owner = null, string no = "Cancel") => Choose(text, title, yes, danger, owner, no) == true;
        // The same with the second button told apart from a window that was only closed (null).
        bool? Choose(string text, string title, string yes, bool danger, Window owner, string no)
        {
            var body = $"<TextBlock x:Name=\"Text\" TextWrapping=\"Wrap\" FontSize=\"13\" Foreground=\"#D9CFE3\"/><StackPanel Orientation=\"Horizontal\" HorizontalAlignment=\"Right\" Margin=\"0,20,0,0\">"
                + (yes != null ? $"<Button x:Name=\"No\" Content=\"{SecurityElement.Escape(no)}\" Style=\"{{StaticResource Btn}}\" Margin=\"0,0,8,0\"/>" : "")
                + $"<Button x:Name=\"Yes\" Content=\"{SecurityElement.Escape(yes ?? "OK")}\" Style=\"{{StaticResource Btn}}\" Background=\"{(danger ? "#E5484D" : "#FFA45C")}\" Foreground=\"#120F18\" FontWeight=\"SemiBold\" MinWidth=\"72\"/></StackPanel>";
            var d = (Window)XamlReader.Parse(Res("Dialog.xaml").Replace("{TITLE}", SecurityElement.Escape(title)).Replace("Width=\"640\"", "Width=\"480\"").Replace("{BODY}", body));
            if (owner != null && owner.IsVisible) d.Owner = owner; else if (win != null && win.IsVisible) d.Owner = win; else d.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ((TextBlock)d.FindName("Text")).Text = text; bool? ok = null;
            ((Button)d.FindName("DlgClose")).Click += (s, e) => d.Close();
            ((Button)d.FindName("Yes")).Click += (s, e) => { ok = true; d.Close(); };
            if (d.FindName("No") is Button refuse) refuse.Click += (s, e) => { ok = false; d.Close(); };
            d.KeyDown += (s, e) => { if (e.Key == Key.Escape) d.Close(); };
            d.ShowDialog(); return ok;
        }

        // What belongs to no build. (Compiler leftovers: the built game itself is kept.)
        static List<SpacePart> OtherSpace()
        {
            IEnumerable<string> dirs(string dir) => BuildSpace.SubDirs(dir);
            IEnumerable<string> leftovers() => dirs(Lab.Builds).Where(b => !CleanupRules.ProtectedBuild(Path.GetFileName(b))).SelectMany(b => new[] { "target", "target-tracy" }.Select(t => Path.Combine(b, t))).Where(BuildSpace.Plain).SelectMany(t => new[] { "debug" }.Concat(new[] { "deps", "build", "incremental", ".fingerprint", "examples" }.Select(x => Path.Combine("release", x))).Select(x => Path.Combine(t, x))).Where(d => BuildSpace.Plain(Path.GetDirectoryName(d)) && BuildSpace.Plain(d));
            // Pictures of finished runs other than the one shown for each run and its end picture.
            IEnumerable<string> pictures()
            {
                var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var all = new List<string>();
                foreach (var kv in Data.Index()) { keep.Add(Data.Picture(kv.Key)); foreach (var f in kv.Value) { if (f.Name.EndsWith("-shot-end.jpg") || f.Name.EndsWith("-deck.jpg")) keep.Add(f.FullName); all.Add(f.FullName); } }
                return all.Where(f => !keep.Contains(f));
            }
            IEnumerable<string> logs() => new[] { "*-ztrx.log", "*-ztrx.err", "*-build.txt" }.SelectMany(x => Directory.GetFiles(Lab.Results, x)).Concat(dirs(Lab.Export).SelectMany(dirs).Where(d => !Path.GetFileName(d).StartsWith(".")).Select(d => Path.Combine(d, "game-log.txt")).Where(File.Exists));
            int days = Storage.ArchiveDays; SpacePart part(string name, string note, Func<IEnumerable<string>> find) => new SpacePart { Kind = SpaceKind.Other, Name = name, Note = note, Find = find };
            return new List<SpacePart> {
                part("The graphics driver's shaders", "All builds share them. Each build stutters more until the driver has made them again.", () => dirs(Lab.Cache).Where(d => Path.GetFileName(d).ToLowerInvariant() is "nvidia-dxcache" or "amd-dxcache")),
                part("Compiler leftovers of the builds", "The built games stay. The next time a build's code changes, building it takes a few minutes longer.", leftovers),
                part($"What compiling needs ({Words.CompilerFiles})", $"Downloaded again ({Words.CompilerSize}) the next time a build is compiled from source code.", () => dirs(Lab.Tools).Where(d => CleanupRules.CompilerTool(Path.GetFileName(d)))),
                part("Extra pictures of old runs", "Each run keeps its picture on the deck and its last picture.", pictures),
                part("Game logs of old runs", "The fps, charts and warnings stay.", logs),
                part("Tracy captures", "Their summaries and tables stay.", () => Directory.GetFiles(Lab.Results, "*.tracy")),
                part($"Replaced reports older than {days} days", "The reports in use stay, and those with a note.", () => Directory.Exists(Lab.Export) ? Storage.Expired(Lab.Export, DateTime.UtcNow.AddDays(-days)) : Enumerable.Empty<string>()) };
        }
        // Why a build's folder can't be picked: the menu's own rules for Delete build.
        const string Yours = "It is your own folder, so the Lab doesn't delete it: ";
        string FolderStays(KnownBuild k, string dir) => Theirs(dir) ? Yours + dir : NotOnlyThisBuild(k, dir) is string why ? "It stays: " + why : null;
        const string SpaceTitle = "Clean up space";
        string NoCleanupNow() => Runner.Current != null || warming != null || U.GameRunning() ? "A test, a game or a shader warm-up is running. Clean up space when it is over." : null;

        // What the question before deleting says. Builds are all named: they can't be made again.
        static string CleanupAsks(List<BuildSpace> rows, List<SpacePart> other, long bytes)
        {
            string names(IEnumerable<BuildSpace> of) { var l = of.Select(r => r.Name).ToList(); return l.Count <= 4 ? string.Join(", ", l) : string.Join(", ", l.Take(3)) + $" and {l.Count - 3} more"; }
            var said = new List<string>(); List<BuildSpace> of(SpaceKind kind) => rows.Where(r => r[kind].Picked).ToList();
            var builds = of(SpaceKind.Build); bool back(BuildSpace r) => r[SpaceKind.Download].Paths.Count > 0 && !r[SpaceKind.Download].Picked;
            if (builds.Any(back)) said.Add("Builds, with everything in their folders: " + string.Join(", ", builds.Where(back).Select(r => r.Name)) + ". Add build can put them back from their kept downloads.");
            if (builds.Any(r => !back(r))) said.Add("Builds, with everything in their folders: " + string.Join(", ", builds.Where(r => !back(r)).Select(r => r.Name)) + ". The Lab keeps no download of them, so it can't put them back.");
            if (of(SpaceKind.Shaders) is { Count: > 0 } shaders) said.Add("Shaders: " + names(shaders) + ". The game makes them again, and stutters until then.");
            if (of(SpaceKind.Videos) is { Count: > 0 } films) said.Add("Videos: " + names(films) + ".");
            if (of(SpaceKind.Download) is { Count: > 0 } files) said.Add("Kept downloads: " + names(files) + ".");
            said.AddRange(other.Where(p => p.Picked).Select(p => p.Name + "."));
            return $"Delete {KeptDownloads.Size(bytes)} for good? It doesn't go to the {(Os.Name == "Linux" ? "Trash" : "Recycle Bin")}.\n\n{string.Join("\n\n", said)}\n\nResults and saves stay.";
        }
        // The picked files and folders, each once: what lies in a build's folder that goes, goes with it.
        static List<(SpacePart Part, CleanupPlan Plan, string Name)> PickedSpace(List<BuildSpace> rows, List<SpacePart> other)
        {
            var all = rows.SelectMany(r => r.Parts.Where(p => p.Picked && p.CanGo).SelectMany(p => p.Plans.Select(plan => (Part: p, Plan: plan, r.Name)))).Concat(other.Where(p => p.Picked && p.CanGo).SelectMany(p => p.Plans.Select(plan => (Part: p, Plan: plan, p.Name)))).ToList();
            var folders = all.Where(x => x.Part.Kind == SpaceKind.Build).Select(x => x.Plan.Path).ToList(); return all.Where(x => x.Part.Kind != SpaceKind.Other || !folders.Any(f => Paths.In(x.Plan.Path, f))).ToList();
        }
        static List<string> DeleteSpace(List<(SpacePart Part, CleanupPlan Plan, string Name)> picked)
        {
            var failed = new List<string>(); var removed = new List<string>();
            foreach (var (part, plan, name) in picked)
                try
                {
                    if (!Directory.Exists(plan.Path) && !File.Exists(plan.Path)) continue;
                    part.Delete(plan); if (part.Kind == SpaceKind.Build) removed.Add(Paths.Folder(plan.Path));
                    U.Log(Lab.R("cleanup-log.txt"), $"{DateTime.Now:s} deleted {plan.Path} ({KeptDownloads.Size(plan.Bytes)}): {part.Kind}, {name}");   // (what, how big, why)
                }
                catch (Exception ex) { failed.Add($"{name}: {ex.Message}"); U.Log(Lab.R("cleanup-log.txt"), $"{DateTime.Now:s} NOT deleted {plan.Path}: {ex.Message}"); }
            // (how the Lab started a build that is gone now)
            if (removed.Count > 0 && Directory.Exists(Lab.R("launchers")))
                foreach (var file in Directory.GetFiles(Lab.R("launchers"), "*.txt"))
                {
                    var exe = U.Lines(file).Skip(1).FirstOrDefault()?.Trim();
                    if (exe != null && !File.Exists(exe) && removed.Any(dir => exe.StartsWith(dir, StringComparison.OrdinalIgnoreCase))) File.Delete(file);
                }
            Data.ResetIndex(); return failed;
        }

        // check: a self-check that gets the window and its lists once everything is counted, in place of a person.
        void CleanupDialog() => CleanupDialog(null);
        void CleanupDialog(Action<Window, List<BuildSpace>, List<SpacePart>, Action> check)
        {
            string wrong = null; void Say(string text, Window over = null) { if (check != null) wrong = text; else Box(text, SpaceTitle, owner: over); }   // (nobody is there to close a box in a check)
            if (check == null && (OtherLab.Borrowed(Lab.Builds) || OtherLab.Borrowed(Lab.Cache))) { Box("This test copy uses the builds and shaders of another Test Lab. Clean up space there.", SpaceTitle); return; }
            if (check == null && NoCleanupNow() is string busy) { Box(busy, SpaceTitle); return; }   // (a check has its own made-up Lab: a game going on beside it is no matter)
            if (check == null && StillReading(SpaceTitle)) return;
            var w = Framed(SpaceTitle, 1000, 760, "<DockPanel Background=\"#120F18\"><Border x:Name=\"Foot\" DockPanel.Dock=\"Bottom\" Background=\"#17131F\" BorderBrush=\"#2A2433\" BorderThickness=\"0,1,0,0\" Padding=\"24,12\"/><StackPanel x:Name=\"Head\" DockPanel.Dock=\"Top\" Margin=\"24,18,24,0\"/><ScrollViewer x:Name=\"Scroll\" VerticalScrollBarVisibility=\"Auto\"><StackPanel x:Name=\"List\" Margin=\"24,0,24,20\"/></ScrollViewer></DockPanel>");
            var head = (StackPanel)w.FindName("Head"); var list = (StackPanel)w.FindName("List"); var foot = new DockPanel(); ((Border)w.FindName("Foot")).Child = foot;
            var rows = new List<BuildSpace>(); var other = new List<SpacePart>(); bool closed = false, counting = true, deleting = false; string trouble = null;
            var kinds = new[] { SpaceKind.Build, SpaceKind.Shaders, SpaceKind.Videos, SpaceKind.Download };
            void OnWindow(Action a) { if (!w.Dispatcher.HasShutdownStarted) w.Dispatcher.BeginInvoke(new Action(() => { if (!closed) a(); })); }

            var sum = Tx("", 13, Txt2C); Button go = null, close = null; go = Flat("Delete…", null, Ask, null, true); go.Margin = new Thickness(0); DockPanel.SetDock(go, Dock.Right); foot.Children.Add(go);
            close = Flat("Close", null, w.Close); DockPanel.SetDock(close, Dock.Right); foot.Children.Add(close); foot.Children.Add(sum);
            void Bottom()
            {
                long picked = PickedSpace(rows, other).Sum(x => x.Plan.Bytes); go.IsEnabled = picked > 0 && !counting && !deleting; go.Opacity = go.IsEnabled ? 1 : 0.45; close.IsEnabled = !deleting;
                sum.Text = deleting ? "Deleting…" : trouble ?? (counting ? "Counting…" : picked > 0 ? KeptDownloads.Size(picked) + " picked" : "Pick what to delete");
            }
            CheckBox Pick(object content, string name, bool on, Action<bool> pick) { var c = new CheckBox { Content = content, IsChecked = on, IsEnabled = !deleting }; AutomationProperties.SetName(c, name); c.Click += (s, e) => { trouble = null; pick(c.IsChecked == true); Bottom(); }; return c; }
            Grid Line(FrameworkElement name, Func<SpaceKind, FrameworkElement> cell, FrameworkElement total)
            {
                var g = Columns(28, new[] { (name, Rest) }.Concat(kinds.Select(k => (cell(k), new GridLength(94)))).Append((total, new GridLength(60))).ToArray()); g.MinHeight = 34; return g;
            }
            FrameworkElement Cell(BuildSpace r, SpacePart p, string what)
            {
                if (p.Why != null) { var no = Num(p.Why.StartsWith(Yours) ? "yours" : "stays", 13, Txt3C); no.ToolTip = p.Why; no.Background = Brushes.Transparent; return no; }
                if (!p.Counted || p.Bytes == 0) return Num(p.Counted ? "–" : "…", 13, Txt3C);
                var size = Num(KeptDownloads.Size(p.Bytes)); var c = Pick(size, $"{what} of {r.Name}, {size.Text}", p.Picked, on => p.Picked = on); c.VerticalAlignment = VerticalAlignment.Center; c.ToolTip = p.Note; return c;
            }
            void Show()
            {
                head.Children.Clear(); list.Children.Clear(); var shown = rows.Where(r => !r.Counted || r.Bytes > 0).ToList(); if (!counting) shown = shown.OrderByDescending(r => r.Bytes).ToList();
                string free = ""; try { var disk = Paths.Drive(Lab.Data); free = $". {KeptDownloads.Size(new DriveInfo(disk).AvailableFreeSpace)} free{(Os.Name == "Windows" ? " on " + disk.TrimEnd('\\') : "")}"; } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                head.Children.Add(Title(counting ? "Counting what the builds take…" : $"Your builds take {KeptDownloads.Size(rows.Sum(r => r.Bytes))}{free}")); var stays = Tx("Results and saves always stay.", 13, Txt2C); stays.Margin = new Thickness(0, 4, 0, 14); head.Children.Add(stays);
                string[] words = { "Build", "Shaders", "Videos", "Download" }; string[] tips = { "The build's own folder", "It makes them again, and stutters until then", "The films the Lab made of its tests", "The file it came as. With it, Add build can put a deleted build back" };
                if (shown.Count > 0)
                    head.Children.Add(new Border { BorderBrush = Brush(LineC), BorderThickness = new Thickness(0, 0, 0, 1), Child = Line(Caps("Name"), k =>
                    {
                        // (all of a column at once; builds only one by one)
                        var t = Num(words[(int)k].ToUpperInvariant(), 11, Txt3C, FontWeights.SemiBold); var can = rows.Select(r => r[k]).Where(p => p.CanGo).ToList(); if (k == SpaceKind.Build || can.Count == 0 || counting) { t.ToolTip = tips[(int)k]; return t; }
                        var c = Pick(t, "All " + words[(int)k].ToLowerInvariant(), can.All(p => p.Picked), on => { foreach (var p in can) p.Picked = on; Show(); }); c.VerticalAlignment = VerticalAlignment.Center; c.ToolTip = tips[(int)k]; return c;
                    }, Num("TOTAL", 11, Txt3C, FontWeights.SemiBold)) });
                else if (!counting) list.Children.Add(Empty("No build takes any space yet."));
                foreach (var r in shown)
                {
                    var name = Tx("", 13); name.Inlines.Add(new Run(r.Name) { FontWeight = FontWeights.SemiBold }); if (r.Said != "") name.Inlines.Add(new Run("  " + r.Said) { Foreground = Brush(Txt3C), FontSize = 11 }); if (r.Folder != "") name.ToolTip = r.Folder;
                    list.Children.Add(new Border { BorderBrush = Brush("#221E2B"), BorderThickness = new Thickness(0, 0, 0, 1), Child = Line(name, k => Cell(r, r[k], words[(int)k]), Num(r.Counted ? KeptDownloads.Size(r.Bytes) : "…", 13, Txt2C)) });
                }
                var rest = other.Where(p => p.CanGo).ToList(); if (rest.Count > 0 && !counting) { var t = Title("Other files"); t.Margin = new Thickness(0, 24, 0, 6); list.Children.Add(t); }
                if (!counting) foreach (var p in rest)
                {
                    var text = new StackPanel(); text.Children.Add(Tx(p.Name, 13)); var note = Tx(p.Note, 11, Txt3C); note.TextWrapping = TextWrapping.Wrap; note.Margin = new Thickness(0, 2, 0, 0); text.Children.Add(note);
                    var line = Columns(16, (Pick(text, p.Name + ", " + KeptDownloads.Size(p.Bytes), p.Picked, on => p.Picked = on), Rest), (Num(KeptDownloads.Size(p.Bytes)), new GridLength(76))); line.Margin = new Thickness(0, 7, 0, 7); list.Children.Add(line);
                }
                Bottom();
            }
            // Counted in the background, a build at a time; stopped when the window closes or a test begins.
            void Load()
            {
                counting = true; rows = new List<BuildSpace>(); other = new List<SpacePart>(); Show(); var builds = allBuilds ?? new List<KnownBuild>();
                Task.Run(() =>
                {
                    bool Go() => !closed && Runner.Current == null;
                    try
                    {
                        var read = BuildSpace.Read(builds, FolderStays); var also = OtherSpace(); var saves = SavePlaces.Of(builds); OnWindow(() => { rows = read; Show(); });
                        foreach (var r in read) { foreach (var p in r.Parts) p.Count(saves, Go); OnWindow(Show); }
                        foreach (var p in also) try { p.Count(saves, Go); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Diagnostics.Skipped(e); p.Counted = true; }
                        OnWindow(() => { other = also; counting = false; Show(); check?.Invoke(w, rows, other, Show); });
                    }
                    catch (OperationCanceledException) { OnWindow(() => { Say("A test began, so counting stopped: it would slow the test down.", w); w.Close(); }); }
                    catch (Exception e) { Diagnostics.Log("clean up space", e, ""); OnWindow(() => { Say("The files could not be counted: " + e.Message, w); w.Close(); }); }
                });
            }
            void Ask()
            {
                var picked = PickedSpace(rows, other); if (picked.Count == 0) return; long bytes = picked.Sum(x => x.Plan.Bytes);
                if (!Box(CleanupAsks(rows, other, bytes), SpaceTitle, "Delete", true, owner: w)) return;
                // (a test or a game may have started while this was open: never delete under it; and no test starts while deleting)
                if (NoCleanupNow() is string now) { trouble = now; Bottom(); return; }
                if (Runner.GameHold() != null || !Runner.BeginCleanup()) { trouble = "The Test Lab is busy. Try again in a moment."; Bottom(); return; }
                deleting = true; StopCardVideo(); videoWin?.Close(); Show();
                Task.Run(() =>
                {
                    List<string> failed; try { failed = DeleteSpace(picked); } catch (Exception e) { failed = new List<string> { e.Message }; } finally { Runner.Cleaning = false; }
                    OnWindow(() =>
                    {
                        deleting = false; storageFor = "-"; resultsStamp = -1; buildsStamp = null; cardsSig = null; videosAt = default; shaderAt.Clear(); refChanged = true; SafeRefresh(); Load();
                        if (failed.Count > 0) Box($"Not everything could be deleted ({failed.Count}).\n\n" + string.Join("\n", failed.Take(3)), SpaceTitle, owner: w); else Toast("Space cleaned up", KeptDownloads.Size(bytes) + " deleted", Txt2C, null);
                    });
                });
            }
            var scroll = (ScrollViewer)w.FindName("Scroll"); scroll.LayoutUpdated += (s, e) => { double bar = Math.Max(0, scroll.ActualWidth - list.ActualWidth - 48); if (Math.Abs(head.Margin.Right - 24 - bar) > 0.5) head.Margin = new Thickness(24, 18, 24 + bar, 0); };   // (the heads stay over their columns beside a scroll bar)
            w.Closing += (s, e) => { if (deleting) e.Cancel = true; }; w.Closed += (s, e) => closed = true; Load();
            if (check != null) { w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = -4000; w.Top = -4000; w.ShowActivated = false; }
            w.ShowDialog(); if (wrong != null) throw new Exception(wrong);
        }
    }
}
