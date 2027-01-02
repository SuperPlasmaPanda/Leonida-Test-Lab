// What an AI agent asks of the window (Results\Internal\agent-requests, written by Agent.AskWindow): only the window can do it.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Path = System.IO.Path;
using System.Windows.Threading;

namespace Ltl
{
    public partial class MainUi
    {
        // ---------------- AI agents' requests ----------------
        bool inAgent;
        void DoAgentRequests()
        {
            Heartbeat();
            // (a message box open inside a request lets the timer fire again: the requests are never read twice at once,
            //  or that same request is done again every 3 s; the heartbeat and the rest of the tick go on as always)
            if (inAgent || !ListsIn || installing) return;   // (nor before the first lists are in, which most of them pick from, nor while an update copies its files)
            inAgent = true; try { AgentRequestsOnce(); } finally { inAgent = false; }
        }
        // Tells the agents' side that this window is open. Written beside the window: Windows can hold even a small write for seconds, and
        // the window must not stand still for it. One at a time; the time in it is the window's own, so a window that hangs tells of nothing.
        Action<string> beat = now => U.Ascii(Lab.R("window-heartbeat.txt"), now);   // (another one in its check)
        volatile bool beating;
        void Heartbeat()
        {
            if (beating) return; beating = true; var now = DateTime.Now.ToString("s");
            System.Threading.Tasks.Task.Run(() =>
            {
                var took = Stopwatch.StartNew();
                try { beat(now); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } finally { beating = false; }
                if (took.ElapsedMilliseconds > StandstillWatch.Limit) StandstillWatch.Note($"writing the window's heartbeat took {took.Elapsed.TotalSeconds.ToString("0.0", U.Inv)} s; the window did not wait for it");
            });
        }
        void AgentRequestsOnce()
        {
            var rq = Lab.R("agent-requests"); if (!Directory.Exists(rq)) return;
            foreach (var f in Directory.GetFiles(rq, "*.json").OrderBy(x => x, StringComparer.Ordinal))
            {
                object r = null; try { r = Json.Parse(U.Read(f)); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                var done = System.IO.Path.Combine(rq, "done"); Directory.CreateDirectory(done);
                // (taken before it is done: a request whose action waits on a message box is never read again meanwhile)
                try { var d = System.IO.Path.Combine(done, System.IO.Path.GetFileName(f)); if (File.Exists(d)) File.Delete(d); File.Move(f, d); } catch { continue; }
                string note = "ignored"; var data = Json.At(r, "data"); Shell.StayBehind(5000);   // (what this opens or presses doesn't come to the front)
                if (Agent.TooOld(r)) { U.Log(Lab.R("agent-log.txt"), $"{DateTime.Now:s} {System.IO.Path.GetFileName(f)}: not done: it was asked too long ago"); continue; }
                try
                {
                    switch (Json.S(r, "action"))
                    {
                        case "skip": if (Runner.Current == null) { note = "nothing to skip: no test is running"; break; } Skip(); note = "skipped the run going on"; break;
                        case "restart":
                            // Never while a game started with Play is running: restarting must not end the person's game.
                            if ((playProc != null && !playProc.HasExited) || (Runner.Current == null && U.PlayingNow())) { note = "not restarted: a game is being played. Ask again when it is closed"; break; }
                            // "with": the full path of a newer Test Lab program. The window then puts it in its own place (its own exe
                            // is kept beside it as .old-<time>.exe) and starts that. Only between tests, and only a Test Lab program.
                            // Never during a test (it would be cut off) or a shader warm-up (it would be stopped).
                            if (Runner.Current != null) { note = "not restarted: a test is running. Ask again when it is over"; break; }
                            if (Runner.Warming != null) { note = "not restarted: a shader warm-up is running. Ask again when it is over"; break; }
                            updateWith = Json.S(data, "with");
                            if (!string.IsNullOrEmpty(updateWith))
                            {
                                if (Shell.VersionOf(updateWith) == null) { note = "not updated: that file is not a Test Lab program"; updateWith = null; break; }
                            }
                            restarting = true; note = string.IsNullOrEmpty(updateWith) ? "restarting the window" : "updating to " + updateWith + " and restarting"; break;
                        case "warm":
                            {
                                // the Warm up button for a build (Builds\ folder name): one warm-up at a time, stopped with the Test Lab
                                var wb = Json.S(data, "build");
                                note = WithBuild(wb, System.IO.Path.GetFileName(f), wk =>
                                {
                                    if (wk == null) return $"no build '{wb}'";
                                    if (Runner.Current != null) return "not warmed: a test is running";
                                    if (warming != null) return $"not warmed: {warming} is being warmed";
                                    WarmShaders(wk); return warming == wk.Name ? "warming " + wk.Name : WarmAsked(wk.Exe) ? "not warmed yet: the build is being asked how it makes its shaders, ask again in a few seconds" : "not warmed: this build has no warm-up";
                                });
                                break;
                            }
                        case "agent_test":
                            {
                                // (Maintenance) The agent interface tried as an AI tool uses it: through pipes. On a worker: each call can take its time.
                                var exe = Process.GetCurrentProcess().MainModule.FileName; var o = new StringBuilder(); var more = (Json.S(data, "cli") ?? "").Split('\n').Select(x => x.Trim()).Where(x => x != "").ToList();
                                Func<string, string, string> run = (args, input) =>
                                {
                                    using (var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, WorkingDirectory = Lab.Root }))
                                    { var rd = p.StandardOutput.ReadToEndAsync(); p.StandardInput.Write(input); p.StandardInput.Close(); if (!p.WaitForExit(20000)) { try { p.Kill(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } } return rd.Wait(5000) ? rd.Result : "(no answer)"; }
                                };
                                System.Threading.Tasks.Task.Run(() => { try {
                                o.AppendLine("== mcp"); o.AppendLine(run("agent mcp", "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2025-06-18\",\"capabilities\":{},\"clientInfo\":{\"name\":\"t\",\"version\":\"1\"}}}\n{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}\n{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/list\"}\n{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/call\",\"params\":{\"name\":\"lab_status\",\"arguments\":{\"events\":3}}}\n{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"tools/call\",\"params\":{\"name\":\"get_picture\",\"arguments\":{\"label\":\"foxhound-1127-0152-r1\"}}}\n"));
                                o.AppendLine("== cli leaderboard"); o.AppendLine(run("agent leaderboard \"{\\\"console\\\":\\\"series-x\\\",\\\"limit\\\":2}\"", ""));
                                o.AppendLine("== cli compare"); o.AppendLine(run("agent compare \"{\\\"a\\\":\\\"fox\\\",\\\"b\\\":\\\"foxhound-link2\\\"}\"", ""));
                                o.AppendLine("== cli what_differs"); o.AppendLine(run("agent what_differs \"{\\\"a\\\":\\\"fox\\\",\\\"b\\\":\\\"foxhound-link2\\\"}\"", ""));
                                o.AppendLine("== cli background_check"); o.AppendLine(run("agent background_check \"{}\"", ""));
                                // "cli": more calls to try, one per line: "<tool> <json>"
                                foreach (var line in more)
                                {
                                    var sp = line.IndexOf(' '); var tool = sp < 0 ? line : line.Substring(0, sp); var js = sp < 0 ? "{}" : line.Substring(sp + 1);
                                    o.AppendLine("== cli " + tool); o.AppendLine(run("agent " + tool + " \"" + js.Replace("\"", "\\\"") + "\"", ""));
                                }
                                U.Write(Lab.R("agent-test.txt"), o.ToString());
                                } catch (Exception e) { U.Write(Lab.R("agent-test.txt"), o + "failed: " + e.Message); } });
                                note = "the agent interface is being tried: agent-test.txt is written when that is done"; break;
                            }
                        case "analyze":
                            {
                                // Every run of a build (or of every build) analysed again; "show": the Analysis window opened on it.
                                var b = Json.S(data, "build") ?? ""; int n = 0; var errs = new List<string>();
                                // (a leaderboard name works too: its newest run's results folder)
                                if (b != "" && !Directory.Exists(System.IO.Path.Combine(Lab.Export, b)))
                                {
                                    var row = AllRows().FirstOrDefault(x => string.Equals(x.Key, b, StringComparison.OrdinalIgnoreCase) || string.Equals(U.Pretty(x.Build)[0], b, StringComparison.OrdinalIgnoreCase));
                                    if (row != null) b = Report.BuildName(row.Labels.Split('|').Last());
                                }
                                // (in the background: every run's files are read and charts drawn, which held the window half a minute)
                                var reqName = System.IO.Path.GetFileName(f); bool show = Json.B(data, "show"); string run0 = Json.S(data, "run"), cat0 = Json.S(data, "category");
                                System.Threading.Tasks.Task.Run(() =>
                                {
                                    try { foreach (var bd in Directory.GetDirectories(Lab.Export)) { if (b != "" && System.IO.Path.GetFileName(bd) != b) continue; foreach (var rd in Directory.GetDirectories(bd)) if (File.Exists(System.IO.Path.Combine(rd, "run.json"))) { try { Analysis.Write(rd); n++; } catch (Exception ex) { errs.Add(rd + ": " + ex.Message); } } } } catch (Exception ex) { errs.Add(ex.Message); }
                                    win.Dispatcher.BeginInvoke(new Action(() =>
                                    {
                                        string showErr = null; if (show && b != "") ShowAnalysis(b, run0, cat0, m => showErr = m);   // (never a box that waits for a click)
                                        U.Log(Lab.R("agent-log.txt"), $"{DateTime.Now:s} {reqName}: analysed {n} runs of {(b == "" ? "every build" : b)}" + (showErr != null ? "; not shown: " + showErr : "") + (errs.Count > 0 ? "; errors: " + string.Join(" | ", errs.Take(3)) : ""));
                                    }));
                                });
                                note = "analysing in the background: a line saying how many runs follows when done"; break;
                            }
                        case "set": { var k = Json.S(data, "key"); if (k == "Advanced") { Lab.Set(k, Json.S(data, "value") == "1" ? "1" : "0"); note = "set " + k; } else note = "only Advanced can be set this way"; break; }
#if CHECKS
                        case "selftest": Process.Start(new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, "--selftest") { UseShellExecute = false, WorkingDirectory = Lab.Root }); note = "self-check started (selftest.txt)"; break;
#endif
                        case "start_tests": EnsureRunner(true); note = "tests started"; break;
                        // For documentation and for an agent that wants to see the window: mark A and B, open a window, save pictures, close.
                        case "compare":
                            {
                                Func<string, BoardRow> find = n => string.IsNullOrEmpty(n) ? null : AllRows().FirstOrDefault(x => string.Equals(x.Key, n, StringComparison.OrdinalIgnoreCase));
                                cmp[0] = find(Json.S(data, "a")); cmp[1] = find(Json.S(data, "b"));
                                note = $"A: {cmp[0]?.Key ?? "(none)"}, B: {cmp[1]?.Key ?? "(none)"}"; break;
                            }
                        case "tab": note = "no tabs any more: open with what = events or thispc shows those windows"; break;
                        case "open":
                            {
                                var what = Json.S(data, "what") ?? ""; Action act = null;
                                switch (what) { case "add": act = AddBuildDialog; break; case "benchmark": act = BenchmarkDialog; break; case "tutorial": act = () => BenchmarkDialog(true); break; case "how-benchmark": act = () => Box(HowBenchmark, "How a benchmark runs", "Show tutorial", no: "Close"); break; case "settings": act = SettingsDialog; break; case "cleanup": act = CleanupDialog; break; case "share": act = ShareCard; break; case "pictures": act = PictureSlider; break; case "picture-quality": act = PictureQuality; break; case "videos": act = ShowVideoPair; break; case "tools": act = () => ToolsDialog(); break; case "first-run": act = OpenSetup; break; case "advanced-tour": act = AdvancedTour; break; case "compiling": act = CompileWindow; break; case "update-offer": act = () => { var n = NotesSince(); OfferUpdate(System.Text.RegularExpressions.Regex.Match(n, @"Version (\S+)").Groups[1].Value, n); }; break;   /* (a preview: the start box with the notes since 2.0.9) */ case "bug-form": act = BugForm; break; case "bug-reports-ask": act = AskReports; break; case "report-example": act = () => ReportView("An example bug report", "One report, exactly as it is sent.", new[] { (Dictionary<string, object>)Json.Parse(BugReport.Sample()) }); break; case "reports": act = ReportsWindow; break; case "events": act = EventsWindow; break; case "thispc": act = ThisPcWindow; break; }
                                if (act == null) { note = "open: add, benchmark, tutorial, settings, cleanup, share, pictures, picture-quality, videos, tools, events, thispc, first-run, advanced-tour, compiling, how-benchmark, bug-form, bug-reports-ask, report-example or reports"; break; }
                                win.Dispatcher.BeginInvoke(act, DispatcherPriority.Background); note = "opening " + what; break;
                            }
                        case "slider": { double at; if (sliderAt != null && double.TryParse(Json.S(data, "at"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out at)) { sliderAt(Math.Max(0, Math.Min(1, at))); note = "divider at " + at; } else note = "no Compare pictures window open (or no \"at\")"; break; }
                        case "clickable": note = ListClickable(Json.N(data, "bring")); break;
                        case "press": note = PressOne(Json.N(data, "n"), Json.S(data, "words"), Json.S(data, "window"), Json.S(data, "text")); break;
                        case "close": { int n = 0; foreach (Window w in Application.Current.Windows.Cast<Window>().ToList()) if (w != win && w.IsVisible) { try { w.Close(); n++; } catch (Exception skipped) { Diagnostics.Skipped(skipped); } } note = $"closed {n} windows"; break; }
                        // "click": a left click at a point of a window's picture (x, y in the pixels of the "picture" request's PNG),
                        // raised inside the app, so the person's mouse is never moved. For cards, rows and arrows; "press" is for
                        // buttons, ticks, menus and boxes.
                        case "click":
                            {
                                var title = Json.S(data, "window") ?? win.Title; double? cx = Json.N(data, "x"), cy = Json.N(data, "y");
                                var root = Application.Current.Windows.Cast<Window>().FirstOrDefault(x => x.IsVisible && x.Title == title)?.Content as FrameworkElement;
                                var hit = root == null || cx == null || cy == null ? null : Shell.Click(root, new Point(cx.Value / 1.5, cy.Value / 1.5));
                                note = hit == null ? "click: window (its title), x and y (numbers, as in its picture): nothing there" : hit + " in " + title; break;
                            }
                        case "picture":
                            {
                                var dir = Lab.R("ui-shots"); Directory.CreateDirectory(dir); var name = Regex.Replace(Json.S(data, "name") ?? "window", @"[^A-Za-z0-9_-]", ""); int n = 0; var made = new List<string>();
                                foreach (Window w in Application.Current.Windows.Cast<Window>().ToList())
                                {
                                    if (!w.IsVisible || w.ActualWidth < 50) continue;
                                    var root = w.Content as FrameworkElement; if (root == null) continue;
                                    var bmp = Paint.Snapshot(root, 1.5, Color.FromRgb(0x10, 0x12, 0x16));
                                    var p = System.IO.Path.Combine(dir, name + (w == win ? "-main" : "-" + (++n)) + ".png"); Paint.SavePng(bmp, p); made.Add(System.IO.Path.GetFileName(p) + " (" + w.Title + ")");
                                }
                                note = "pictures: " + string.Join(", ", made); break;
                            }
                        case "select":
                            {
                                var b = Json.S(data, "build"); var box = E<ComboBox>("BuildBox");
                                var k = (box.ItemsSource as IEnumerable<KnownBuild>)?.FirstOrDefault(x => x.Name == b);
                                if (k != null) { box.SelectedItem = k; note = "picked " + k.Name; } else note = $"no build '{b}' in the BUILD menu";
                                break;
                            }
                        case "play":
                            {
                                var b = Json.S(data, "build");
                                note = WithBuild(b, System.IO.Path.GetFileName(f), k =>
                                {
                                    if (k == null) return $"no build '{b}' in the BUILD menu";
                                    if (U.GameRunning()) return "the game is already running";
                                    return PlayFor(k, Json.S(data, "console") == "series-s" ? "series-s" : "series-x");
                                });
                                break;
                            }
                    }
                }
                catch (Exception ex) { note = "failed: " + (ex.InnerException ?? ex).Message + " " + (ex.InnerException ?? ex).StackTrace?.Split('\n').FirstOrDefault()?.Trim(); }
                U.Log(Lab.R("agent-log.txt"), $"{DateTime.Now:s} {System.IO.Path.GetFileName(f)}: {note}");

            }
            if (restarting) Restart();
        }
    }
}
