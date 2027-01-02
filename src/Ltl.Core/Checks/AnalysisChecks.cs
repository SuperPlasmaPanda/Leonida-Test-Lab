// Checks: comparisons, the analysis page, the settings check's wording, crash causes, the build map, frame generation.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Ltl
{
    static class AnalysisChecks
    {
        internal static void Run(Action<string, Action> step)
        {
            step("comparison workloads", () =>
            {
                var deck = Measurement.Legacy(new[] { "EXTERNAL=deck" });
                var world = Measurement.Legacy(new[] { "EXTERNAL=world" });
                if (world == deck || world != Measurement.Legacy(new[] { "EXTERNAL=world:30", "TIMED=30" }) ||
                    deck == Measurement.Legacy(new[] { "TIMED=44" }) || deck == Measurement.Legacy(new[] { "ROUTE=flight" }) ||
                    deck == Measurement.Legacy(new[] { "LARP_INPUT_SCRIPT=spin.txt" })) throw new Exception("Unmatched workloads");
                var a = new Setup { Mode = "X", Med = 30 };
                var b = new Setup { Mode = "S", Med = 60 };
                if (!Setups.VerdictOf(a, b, out var real).Contains("No performance verdict") || real)
                    throw new Exception("Unmatched consoles got a verdict");
            });
            step("route measurements", () =>
            {
                const string line = "bench route: finished: 1 zones, 2425 frames in 67.0 s, 36.2 fps average, 1% low 18.2 fps, worst frame 98 ms, median 26.9 ms, 99th percentile 44.4 ms";
                foreach (var source in new[] { "done (" + line + ", 02:28 in all)", line.Replace(',', ';'), "done (" + RouteResult.Parse(line).Summary() + ", 02:28 in all)" })
                {
                    var route = RouteResult.Parse(source);
                    if (route == null || route.Frames != 2425 || route.Seconds != 67 || route.Average != 36.2 ||
                        route.Low != 18.2 || route.Median != 26.9 || route.Worst != 98 || route.P99 != 44.4 ||
                        (double)route.Stats()["fps_median"] != 37.17) throw new Exception("Incorrect route summary");
                }
                // The 1% low is the same number everywhere, 1000 / the 99th percentile; the slowest hundredth together, which the route's line calls so, has its own name.
                var said = RouteResult.Parse(line).Stats();
                if ((double)said["fps_1pct_low"] != 22.52 || (double)said["fps_slowest_1pct"] != 18.2) throw new Exception("a flight's own 1% low: " + Json.Write(said));
                // A report from before 3.2 kept the other number as its 1% low: put right as it is read, once, and only where the flight's own numbers are the result.
                string Read(string more, double low, string extra = "") { var o = RunValid.Judge(Json.Parse($"{{\"counted\":false,\"method\":\"RouteBench\",\"route\":\"virage\",{more}\"frames\":{{\"fps_1pct_low\":{U.F(low, "0.0")},\"frametime_p99_ms\":44.4{extra}}}}}"), ""); var f = Json.At(RunValid.Judge(o, ""), "frames"); return Json.S(f, "fps_1pct_low") + " " + Json.S(f, "fps_slowest_1pct"); }
                if (Read("", 18.2) != "22.52 18.2" || Read("", 22.5, ",\"fps_slowest_1pct\":18.2") != "22.5 18.2" || Read("\"route_bench\":{\"frames\":9},", 22.6) != "22.6 ") throw new Exception("an older flight's 1% low: " + Read("", 18.2) + " / " + Read("\"route_bench\":{\"frames\":9},", 22.6));
                if (RouteResult.Parse(line.Replace("finished", "FAILED")) != null || RouteResult.Parse(line.Replace("26.9", "0")) != null ||
                    RouteResult.Parse("bench route: finished: 1 zones, 2425 frames") != null) throw new Exception("Invalid route accepted");
                if (Report.TimedSeconds("1") != 10 || Report.TimedSeconds("200") != 180 || Report.TimedSeconds(null) != 30)
                    throw new Exception("Timing bounds changed");
            });
            step("first analysis and empty timing", () =>
            {
                var dir = Lab.R("selftest-analysis-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                try
                {
                    var csv = Path.Combine(dir, "frametimes.csv");
                    var game = Path.Combine(dir, "game-log.txt");
                    var output = Path.Combine(dir, "analysis.json");
                    File.WriteAllLines(csv, new[] { "TimeInMs,MsBetweenPresents,MsCPUBusy,MsGPUBusy" }.Concat(
                        Enumerable.Range(0, 60).Select(i => $"{20 * i},20,14,12")));
                    File.WriteAllLines(game, Enumerable.Repeat("example INFO host: preparing 4 ms", 10));
                    Func<string> anatomy = () => { Analysis.Write(dir); return Json.Write(Json.At(Json.Parse(U.Read(output)), "frame_anatomy")); };
                    var first = anatomy();
                    if (!first.Contains("host: preparing") || !first.Contains("CPU:") || first != anatomy()) throw new Exception("Frame breakdown depends on a previous export");
                    // Sums over many frames or threads, as Nerr 7.3 writes them, are no steps of one frame.
                    File.WriteAllLines(game, Enumerable.Repeat(new[] { "x INFO a::hooks: PC renderer: pipelines: 9 made in 45635 ms of threads (longest 2705 ms)", "x INFO a::frames: frame 7 took 15.4 ms and was over at 15; meanwhile, all threads together: buffers 1.4 ms (172)",
                        "x INFO a::hooks: jobs: 300 frames of 19.8 ms, half within 19 ms", "x INFO a::frames: 51.2 fps, 19.5 ms a frame, the longest 35.4 ms", "x INFO a::hooks: 5 contexts lent, 0.3 ms a frame of waiting for one" }, 10).SelectMany(l => l));
                    var steps = anatomy(); if (new[] { "threads", "took", "buffers", "frames of", "half within", ": a frame\"" }.Any(steps.Contains) || !steps.Contains("of waiting for one")) throw new Exception("steps of a frame: " + steps);
                    File.WriteAllText(game, "");
                    if (anatomy().Contains("host: preparing")) throw new Exception("Stale log timings");
                    File.WriteAllLines(csv, new[] { "TimeInMs,MsBetweenPresents,MsCPUBusy,MsGPUBusy" }.Concat(Enumerable.Repeat("0,0,14,12", 40)));
                    if (anatomy().Contains("CPU:")) throw new Exception("Invalid frame times counted");
                }
                finally { Directory.Delete(dir, true); }
            });
            step("intel: xess", () =>
            {
                var vodka = new[] { "dlss           XeSS not there: Could not find libxess.dll beside vodka.exe", "dlss           frame generation by DLSS not there: no streamline", "INFO dlss: upscaler: made render=1706x960 output=2560x1440 ray_reconstruction=true" };
                var r = SettingsCheck.Run(new[] { "LARP_UPSCALER=dlss-rr", "LARP_UPSCALER_SCALE=0.6667" }, vodka);
                if (r.Ok != true || r.Upscaler?.NoDlss != null || r.Upscaler?.NoXess == null || r.Upscaler?.Kind != "dlss") throw new Exception("DLSS run with XeSS missing: " + r.Why);
                r = SettingsCheck.Run(new[] { "LARP_UPSCALER=xess" }, vodka);
                if (r.Items.First(i => i.Name == "Upscaler / RR").Ok != false) throw new Exception("XeSS asked, log says not there, yet not failed: " + r.Why);
                var xess = new[] { "dlss           XeSS 3.0.2: made render=1706x960 output=2560x1440" };
                r = SettingsCheck.Run(new[] { "LARP_UPSCALER=xess", "LARP_UPSCALER_SCALE=0.6667" }, xess);
                if (r.Ok != true || r.Upscaler?.Kind != "xess" || r.Upscaler?.Mode != "quality") throw new Exception("XeSS Quality run not confirmed: " + r.Why);
                r = SettingsCheck.Run(new[] { "LARP_UPSCALER=dlss" }, xess);
                if (r.Items.First(i => i.Name == "Upscaler / RR").Ok != false) throw new Exception("a XeSS picture passed as DLSS");
                if (Runtimes.ComponentsFor(new Card { Vendor = "intel" }) != "D3D12,XeSS,SDL3") throw new Exception("intel components");
            });
            step("settings check: nativ64's own log lines, and a setting asked twice judged on the value the game got", () =>
            {
                // real lines of nativ64 1.8.6 on Linux (lx9-pcie, 21 Dec 2026), its launcher asking XeSS, RR off and a cap the test overrode
                var log = new[] {
                    "I +0001.659632 f-      nativ64-run/410506         gpu.dlss_status        what=sr_active mode=quality quality=Quality present=2560x1440 optimal_render=1707x960 sharpness=0.350",
                    "I +0001.692076 f-      nativ64-run/410506         gpu.swapchain          extent=2560x1440 surface_extent=2560x1440 format=44 colour_space=0 mode=immediate images=3",
                    "nativ64-vkx: DLSS started [SR RR], created at 2560x1440 [SR RR]",
                    "I +0022.297624 f2002   gfx_submit/410586          gpu.dlss_status        what=rr_live render=1712x960 max=1712x960 output=2560x1440 rr_preset=0" };
                var switches = new[] { "NATIV64_VKX_RESOLUTION=2560x1440", "NATIV64_VKX_UPSCALER=dlss", "NATIV64_VKX_UPSCALER_SCALE=0.6667", "NATIV64_VKX_DLSS_RR=on",
                    "NATIV64_VKX_UPSCALER=xess   (from its launcher)", "NATIV64_VKX_FRAME_RATE=60   (from its launcher)", "NATIV64_VKX_DLSS_RR=off   (from its launcher)" };
                var asked = SettingsCheck.AsGiven(switches, new[] { "NATIV64_VKX_FRAME_RATE=240" }, new[] { "NATIV64_VKX_ADAPTIVE_RES=off" });
                var kept = SettingsCheck.Asked(asked);
                if (!kept.Contains("NATIV64_VKX_UPSCALER=dlss") || kept.Contains("NATIV64_VKX_UPSCALER=xess") || !kept.Contains("NATIV64_VKX_FRAME_RATE=240") || !kept.Contains("NATIV64_VKX_DLSS_RR=on"))
                    throw new Exception("not the values the game got: " + string.Join(", ", kept));
                var r = SettingsCheck.Run(asked, log);
                foreach (var name in new[] { "Upscaler / RR", "Upscaler mode", "Picture size" })
                    if (r.Items.First(i => i.Name == name).Ok != true) throw new Exception(name + " not confirmed from nativ64's log: " + r.Why);
                if (r.Upscaler?.Rr != true || r.Upscaler?.Mode != "quality") throw new Exception("nativ64's DLSS: RR " + r.Upscaler?.Rr + ", mode " + r.Upscaler?.Mode);
                if (SettingsCheck.Run(new[] { "NATIV64_VKX_RESOLUTION=1920x1080" }, log).Items.First(i => i.Name == "Picture size").Ok != false) throw new Exception("a 1080p ask passed on a 1440p picture");
            });
            step("disk room: shader preparation, warm-ups and runs never fill a disk", () =>
            {
                var folder = Path.Combine(Path.GetTempPath(), "not-made-yet", "cache");
                if (DiskRoom.Short(new[] { folder }, 5, d => 6L << 30) != null) throw new Exception("6 GB free held against a 5 GB need");
                var why = DiskRoom.Short(new[] { null, "", folder }, 5, d => 3L << 30);
                if (why == null || !why.Contains("3.0 GB free") || !why.Contains(folder)) throw new Exception("3 GB free not said: " + why);
                if (DiskRoom.Short(new[] { folder }, 5, d => null) != null) throw new Exception("a disk that can't be read stopped a run");
            });
            step("disk room: a folder linked to another disk is measured where it really is", () =>
            {
                var root = Path.Combine(Path.GetTempPath(), "ltl-linked-" + Guid.NewGuid().ToString("N")); string far = Path.Combine(root, "far"), link = Path.Combine(root, "near", "Videos");
                try
                {
                    Directory.CreateDirectory(far); Directory.CreateDirectory(Path.GetDirectoryName(link));
                    if (OperatingSystem.IsWindows()) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{far}\"") { UseShellExecute = false, CreateNoWindow = true }).WaitForExit();
                    else Directory.CreateSymbolicLink(link, far);
                    // (the temp folder may lie behind a link itself)
                    var want = DiskRoom.Real(far);
                    if (DiskRoom.Real(link) != want || DiskRoom.Real(Path.Combine(link, "a", "b")) != Path.Combine(want, "a", "b")) throw new Exception("not followed: " + DiskRoom.Real(link));
                    if (DiskRoom.Real(Path.Combine(far, "x")) != Path.Combine(want, "x")) throw new Exception("a plain folder changed");
                }
                finally { if (Directory.Exists(link)) Directory.Delete(link); if (Directory.Exists(root)) Directory.Delete(root, true); }
            });
            step("NVIDIA shader-heap warning in a game's log", () =>
            {
                // real lines from runs of 16 Dec 2026 (Popstar, VODKA 0.7.6) and a run that had the setting
                if (!HeapNote.LogSaysMissing("2026-12-15T21:00:00Z INFO larp_hle::settings: nvidia         shader heap: 512 MiB, the driver's default (`larp nv-profile` raises it)")
                    || !HeapNote.LogSaysMissing("WARN larp_gpu::nvprofile: NVIDIA driver profile: the shader heap setting is not set, and writing it needs administrator rights: run `larp nvprofile` as administrator once setting=0x001abc0f bit=0x40000000 why=\"NvAPI_DRS_SetSetting: status -137\"")
                    || HeapNote.LogSaysMissing("nvidia         shader heap: 2048 MiB, from the driver profile"))
                    throw new Exception("Game-log warning not told.");
            });
            step("fork recognised", () =>
            {
                Func<string, string> pre = t => Engine.PrefixIn(System.Text.Encoding.ASCII.GetBytes(t));
                if (pre("x\0ZZTOP_GAME_DIR\0y ZZTOP_GAME_DIR --execute NOPE_GAME_DIR") != "ZZTOP_" || pre("ZZTOP_GAME_DIR") != "" || pre("--execute MY_ZZTOP_GAME_DIRS") != "") throw new Exception("a fork's settings prefix is not read from its program");
                if (pre("--execute VISE_GAME_DIR\0VISE_GAME_DIR\0VISE_GAME_DIR\0ZZTOP_GAME_DIR") != "ZZTOP_" || pre("--execute VISE_GAME_DIR") != "VISE_") throw new Exception("the script host built into a game is taken for the game");
            });
            step("fork recognised: its built-in ultrawide add-on, with no pack", () =>
            {
                // (a program of this system: an .exe on Windows, an ELF program elsewhere; 1 MB at least, as Probe asks)
                var dir = Path.Combine(Path.GetTempPath(), "ltl-fork-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
                try
                {
                    Func<string, string, Engine> made = (name, words) =>
                    {
                        var b = new byte[(1 << 20) + 4096]; b[0] = 0x7F; b[1] = (byte)'E'; b[2] = (byte)'L'; b[3] = (byte)'F'; b[16] = 2;
                        var t = System.Text.Encoding.ASCII.GetBytes(words); Array.Copy(t, 0, b, 4096, t.Length);
                        var f = Path.Combine(dir, name + (Os.Name == "Linux" ? "" : ".exe")); File.WriteAllBytes(f, b);
                        // (on the window's thread a program's words are read in the background and the page drawn again: here they are read first)
                        ExeWords.Has(f, "uw-options.ini", true); ExeWords.Has(f, "ZZTOP_ULTRAWIDE", true); return Engine.Probe(f);
                    };
                    var with = made("zztop", "run --execute\0ZZTOP_GAME_DIR\0ignored.ZZTOP_ULTRAWIDEultrawide on\0ultrawide\\uw-options.ini\0");
                    if (with == null || with.Env != "ZZTOP_") throw new Exception("the fork was not recognised");
                    if (with.Ultrawide != "ZZTOP_ULTRAWIDE") throw new Exception("its ultrawide switch was not found: " + (with.Ultrawide ?? "none"));
                    // (a switch of another kind with the same start, as LMB's LARP_ULTRAWIDE_LETTERBOX, and no options file: no add-on)
                    var without = made("zzbox", "run --execute\0ZZTOP_GAME_DIR\0ZZTOP_NO_LETTERBOXZZTOP_ULTRAWIDE_LETTERBOX\0");
                    if (without == null || without.Ultrawide != null) throw new Exception("a fork without the add-on was given its switch");
                }
                finally { try { Directory.Delete(dir, true); } catch { } }
            });
            step("crash causes", () =>
            {
                Action<string, string> must = (rec, part) => { var c = Crash.Cause(rec) ?? "(none)"; if (!c.Contains(part)) throw new Exception($"expected '{part}', got '{c}'"); };
                must("display driver (Display 4101, 10:00:00): Display driver nvlddmkm stopped responding and has successfully recovered.", "driver reset");
                must("card at the end: 90% busy, the game held 16000 MB of video memory (98% of the card's 16303 MB)\nexception: 0x887a0005 in d3d12.dll (10:00:00)", "video memory ran out");
                must("exception: 0xc0000005 in nvwgf2umx.dll (10:00:00)", "the graphics driver (nvwgf2umx.dll) read or wrote");
                must("exception: 0xc0000005 in game-image-1.dll (10:00:00)", "the build's own code (game-image-1.dll)");
                // (the makers' upscaler files start with their names too: FSR's and DLSS's are not the driver)
                must("exception: 0xc0000005 in amd_fidelityfx_upscaler_dx12.dll (10:00:00)", "the upscaler (amd_fidelityfx_upscaler_dx12.dll)");
                must("exception: 0xc0000005 in nvngx_dlss.dll (10:00:00)", "the upscaler (nvngx_dlss.dll)");
                must("exception: 0xc0000005 in libxess.dll (10:00:00)", "the upscaler (libxess.dll)");
                must("exception: 0xc0000005 in amdxc64.dll (10:00:00)", "the graphics driver (amdxc64.dll)");
                must("exception: 0xc0000005 in atidxx64.dll (10:00:00)", "the graphics driver (atidxx64.dll)");
                must("windows memory at the end: 97% of the commit limit", "ran out of memory");
                must("last lines of the game's own output:\n  thread 'main' panicked at src/x.rs", "panic");
                must("the game's own crash report: nativ64: fatal SIGSEGV (11) at address 0x3e80005fa70, rip 0x794b360a0ac2\nlast lines of the game's own output:\n  nativ64: rip 0x794b360a0ac2", "read or wrote memory it must not (SIGSEGV), by its own crash report (it caught");
                {
                    var f = Path.Combine(Path.GetTempPath(), $"ltl-own-{Environment.ProcessId}.txt");
                    File.WriteAllLines(f, new[] { "[gfx] frame 5571", "nativ64: fatal SIGSEGV (11) at address 0x3e8, rip 0x7940", "nativ64: access violation: read of 0x3e8 (unreadable)", "nativ64: thread 388799 \"nativ64-run\"", "nativ64: rax 0xfffffffffffffffc", "nativ64: rip 0x7940" });
                    var r = Crash.OwnReport(new[] { f }); File.Delete(f);
                    if (r.Count != 3 || !r[0].Contains("fatal SIGSEGV") || !r[2].Contains("thread")) throw new Exception("a game's own crash report is not read right: " + string.Join(" | ", r));
                    if (Crash.OwnReport(new[] { "/nonexistent/x" }).Count != 0) throw new Exception("a missing log gave a crash report");
                }
                if (Crash.Cause("card at the end: 50% busy, the game held 8000 MB of video memory (49% of the card's 16303 MB)\nlast lines of the game's own output:\n  all fine") != null) throw new Exception("a cause without a sign");
            });
            step("build map", () =>
            {
                if (BuildMap.NumberName("larp_gpu::host: # fps, # ms/frame (# ms preparing: copies # ms # MB; # ms on the GPU; # ms copying back # MB)", 3) != "host: preparing") throw new Exception("name 3: " + BuildMap.NumberName("larp_gpu::host: # fps, # ms/frame (# ms preparing: copies # ms # MB; # ms on the GPU; # ms copying back # MB)", 3));
                if (BuildMap.NumberName("larp_gpu::host: # fps, # ms/frame (# ms preparing: copies # ms # MB; # ms on the GPU; # ms copying back # MB)", 1) != null) throw new Exception("fps taken for ms");
                if (BuildMap.NumberName("larp_gpu::host: # fps, # ms/frame (# ms preparing: copies # ms # MB; # ms on the GPU; # ms copying back # MB)", 5) != null) throw new Exception("MB taken for ms");
                var t = BuildMap.Table("ours", new Dictionary<string, Dictionary<string, double>> { ["ours"] = new Dictionary<string, double> { ["shadows"] = 6.0, ["prep"] = 3.0, ["same"] = 2.0 }, ["theirs"] = new Dictionary<string, double> { ["shadows"] = 4.0, ["prep"] = 5.0, ["same"] = 2.05 }, ["third"] = new Dictionary<string, double> { ["only-here"] = 1.0 } });
                if (t.Count != 2 || t[0].Metric != "shadows" || t[0].Best != "theirs" || Math.Abs(t[0].RefMs - 6) > 1e-9 || t[1].Best != "ours") throw new Exception("table: " + string.Join(", ", t.Select(r => r.Metric + ">" + r.Best)));
                if (Math.Abs(Analysis.Rhythm(new double[] { 1, 3, 5.02, 7, 11, 13 }) - 2) > 0.1 || Analysis.Rhythm(new double[] { 1, 1.7, 5, 6.1, 11, 19 }) != 0) throw new Exception("stutter rhythm");
                var etl = EtlRead.Parse(new[] {
                    "             ThreadName,  10,   game.exe (  77),      5, \"render\"",
                    "            ReadyThread,  100,   game.exe (  77),      6,   game.exe (  77),      5,       Unwait,               0,   8,      ",
                    "                CSwitch,  200,   game.exe (  77),      5,   16,   -1,        4000,      100,   other.exe (  9),      1,    0,   -1,         Waiting,        Executive,  NonSwap,      0,   0,   0,          0,    0,    0,     Utility,   Important",
                    "                CSwitch,  1200,   thief.exe (  8),      2,   16,   -1,        0,      0,   game.exe (  77),      5,    0,   -1,         Ready,        Executive,  NonSwap,      0,   0,   0,          0,    0,    0,     Utility,   Important",
                    "                CSwitch,  3200,   game.exe (  77),      5,   16,   -1,        2000,      2000,   thief.exe (  8),      2,    0,   -1,         Waiting,        Executive,  NonSwap,      0,   0,   0,          0,    0,    0,     Utility,   Important",
                    "               DiskRead,  3300,   game.exe (  77),      5,   3, 0xffff, 0x1f0, 0x00100000,         5000,        1, 0x060043,         164,       3, Original, 0xffffc1, \"E:\\g\\world.pak\"" }, "game.exe");
                if (!etl.Contains("wait,5,render,thread 6,3.9,1") || !etl.Contains("stolen,thief.exe,1,2.0") || !etl.Contains("file,E:\\g\\world.pak,1,1.00,5.0,5.0") || !etl.Any(l => l.StartsWith("thread,5,render,1.0,"))) throw new Exception("recording lists: " + string.Join(" / ", etl));
                {   // the Linux recorder's file: "game" waits 2 ms for "other", runs 1 ms, is pushed off for 3 ms by a thread of the kernel, and reads 4096 bytes in 5 ms
                    var by = new List<byte>(); Action<object[]> num = v => { foreach (var o in v) by.AddRange(o is ulong u ? BitConverter.GetBytes(u) : o is int i ? BitConverter.GetBytes(i) : o is ushort h ? BitConverter.GetBytes(h) : (byte[])o); };
                    Func<string, int, byte[]> txt = (s, n) => { var b = new byte[n]; System.Text.Encoding.ASCII.GetBytes(s).CopyTo(b, 0); return b; };
                    Action<int, int, object[]> rec = (type, misc, v) => { int at = by.Count; num(new object[] { type, (ushort)misc, (ushort)0 }); num(v); int n = by.Count - at; by[at + 6] = (byte)n; by[at + 7] = (byte)(n >> 8); };
                    Action<int, int, int, string> comm = (misc, pid, tid, n) => rec(3, misc, new object[] { pid, tid, txt(n, 16), pid, tid, 0ul, 0, 0, 0ul });
                    Action<int, double, int, int, object[]> ev = (kind, ms, pid, tid, v) => rec(9, 0, new object[] { (ulong)kind, 0ul, pid, tid, (ulong)((ms + 1) * 1e6), 0, 0 }.Concat(v).ToArray());
                    Func<int, int, int, object[]> sw = (from, state, to) => new object[] { 0ul, 60, txt("", 24), from, 0, (ulong)state, txt("", 16), to };
                    num(new object[] { txt("PERFILE2", 8), 16ul }); string[] kinds = { "cpu-clock", "sched:sched_switch", "sched:sched_waking", "raw_syscalls:sys_enter", "raw_syscalls:sys_exit", "filemap:mm_filemap_add_to_page_cache" };
                    for (int i = 0; i < kinds.Length; i++) { rec(64, 0, new object[] { 0, 8, (ulong)i }); rec(78, 0, new object[] { 2ul, (ulong)i, txt(kinds[i], 48) }); }
                    Action<ulong, string> map = (off, n) => rec(10, 0, new object[] { 7, 7, 0ul, 4096ul, off, 0, 0, 0ul, 0ul, 1, 2, txt(n, 16), 7, 7, 0ul, 0, 0, 0ul }); map(0, "ltl-game"); map(5 << 12, "/g/world.pak");
                    comm(2, 7, 7, "game"); comm(2, 7, 8, "other"); comm(1, 3, 3, "kworker/3:1");
                    ev(1, 0, 7, 7, sw(7, 1, 8)); ev(2, 2, 7, 8, new object[] { 40, txt("", 24), 7, 0, 0 }); ev(1, 2, 7, 8, sw(8, 1, 7)); ev(0, 2.5, 7, 7, new object[] { 0ul }); ev(1, 3, 7, 7, sw(7, 0, 3)); ev(1, 6, 3, 3, sw(3, 1, 7));
                    ev(3, 7, 7, 7, new object[] { 24, txt("", 8), 17ul, 5ul }); ev(5, 8, 7, 7, new object[] { 40, txt("", 8), 1ul, 0ul, 0ul, 0, 0 }); ev(4, 12, 7, 7, new object[] { 24, txt("", 8), 17ul, 4096ul });
                    var pf = Lab.R("selftest.perf"); File.WriteAllBytes(pf, by.ToArray()); var read = PerfData.Read(pf, "game"); File.Delete(pf);
                    foreach (var want in new[] { "wait,7,game,other,2.0,1", "stolen,Linux (kworker),1,3.0", "file,/g/world.pak,1,0.00,5.0,5.0", "thread,7,game,1.0,2.0,3.0" }) if (!read.Threads.Contains(want)) throw new Exception("Linux recording: no \"" + want + "\" in " + string.Join(" / ", read.Threads));
                    if (!read.Cpu.Single().StartsWith("game (7), 1, 100.000,")) throw new Exception("Linux recording: " + string.Join(" / ", read.Cpu));
                }
                {   // memory taken and given back: a range kept free becomes memory in two parts, one block is moved, one is given back in its middle, the heap grows
                    var m = new MemoryBlocks(); const ulong page = 4096, a = 0x10000000, b = 0x20000000, c = 0x30000000; long pages(string who) => m.Places.Where(p => p.Site == who).Sum(p => p.Held) / 4096;
                    m.Map(a, 100 * page, false, "keeps"); if (m.Now != 0) throw new Exception("memory: a range only kept free counted as memory");
                    m.Rights(a, 10 * page, true, "x"); m.Rights(a + 5 * page, 10 * page, true, "y"); m.Map(b, 8 * page - 1, true, "x"); m.Unmap(b + 2 * page, 3 * page); m.Move(b, 2 * page, c, 6 * page, "z"); m.Heap(0x1000, "h"); m.Heap(0x4000, "h"); m.Heap(0x3000, "h"); m.Rights(0x7000000, page, true, "file");
                    var said = $"x {pages("x")}, y {pages("y")}, z {pages("z")}, heap {pages("h")}, not seen before {pages("file")}, now {m.Now / 4096}, most {m.Most / 4096}"; if (said != "x 13, y 5, z 6, heap 2, not seen before 0, now 26, most 27") throw new Exception("memory: " + said);
                }
                {   // frame generation: starts of new frames twice as far apart as frames shown give it away; a plain run does not
                    var pres = Enumerable.Repeat(17.0, 300).ToList(); var sim2 = Enumerable.Repeat(34.0, 150).ToList(); var sim1 = Enumerable.Repeat(34.0, 300).ToList(); var pres1 = Enumerable.Repeat(34.0, 300).ToList();
                    if (FrameGen.FromPresents(pres, sim2, 300) == null || FrameGen.FromPresents(pres1, sim1, 300) != null || FrameGen.FromLog(new[] { "frame generation by DLSS available: at most 5 generated (6x)" }) != null || FrameGen.FromLog(new[] { "frame generation by DLSS at the start, 1 generated to each frame (2x)" }) == null || FrameGen.FromLog(new[] { "DLSS frame generation: multi frame generation unlock (up to 4x on RTX 40) on=false" }) != null || FrameGen.FromLog(new[] { "settings frame_generation = 2x (now default)" }) != null) throw new Exception("frame generation: a wrong verdict");
                }
                {   // the build's own pass timer: two reports averaged, a kind missing from one counts 0 there
                    var cl = new[] { "2026-01-01T00:00:01Z  INFO larp_gpu::cardzones: the card's time by what ran (LARP_CARD_TIMES), per frame over 60 frames: graphics queue 20.00 ms in 50 kinds, compute queue 4.00 ms in 9 kinds, 0.0 marks not taken (list full); the heaviest as ms a frame (stretches a frame, the longest stretch in ms): rt shadows 6.000 (1.0, 7.500); upscaler 2.000 (1.0, 2.100); the draws of all pipelines by their last stage's program (the pixel program where there is one), the heaviest thirty of 3 as ms a frame: ps1 1.000",
                        "2026-01-01T00:00:02Z  INFO larp_gpu::cardzones: the card's time by what ran (LARP_CARD_TIMES), per frame over 60 frames: graphics queue 22.00 ms in 50 kinds, compute queue 4.00 ms in 9 kinds, 0.0 marks not taken (list full); the heaviest as ms a frame (stretches a frame, the longest stretch in ms): rt shadows 8.000 (1.0, 9.000)" };
                    var cr = CardTimes.Read(cl, null); if (cr.Lines != 2 || Math.Abs(cr.Graphics - 21) > 1e-9 || cr.Kinds[0].Name != "rt shadows" || Math.Abs(cr.Kinds[0].Ms - 7) > 1e-9 || Math.Abs(cr.Kinds[1].Ms - 1) > 1e-9 || cr.Kinds[0].Longest != 9) throw new Exception("card times: wrong sums");
                }
                { var hd = Lab.R("selftest-hot"); Directory.CreateDirectory(Path.Combine(hd, "crates", "a-b", "src")); File.WriteAllText(Path.Combine(hd, "crates", "a-b", "src", "m.rs"), "fn y() {}\nimpl S { pub fn x(&self) {\n  if t { 1 }\n}\n}\n"); var hb = HotSpots.Body(hd, "a_b::m::S::x"); Directory.Delete(hd, true); if (hb != "fnx(&self){ift{1}}") throw new Exception("hot spots: function text read as " + hb); }
                { var el = EtlRead.Parse(new[] { "CSwitch, 1000, larp.exe (5), 7, 8, 0, 3000, 0, Idle (0), 0, 0, 0, Waiting, 0, 0", "ReadyThread, 1990, Idle (0), 0, larp.exe (5), 7", "CSwitch, 2000, larp.exe (5), 7, 8, 0, 1000, 0, Idle (0), 0, 0, 0, Waiting, 0, 0" }, "larp.exe"); if (!el.Any(l => l.StartsWith("timer,7,"))) throw new Exception("lost wake-ups: a wake by a timer was not counted: " + string.Join(" / ", el)); }
                // A fork shipped as <release>\Larp\bin\larp.exe is named after its release folder, not "Larp": two such forks added from
                // their own folders must not become one build in the menu.
                { var bd = Lab.R("selftest-names"); var b1 = Path.Combine(bd, "LarpCity-1.3.1", "Larp", "bin"); var b2 = Path.Combine(bd, "funk-larp", "Larp", "bin"); Directory.CreateDirectory(b1); Directory.CreateDirectory(b2); File.WriteAllText(Path.Combine(b1, "larp.exe"), ""); File.WriteAllText(Path.Combine(b2, "larp.exe"), "");
                  string n1 = U.BuildName(b1), n2 = U.BuildName(b2), n3 = U.BuildName(@"E:\x\Data\Builds\popstar-rr\Larp\bin"); Directory.Delete(bd, true);
                  if (n1 != "LarpCity-1.3.1" || n2 != "funk-larp" || n3 != "popstar-rr") throw new Exception($"build names: {n1}, {n2}, {n3}"); }
                { var inf = Lab.R("selftest.ini"); File.WriteAllLines(inf, new[] { "; note", "[picture]", "upscaler = default" }); Ini.Set(inf, "upscaler = dlss-rr; frame_rate=60", null); var il = File.ReadAllLines(inf); File.Delete(inf); if (il.Length != 4 || il[2] != "upscaler = dlss-rr" || il[3] != "frame_rate = 60") throw new Exception("settings file: written as " + string.Join(" / ", il)); }
                try { U.Pretty("(source)"); U.Pretty("-"); } catch (Exception e) { throw new Exception("U.Pretty with no words: " + e.Message); }
                if (QueueCheck.NearMiss("PRELOAD_MINUTE") != "PRELOAD_MINUTES" || QueueCheck.NearMiss("VICTROY_UPSCALER") != "VICTORY_UPSCALER" || QueueCheck.NearMiss("LARP_UPSCALER") != null || QueueCheck.NearMiss("XYZZY_THING") != null) throw new Exception("QueueCheck.NearMiss: typos of Test Lab keys and prefixes");
                if (!BuildVersion.Newer("larpsandwich-0.2.0", "larpsandwich-native-0.1.9", null) || BuildVersion.Newer("larpsandwich-native-0.1.9", "larpsandwich-0.2.0", null) || !BuildVersion.Newer("vodka-0.7.0", "vodka-0.6.3", null) || BuildVersion.Newer("vodka-0.6.3", "vodka-0.7.0", null) || !BuildVersion.Newer("dilih-1.4", "dilih-1.3.2", null) || !BuildVersion.Newer("frontier-rc12.1", "frontier-rc11.2", null) || !BuildVersion.Newer("dilih-1.4", "dilih-1.3-rc4", null) || !BuildVersion.Newer("dilih-1.3", "dilih-1.3-rc4", null) || BuildVersion.Newer("dilih-1.3-rc4", "dilih-1.3", null) || !BuildVersion.Newer("dilih-1.3-rc5", "dilih-1.3-rc4", null) || BuildVersion.Newer("larpception-1.2.0-rea-super3", "larpception-1.2.0", null) || !BuildVersion.Newer("darner-2026.12.12.03", "darner-2026.12.11.02", null) || BuildVersion.Newer("popstar-2026.12.09.1", "popstar-rr", null) || BuildVersion.Newer("popstar-rr-plus", "popstar-rr", null) || BuildVersion.Newer("legend-0.2.1", "vodka-0.2.0", null)) throw new Exception("build versions: a wrong order"); { Func<string, DateTime?> rel = n => n == "bandaid-1.0.7" ? new DateTime(2026, 12, 9) : n == "bandaid-0.0.4" ? new DateTime(2026, 12, 18) : n == "vodka-0.7.6" ? new DateTime(2026, 12, 15, 10, 0, 0) : n == "vodka-0.7.7" ? new DateTime(2026, 12, 15, 20, 0, 0) : (DateTime?)null; if (!BuildVersion.Newer("bandaid-0.0.4", "bandaid-1.0.7", rel) || BuildVersion.Newer("bandaid-1.0.7", "bandaid-0.0.4", rel) || !BuildVersion.Newer("vodka-0.7.7", "vodka-0.7.6", rel) || !BuildVersion.Newer("bandaid-1.0.7", "bandaid-0.0.4", null)) throw new Exception("build versions: a restarted numbering is not ordered by release"); } if (!SettingsInfo.IsCommon("LARP_FRAME_RATE") || !SettingsInfo.IsCommon("LARP_UPSCALER") || !SettingsInfo.IsCommon("LARP_RESOLUTION") || SettingsInfo.IsCommon("LARP_CORES") || SettingsInfo.IsCommon("LARP_MESH_WARM")) throw new Exception("play settings: the common settings are not told from a build's inner switches"); if (SettingsInfo.Of("LARP_RT_ULTRA", null).Label != "Extra ray tracing (RT Ultra)" || SettingsInfo.Of("LARP_FRAME_GENERATION", null).Default != "off" || SettingsInfo.Of("LARP_FRAME_GENERATION", null).Label != "Frame generation" || SettingsInfo.Of("LARP_FRAME_GENERATOR", null).Label != "Frame generator" || SettingsInfo.Of("LARP_DLSS_RR_PRESET", null).Label != "Ray Reconstruction preset" || SettingsInfo.Of("LARP_DLSS_PRESET", null).Label != "DLSS preset" || SettingsInfo.Of("LARP_HDR_PEAK_NITS", null).Label != "HDR peak brightness" || SettingsInfo.Of("LARP_HDR", null).Kind != "bool") throw new Exception("play settings: a Picture setting is named wrong");if (!Engine.Victory.Args(null, new[] { "--", "-skipToIIS", "--console", "series-s" }).EndsWith("--execute --console series-s -- -skipToIIS")) throw new Exception("arguments: --console after a launcher's \"--\" goes to the game, not the program");
                {   // the guard on our own build: a drop past the allowance is worse, a gap inside it is ok
                    var gw = Guard.Higher("fps", 36.0, 37.5, 0.75); var go = Guard.Higher("fps", 37.2, 37.5, 0.75); var gs = Guard.Lower("stutters", 4, 0, 1);
                    if (gw.Verdict != "worse" || go.Verdict != "ok" || gs.Verdict != "worse" || !Guard.Overall(new[] { go, Guard.Lower("stutters", 0, 0, 1) }).StartsWith("ok") || !Guard.Overall(new[] { gw }).StartsWith("worse")) throw new Exception("guard: a wrong verdict");
                }
                {   // the storage limit: the oldest go first, the run's own stay, and what cannot fit is refused
                    var d0 = new DateTime(2026, 1, 1); var fs = new List<Tuple<string, long, DateTime>> { Tuple.Create("old.etl", 4L << 30, d0), Tuple.Create("mid.etl", 4L << 30, d0.AddDays(1)), Tuple.Create("mine.etl", 1L << 30, d0.AddDays(2)) };
                    var del = Captures.ToDelete(fs, 10L << 30, 3L << 30, 100L << 30, 15L << 30, f => f == "mine.etl", out bool fits); if (!fits || del.Count != 1 || del[0] != "old.etl") throw new Exception("storage limit: oldest first");
                    Captures.ToDelete(fs, 10L << 30, 11L << 30, 100L << 30, 15L << 30, null, out fits); if (fits) throw new Exception("storage limit: over the limit must not fit");
                    Captures.ToDelete(new List<Tuple<string, long, DateTime>>(), 10L << 30, 2L << 30, 16L << 30, 15L << 30, null, out fits); if (fits) throw new Exception("storage limit: a nearly full drive must not fit");
                }
                var chg = BuildMap.Changes(new Dictionary<string, double> { ["host: reflections"] = 3.0, ["x"] = 2.0 }, new Dictionary<string, double> { ["host: reflections"] = 4.5, ["x"] = 2.01 }, new[] { "- Reworked the reflection pass for quality", "- Fixed audio crackle" });
                if (chg.Count != 1 || Math.Abs(chg[0].ChangeMs - 1.5) > 1e-9 || chg[0].Notes.Count != 1 || !chg[0].Notes[0].Contains("reflection")) throw new Exception("changes");
                if (BuildMap.Page("ours", t, new Dictionary<string, Tuple<string, double>> { ["ours"] = Tuple.Create("a", 30.0), ["theirs"] = Tuple.Create("b", 29.0) }).Count < 10) throw new Exception("page");
            });
            step("settings explorer verdict", () =>
            {
                var cpu = Agent.ExploreVerdict(new List<Tuple<string, double[]>> { Tuple.Create("0.3333", new[] { 30.5, 30.9 }), Tuple.Create("0.6667", new[] { 30.0, 30.4 }) });
                if (!Convert.ToString(cpu["held_back_by"]).StartsWith("The CPU") || !Convert.ToString(cpu["verdict"]).StartsWith("NOT ENOUGH RUNS")) throw new Exception("cpu: " + cpu["held_back_by"]);
                var card = Agent.ExploreVerdict(new List<Tuple<string, double[]>> { Tuple.Create("1280x720", new[] { 60.0, 61.0, 60.5 }), Tuple.Create("2560x1440", new[] { 30.0, 30.4, 30.2 }) });
                if (!Convert.ToString(card["held_back_by"]).StartsWith("The graphics card") || !Convert.ToString(card["verdict"]).StartsWith("REAL")) throw new Exception("card: " + card["held_back_by"] + " / " + card["verdict"]);
                var noise = Agent.ExploreVerdict(new List<Tuple<string, double[]>> { Tuple.Create("on", new[] { 30.0, 31.0, 30.5 }), Tuple.Create("off", new[] { 30.4, 30.8, 30.6 }) });
                if (!Convert.ToString(noise["verdict"]).StartsWith("NOISE") || noise.ContainsKey("held_back_by")) throw new Exception("noise: " + noise["verdict"]);
            });
            step("radeon gpu profiler", () =>
            {
                var a = Rgp.Args(@"C:\g\victory.exe", @"C:\r\x.rgp");
                if (a != "--mode profiling --process \"victory\" --output \"C:\\r\\x.rgp\" --rgp-capture-mode frame") throw new Exception("CLI arguments: " + a);
                if (!RunTools.KeysFor("RGP").Contains("RGP=1") || !RunTools.ToolKey.IsMatch("RGP=1")) throw new Exception("queue key");
                if (RunTools.SetName(new[] { "RGP", "PIX", "WPR" }) != "WPR + PIX + RGP") throw new Exception("tool set order");
                if (!RunTools.IsCapture("rgp") || RunTools.Offered("rgp") != Rgp.CardIsAmd()) throw new Exception("offered only with an AMD card");
                if (!System.Text.RegularExpressions.Regex.IsMatch("https://gpuopen.com/download/RadeonDeveloperToolSuite-2026-10-02-1872.zip", Tools.Every.First(t => t.Id == "rgp").LinkPattern)) throw new Exception("download link pattern");
            });
            step("Linux and Windows results are kept apart", () =>
            {
                string id = Guid.NewGuid().ToString("N"), win = "selftest-win-" + id, old = "selftest-old-" + id, lin = "selftest-lin-" + id;
                try
                {
                    File.WriteAllText(Lab.R(win + "-tools.txt"), "set=\r\nos=Windows\r\n"); File.WriteAllText(Lab.R(old + "-tools.txt"), "set=\r\n"); File.WriteAllText(Lab.R(lin + "-tools.txt"), "set=\r\nos=Linux\r\n");
                    if (RunTools.Of(win) != "" || RunTools.Of(old) != "") throw new Exception("a Windows run, or one from before 3.0, left its board");
                    if (RunTools.Of(lin) != RunTools.PlainOn("Linux") || RunTools.Shown(RunTools.Of(lin)) == RunTools.Shown("")) throw new Exception("a Linux run is on Windows' board");
                    if (!(RunTools.Mismatch(RunTools.Of(lin), RunTools.Of(win)) ?? "").Contains("Linux")) throw new Exception("a comparison does not name the systems");
                    RunKind Kind(string l) => new RunKind { Label = l, Work = "v1/spin", Console = "Series X", Method = "PresentMon", Tools = RunTools.Of(l) };
                    if (RunKind.Differ(new[] { Kind(win), Kind(old) }) != null) throw new Exception("two Windows runs called different");
                    if (RunKind.Differ(new[] { Kind(win), Kind(lin) }) == null || Kind(win).Key == Kind(lin).Key) throw new Exception("a Linux and a Windows run called alike");
                }
                finally { foreach (var l in new[] { win, old, lin }) File.Delete(Lab.R(l + "-tools.txt")); RunTools.ResetCache(); }
            });
            step("env block", () => { var b = EnvBlock.With(new Dictionary<string, string> { ["VICTORY_X"] = "1" }); if (!b.Contains("VICTORY_X=1")) throw new Exception("bad"); });
            step("frame gen log, runtimes", () =>
            {
                var label = "selftest-fg-" + Guid.NewGuid().ToString("N");
                var capture = Lab.R(label + "-presentmon.csv");
                var gameLog = Lab.R(label + "-ztrx.log");
                try
                {
                    File.WriteAllText(capture, "MsBetweenPresents,MsBetweenSimulationStart");
                    File.WriteAllText(gameLog, "frame generation: 1 generated to each frame");
                    if (FrameGen.Check(label) == null || !RunTools.Of(label).Contains(RunTools.GenFrames))
                        throw new Exception("Empty capture suppressed the frame generation marker");
                }
                finally { File.Delete(capture); File.Delete(gameLog); File.Delete(FrameGen.Marker(label)); }
                if (FrameGen.FromLog(new[] { "frame generation: 1 generated to each frame" }) == null) throw new Exception("active frame gen missed");
                if (FrameGen.FromLog(new[] { "frame generation available: up to 3x", "frame generation: off" }) != null) throw new Exception("inactive frame gen flagged");
                if (Runtimes.ComponentsFor(new Card { Vendor = "amd" }) != "D3D12,FSR,SDL3") throw new Exception("amd components");
                if (Runtimes.ComponentsFor(new Card { Vendor = "nvidia" }) != "D3D12,DLSS,Streamline,SDL3") throw new Exception("nvidia components");
                var rdir = Path.Combine(Lab.Root, "selftest-rt"); Directory.CreateDirectory(Path.Combine(rdir, "scripts"));
                var rexe = Path.Combine(rdir, "vodka.exe"); File.WriteAllText(rexe, ""); File.WriteAllText(Path.Combine(rdir, "scripts", "get-runtimes.ps1"), "");
                if (Os.Name == "Linux" ? Runtimes.ScriptOf(rexe) != null || Runtimes.Missing(rexe) : Runtimes.ScriptOf(rexe) == null || !Runtimes.Missing(rexe)) throw new Exception("missing D3D12Core not detected");
                Directory.CreateDirectory(Path.Combine(rdir, "D3D12")); File.WriteAllText(Path.Combine(rdir, "D3D12", "D3D12Core.dll"), "");
                if (Runtimes.Missing(rexe)) throw new Exception("present D3D12Core flagged missing");
                // (the game is told where its downloaded upscaler files are, as its own launcher tells it: only the folders that hold their file)
                Directory.CreateDirectory(Path.Combine(rdir, "dlss")); File.WriteAllText(Path.Combine(rdir, "dlss", "nvngx_dlss.dll"), ""); Directory.CreateDirectory(Path.Combine(rdir, "fsr"));
                var told = string.Join(";", Runtimes.Folders(rexe, "LARP_").Select(kv => kv.Key + "=" + kv.Value));
                if (told != (Os.Name == "Linux" ? "" : "LARP_DLSS_PATH=" + Path.Combine(rdir, "dlss"))) throw new Exception("the folders of a build's runtimes: " + told);
                // (a download that stopped after DirectX, or a card of another maker since: the card's own upscaler is still to be fetched)
                // (the parts reach the script as names of their own, only those it knows; found with Tequila 1.0.0 on 30 Dec 2026)
                string told2(string text) => Runtimes.Command(text, "C:\\it's here\\get-runtimes.ps1", "D3D12,DLSS,SDL3"); const string begins = "& 'C:\\it''s here\\get-runtimes.ps1' -Components ", ends = "; if (-not $?) { exit 1 }";
                foreach (var (text, want) in new[] { ("param([string[]]$Components = @('D3D12'))", "'D3D12','DLSS','SDL3'"), ("param($Components)", "'D3D12','DLSS','SDL3'"), ("param([string]$Components = 'D3D12')", "'D3D12,DLSS,SDL3'"),
                    ("<#\n.PARAMETER Components\n#>\nparam(\n    [ValidateSet('D3D12', 'DLSS', 'FSR')]\n    [string[]]$Components = @('D3D12', 'DLSS'),\n    [switch]$Force\n)\nforeach ($c in ($Components | Select-Object -Unique)) {", "'D3D12','DLSS'") })
                    if (told2(text) != begins + want + ends) throw new Exception("what a build's script is told: " + told2(text));
                const string fetches = "param([string[]]$Components = @('D3D12','FSR','DLSS','XeSS'))";
                if (!Runtimes.LacksUpscaler(fetches, new[] { rdir }, "amd")) throw new Exception("an AMD card without the FSR files: not noticed");
                if (Runtimes.LacksUpscaler(fetches, new[] { rdir }, "nvidia")) throw new Exception("DLSS files that are there: taken as missing");
                if (Runtimes.LacksUpscaler("param($Components = @('D3D12'))", new[] { rdir }, "amd")) throw new Exception("a build whose script has no FSR: asked for it");
                File.WriteAllText(Path.Combine(rdir, "fsr", "amd_fidelityfx_loader_dx12.dll"), "");
                if (Runtimes.LacksUpscaler(fetches, new[] { rdir }, "amd")) throw new Exception("FSR files that are there: taken as missing");
                if (Runtimes.LacksUpscaler(fetches, new[] { rdir }, "")) throw new Exception("an unknown card: asked for an upscaler");
                Directory.Delete(rdir, true);
            });
            step("analysis: the card timer's parts, the upload traffic, the files read and a card crash each have their category (what has none lands in Setup)", () =>
            {
                foreach (var (title, want) in new[] { ("Where the card's time goes (the Lab's card timer)", "Graphics card"), ("Where the card's time goes, pass by pass", "Graphics card"), ("The card's time by the game's own passes (Lab hook)", "Graphics card"),
                    ("What the card was given (Lab's card timer)", "Graphics card"), ("Stutters and what happened in them (Lab's card timer)", "Frames"), ("Upload traffic: data loaded while timed", "Inside the frame"),
                    ("Files the game read", "Memory and disk"), ("The graphics card crashed", "Problems"), ("Where the frame's time goes (PresentMon)", "Frames"), ("Graphics card counters", "Graphics card"),
                    ("How it was started", "Setup"), ("This PC at the time", "Setup"), ("Loading and the shader cache", "Setup"), ("Windows settings that matter", "Setup"), ("How it was built", "Setup") })
                    if (Analysis.CategoryOf(title) != want) throw new Exception($"\"{title}\" is in {Analysis.CategoryOf(title)}, not {want}");
            });
            step("a run's last line in the events says how it ended once (not \"done (done (...))\")", () =>
            {
                var l = Runner.DoneLine("a-r1", "done (external: timed by PresentMon from 117 s, 02:22 in all)");
                if (l != "done: a-r1 (external: timed by PresentMon from 117 s, 02:22 in all)") throw new Exception(l);
                if (Runner.DoneLine("b", "not run: no game") != "done: b (not run: no game)") throw new Exception(Runner.DoneLine("b", "not run: no game"));
            });
        }
    }
}
