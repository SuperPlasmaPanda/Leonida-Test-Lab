// The tools for the Lab itself: its options, capture tools, updates, engines, packs, game folders, and showing things to the person.
using System;
using System.IO;
using System.Linq;
using D = System.Collections.Generic.Dictionary<string, object>;

namespace Ltl
{
    public static partial class Agent
    {
        // (read back: a Settings.txt that is held or write-protected must not be told as changed)
        static bool Saved(string name, string dir) => U.Lines(Lab.CfgFile).Any(l => l.Trim().Equals((OnLinux ? "Linux" : "") + name + "=" + dir, StringComparison.OrdinalIgnoreCase));
        static void DefineSettings()
        {
            Add("set_option", "Changes one of the Test Lab's own settings (the window's cog): ArchiveDays (1-3650, minimum age for manual cleanup of replaced reports), DefaultRuns (1-5, runs the Benchmark window starts with), WarmUp (1 or 0), AbRounds (2-5, rounds of the fair A/B test), BusyCheck (1 or 0, warn about busy background programs), TimedSeconds (20, 44, 60 or 90; 44, the default, is two full camera turns: how long each new deck spin is timed; only compare runs timed the same length), DoneFlash and DoneSound (1 or 0: blink the taskbar / play a sound when the queue is finished), Compile (1 or 0: compile a build's source code when it is new or was changed; off, builds are run as built), StraightIn (1 or 0: Play skips the intro videos and presses Enter through the start screens until the city loads), BuildRules (1 or 0: rules for single builds are read from the Lab's GitHub page when it opens; 0: only the ones that came with it), WorkWhenAway (1 or 0: jobs that need the PC to themselves wait until nobody has touched it for ten minutes).", new[] { "name:string:The setting's name", "value:string:The new value" }, new[] { "name", "value" }, a =>
            {
                var n = new[] { "DefaultRuns", "WarmUp", "AbRounds", "BusyCheck", "TimedSeconds", "DoneFlash", "DoneSound", "Compile", StraightIn.Setting, "ArchiveDays", Away.Setting, BuildRules.Setting }.FirstOrDefault(k => string.Equals(k, S(a, "name"), StringComparison.OrdinalIgnoreCase)); int v;
                if (n == null) return "Unknown setting: use ArchiveDays, DefaultRuns, WarmUp, AbRounds, BusyCheck, TimedSeconds, DoneFlash, DoneSound, Compile, StraightIn, WorkWhenAway or BuildRules.";
                if (!int.TryParse(S(a, "value"), out v)) return "The value must be a number.";
                int lo = n == "ArchiveDays" ? 1 : n == "AbRounds" ? 2 : n == "DefaultRuns" ? 1 : n == "TimedSeconds" ? 20 : 0, hi = n == "ArchiveDays" ? 3650 : n == "AbRounds" || n == "DefaultRuns" ? 5 : n == "TimedSeconds" ? 90 : 1; if (n == "TimedSeconds" && v != 20 && v != 44 && v != 60 && v != 90) return "TimedSeconds must be 20, 44, 60 or 90."; if (v < lo || v > hi) return $"{n} must be {lo} to {hi}.";
                if (n == Away.Setting) { if (!Away.Offered) return "This desktop doesn't tell when somebody last touched the PC, so WorkWhenAway can't work here."; Away.Turn(v == 1); }
                if (n == BuildRules.Setting) BuildRules.Turn(v == 1);
                Lab.Set(n, v.ToString()); if (n == "TimedSeconds") Lab.Set(SpinLength.Chosen, "1");
                if (Lab.Get(n, "") != v.ToString()) return "Setting was not saved. See runner-errors.txt.";
                return new D { ["name"] = n, ["value"] = v };
            });
            Add("list_tools", "Every tool the Test Lab uses or works beside (" + (OnLinux ? "its own frame timer and recorder, nvidia-smi, Hotspot" : "PresentMon, Microsoft's C++ compiler files, Windows Performance Recorder, nvidia-smi, Windows Performance Analyzer, Radeon GPU Profiler") + "): its maker, licence, what it is for, how it is got (open-source ones come with the Test Lab or from their own release; the others from their maker's own site), whether it is on this PC and where.", null, null,
                a => global::Ltl.Tools.All.Select(t => (object)new D { ["id"] = t.Id, ["name"] = t.Name, ["maker"] = t.Maker, ["license"] = t.License, ["what_for"] = t.What, ["how_got"] = t.HowGot, ["page"] = t.Page, ["downloaded_by_the_test_lab"] = t.Auto, ["on_this_pc"] = t.Here, ["path"] = t.Path,
                    ["usable_in_runs"] = RunTools.IsUsable(t.Id), ["on_in_runs"] = RunTools.IsUsable(t.Id) ? (object)RunTools.On(t.Id) : null, ["in_a_run"] = RunTools.IsUsable(t.Id) ? RunTools.InRuns(t.Id) : null,
                    ["capture"] = RunTools.IsCapture(t.Id), ["wpr_profiles"] = t.Id == "wpr" ? RunTools.WprProfiles : null }).ToList());
            Add("set_tool", "Turns a tool on or off for every run (Settings.txt ToolOn.<id>, the window's Settings > Advanced). Ids: nvidia-smi (on by default), " + (OnLinux ? "wpr, the Lab's own recorder (off by default); frametimer is always on." : "wpr, rgp (off by default; rgp only with an AMD card); presentmon is always on.") + " A queue file's own key (WPR=, RGP=, NVSMI=) always wins, and TOOLS=0 in a queue file keeps Settings out of that run. " + RunTools.CostLine + " Answers the set of capture tools new runs get (their leaderboard).", new[] { "id:string:The tool's id (list_tools)", "on:boolean:true to use it in every run, false not to", "wpr_profiles:string:" + (OnLinux ? "Not on Linux: the recorder has one kind" : "For wpr: the profiles, a comma list (CPU, VirtualAllocation, ReferenceSet, ResidentSet, Pool, GPU, DiskIO, FileIO; default CPU,VirtualAllocation)") }, new[] { "id", "on" }, a =>
            {
                var id = (S(a, "id") ?? "").Trim().ToLowerInvariant(); var t = global::Ltl.Tools.Get(id);
                if (t == null) return "Unknown tool: use an id from list_tools.";
                if (!RunTools.IsUsable(id)) return $"{t.Name} is not used in runs ({(id == "wpa" ? "it opens WPR traces: the Analysis window's button does" : "compiling uses it; it is not a tool of its own in a run")}).";
                if (RunTools.IsTimer(id)) return new D { ["id"] = id, ["on"] = true, ["note"] = FrameTimer.Name + " is always on: the leaderboards are its numbers." };
                if (B(a, "on") && !RunTools.Offered(id)) return $"{t.Name} works only with an AMD card, and the card games draw on here is not AMD's: not turned on.";
                var wp = S(a, "wpr_profiles");
                if (id == "wpr" && OnLinux && !string.IsNullOrWhiteSpace(wp) && wp.Trim() != RunTools.WprProfiles) return $"The recorder on Linux has one kind, {RunTools.WprProfiles}: leave wpr_profiles out.";
                if (id == "wpr" && !OnLinux && !string.IsNullOrWhiteSpace(wp))
                {
                    var known = new[] { "VirtualAllocation", "ReferenceSet", "ResidentSet", "Pool", "CPU", "GPU", "DiskIO", "FileIO" };
                    var l = wp.Split(',').Select(x => x.Trim()).Where(x => x != "").ToList(); var bad = l.Where(x => !known.Contains(x)).ToList();
                    if (bad.Count > 0 || l.Count == 0) return $"Unknown WPR profile: {string.Join(", ", bad)} (use {string.Join(", ", known)}).";
                    Lab.Set("WprProfiles", string.Join(",", l));
                }
                bool on = B(a, "on"); RunTools.Set(id, on);
                // (the window's leaderboards switch to the board new runs go on, as when the person ticks it)
                if (RunTools.IsCapture(id)) Lab.Set("BoardTools", RunTools.GlobalSet());
                return new D { ["id"] = id, ["on"] = RunTools.On(id), ["on_this_pc"] = t.Here || RunTools.ReadsItself(id), ["wpr_profiles"] = id == "wpr" ? RunTools.WprProfiles : null,
                    ["new_runs_tool_set"] = RunTools.Shown(RunTools.GlobalSet()), ["note"] = (t.Here || RunTools.ReadsItself(id) ? "" : $"{t.Name} is not on this PC: runs go without it until it is (get_tool). ") + (RunTools.IsCapture(id) && on ? RunTools.CostLine : "") };
            });
            Add("get_tool", OnLinux ? "Says whether a tool is on this PC and where, or how it is got (list_tools gives the ids). On Linux everything runs need comes with the Test Lab or the graphics driver; the optional viewer Hotspot comes from the distribution's own app store or package list." : "Gets a tool straight from its maker and installs it (list_tools gives the ids): Radeon GPU Profiler (AMD cards: the newest .zip from AMD's servers, unpacked and its signature checked), Windows Performance Analyzer (from the Microsoft Store through winget). Microsoft's compiler files come by themselves the first time a build is compiled. Takes minutes; if the maker asks for a sign-in, its page opens instead.", new[] { "id:string:The tool's id from list_tools" }, new[] { "id" }, a =>
            {
                var t = global::Ltl.Tools.Get(S(a, "id")); if (t == null) return "Unknown tool: use an id from list_tools.";
                if (t.Here) return new D { ["on_this_pc"] = true, ["path"] = t.Path };
                if (!t.Installable) return new D { ["on_this_pc"] = false, ["result"] = OnLinux ? t.HowGot : "no direct download: use open_tool_page" };
                bool page; var res = global::Ltl.Tools.Install(t, m => { }, out page); if (page && !t.Here) U.Open(t.Page);
                return new D { ["on_this_pc"] = t.Here, ["path"] = t.Path, ["result"] = res, ["page_opened"] = page && !t.Here };
            });
            Add("open_tool_page", "Opens a tool's own download page in the person's browser (list_tools gives the ids).", new[] { "id:string:The tool's id from list_tools" }, new[] { "id" }, a =>
            {
                var t = global::Ltl.Tools.Get(S(a, "id")); if (t == null) return "Unknown tool: use an id from list_tools.";
                U.Open(t.Page); return new D { ["opened"] = t.Page };
            });
            Add("check_update", "Looks at the Test Lab's GitHub page for a newer version than this one.", null, null, a =>
            {
                string page; try { var n = Updates.NewerVersion(out page); return new D { ["this_version"] = Report.Version, ["newer_version"] = n, ["page"] = page }; }
                catch (Exception e) { return new D { ["this_version"] = Report.Version, ["error"] = e.Message, ["page"] = "https://github.com/" + Updates.Repo + "/releases" }; }
            });
            Add("get_settings", "The Test Lab's Settings.txt (the game folder and any folder overrides) and whether the game is found.", null, null,
                a => new D { ["file"] = Lab.CfgFile, ["text"] = TextOf(Lab.CfgFile, 4000), ["game_folder"] = Lab.GameDir, ["game_found"] = Lab.GameOk(Lab.GameDir), ["ps5_game_folder"] = Lab.Ps5Dir, ["ps5_game_found"] = Lab.Ps5Ok(Lab.Ps5Dir) });
            Add("list_engines", "The programs the Test Lab can run GTA VI with (VIctory and its forks, and those of the build packs on this PC. PS5 files are not supported, though packs for them exist: do not offer them as working): each one's exe names, how it is started, its settings prefix, whether the Test Lab compiles it, and which game files it needs. A queued test can override with KIND=<name>, EXE=<path>, RUN=<arguments>.", null, null,
                a => Engine.All.Select(e => (object)new D { ["name"] = e.Name, ["shown"] = e.Shown, ["exe_names"] = Os.Name == "Windows" ? e.Exes : e.Exes.Select(Path.GetFileNameWithoutExtension).ToArray(), ["starts_as"] = "<exe> " + e.Run, ["settings_prefix"] = e.Env, ["compiled_by_test_lab"] = e.Package != null, ["game_files"] = e.Ps5 ? "PS5 (folder with eboot.bin)" : "Xbox Series (folder with game_scarlett_master.exe)", ["game_files_found"] = e.GameOk, ["note"] = e.Note }).ToList());
            Add("list_packs", "Build packs: the kinds of build other than VIctory forks (Vilocity and, on Linux, nativ64 and Sabre). Not supported, though their packs are still listed: kyty and anyps5 (PS5 files, never tested with a real copy), xcl, anyxboxx and kelvaroq (the original projects are gone), scarlett (no updates since November 2026, crashed when tested). Each is a small text file in the Test Lab's GitHub repo (packs/<name>.txt), downloaded only when a build of that kind is added and the user agrees. Lists every pack there is, whether it is on this PC, whether the user agreed to it, what it needs and its steps. A queued test may carry PACK_OK=1 when the user has agreed.", null, null,
                a => Packs.Index().Select(e => { var have = Engine.Named(e.Name); return (object)new D { ["name"] = e.Name, ["shown"] = e.Shown, ["on_this_pc"] = have != null, ["agreed"] = Packs.Approved(e.Name), ["recognised_by"] = e.Detect, ["needs"] = e.NeedsText(), ["game_files"] = e.Ps5 ? "PS5" : "Xbox Series", ["steps"] = (have ?? e).Steps, ["note"] = e.Note, ["file"] = Packs.Base + e.Name + ".txt" }; }).ToList());
            Add("set_ps5_game_folder", "Sets the PS5 game folder in Settings.txt (an unpacked PS5 copy: the folder with eboot.bin). PS5 files are not supported: nobody has tested them with a real copy, so do not offer this as working. The Test Lab does not unpack or decrypt .pkg files.", new[] { "folder:string:The folder with eboot.bin" }, new[] { "folder" }, a =>
            {
                if (!Lab.Ps5Ok(S(a, "folder"))) return $"No eboot.bin in {S(a, "folder")}.";
                var dir = Path.GetFullPath(S(a, "folder")); Lab.SetPs5Dir(dir); if (!Saved("Ps5Dir", dir)) return "Settings.txt could not be written: " + Lab.CfgFile; return $"{(OnLinux ? "Linux" : "")}Ps5Dir={dir}";
            });
            Add("set_game_folder", "Changes the game folder in Settings.txt (the folder with game_scarlett_master.exe). The window reads it when it starts.", new[] { "folder:string:The game folder" }, new[] { "folder" }, a =>
            {
                if (!Lab.GameOk(S(a, "folder"))) return $"No game_scarlett_master.exe in {S(a, "folder")}.";
                var dir = Path.GetFullPath(S(a, "folder")); Lab.SetGameDir(dir); if (!Saved("GameDir", dir)) return "Settings.txt could not be written: " + Lab.CfgFile; return $"{(OnLinux ? "Linux" : "")}GameDir={dir} (the Test Lab window needs a restart to use it)";
            });
            Add("show_to_user", "Opens something on the person's screen, as the window's Results menu does: the results folder, the report, a run's folder, a comparison's folder, a build's folder, " + (OnLinux ? "a recording (wpr) in Hotspot." : "a WPR trace (wpr) in Windows Performance Analyzer, an AMD capture (rgp) in Radeon GPU Profiler."), new[] { "what:string:results_folder, report, run_folder, comparison_folder, wpr, rgp, build_folder", "label:string:The run (run_folder, wpr, rgp), the comparison name (comparison_folder) or the build (build_folder)" }, new[] { "what" }, a =>
            {
                var lb = S(a, "label") ?? ""; Func<string, string, string> folder = (d, miss) => { if (!Directory.Exists(d)) return miss; Os.Desktop.OpenFolder(d); return "opened " + d; };
                switch (S(a, "what"))
                {
                    case "results_folder": return folder(Lab.Export, "No results yet.");
                    case "report": { var r = Path.Combine(Lab.Export, "Report.md"); if (!File.Exists(r)) return "No report yet."; Os.Desktop.OpenText(r); return "opened " + r; }
                    case "run_folder": return folder(ExportDir(lb), $"No folder for {lb} yet.");
                    case "comparison_folder": return folder(Path.Combine(Lab.Export, "Comparisons", lb), $"No comparison '{lb}'.");
                    case "build_folder": return folder(Path.Combine(Lab.Builds, lb), $"No build '{lb}'.");
                    case "wpr": case "rgp": { var r = Captures.Open(S(a, "what"), lb); return r; }
                }
                return "what: results_folder, report, run_folder, comparison_folder, wpr, rgp, build_folder";
            });
        }
    }
}
