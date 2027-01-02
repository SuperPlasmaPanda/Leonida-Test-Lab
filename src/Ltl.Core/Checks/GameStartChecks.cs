// What Play and the shader warm-up start a build with: the whole of it for each kind of build, and that the two differ only where meant
// (they were two copies that had drifted apart).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Ltl
{
    static class GameStartChecks
    {
        // What a warm-up leaves out or adds on purpose (StartFor): the save, the intros, the window and its shape, the fps panels; the game's folder by name.
        const string Meant = @"_(DATA_DIR|SAVE_DIR|SKIP_BINK|KEYS|WINDOW|OUTPUT|ULTRAWIDE|RESOLUTION|ASPECT|PERF_OVERLAY|HUD_SPECS|PERF_ALERTS|GAME_DIR)$";

        internal static void Run(Action<string, Action> step)
        {
            static void Must(bool ok, string what) { if (!ok) throw new Exception(what); }
            step("Play and the shader warm-up: every setting, argument and folder", () =>
            {
                var id = "selftest-start-" + Guid.NewGuid().ToString("N").Substring(0, 8); var root = Path.Combine(Path.GetTempPath(), id); var made = new List<string>();
                try
                {
                    KnownBuild build(string name, string exe, string words, string args, params string[] settings)
                    {
                        var dir = Path.Combine(root, name); var bin = Path.Combine(dir, "bin"); Directory.CreateDirectory(bin); var f = Path.Combine(bin, exe);
                        // (a program of this system, 1 MB at least: how a fork is recognised)
                        var b = new byte[(1 << 20) + 4096]; b[0] = 0x7F; b[1] = (byte)'E'; b[2] = (byte)'L'; b[3] = (byte)'F'; b[16] = 2; var t = Encoding.UTF8.GetBytes(words); Array.Copy(t, 0, b, 4096, t.Length); File.WriteAllBytes(f, b);
                        foreach (var w in new[] { "uw-options.ini", "LARP_ULTRAWIDE" }) ExeWords.Has(f, w, true);
                        made.Add(id + name); return new KnownBuild { Name = id + name, Dir = dir, Exe = f, Args = args, Settings = settings };   // (no folder of its own, as a preset: its cache goes by its name)
                    }
                    void mine(KnownBuild k, params string[] lines) { var f = PlaySets.FileOf(k.Name); Directory.CreateDirectory(Path.GetDirectoryName(f)); File.WriteAllLines(f, lines); }
                    // (the Lab's own environment: settings of builds in it never reach one)
                    var from = new Dictionary<string, string> { ["PATH"] = "p", ["LARP_SHELL"] = "1", ["VICTORY_SHELL"] = "1", ["MYPACK_SHELL"] = "1", ["MYPACK_WINDOW"] = "small", ["SCCACHE_DIR"] = "s" };
                    void Is(string what, KnownBuild k, Engine kind, bool skip, string play, string warm, string args, string dir)
                    {
                        string said(GameStart g) => string.Join(" ", g.Set.Where(kv => !Engine.OwnPanels.Any(p => kv.Key.EndsWith("_" + p))).OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + "=" + kv.Value)).Replace(Path.Combine(Lab.Cache, k.Name), "{cache}").Replace(Lab.MySave, "{save}").Replace(root, "{root}");
                        var p = GameStart.Of(k, StartFor.Play, "series-x", from, skip, () => "DP-1", kind); var w = GameStart.Of(k, StartFor.WarmUp, null, from, skip, () => "DP-1", kind);
                        Must(said(p) == play, $"{what}, Play: {said(p)}\nnot {play}");
                        // (the game's folder is this PC's own)
                        foreach (var key in new[] { "VICTORY_GAME_DIR", w.Kind.Env + "GAME_DIR" }) Must(w.Set.TryGetValue(key, out var g) && g == Lab.GameDir, what + ", the warm-up has no " + key);
                        foreach (var key in w.Set.Keys.Where(x => x.EndsWith("GAME_DIR")).ToList()) w.Set.Remove(key); Must(said(w) == warm, $"{what}, the warm-up: {said(w)}\nnot {warm}");
                        var gameFile = Path.Combine(Lab.GameDir ?? "", "game_scarlett_master.exe"); Must(p.Args == args.Replace("{gamefile}", gameFile) && p.Dir == k.Dir && p.Program == k.Exe, $"{what}: {p.Program} {p.Args} in {p.Dir}");
                        Must(w.WarmArgs("preload x") && w.Args == "preload x" && w.Dir == (dir ?? Path.GetDirectoryName(k.Exe)), $"{what}, the warm-up: {w.Args} in {w.Dir}");
                        foreach (var key in p.Env.Keys.Union(w.Env.Keys)) { p.Env.TryGetValue(key, out var x); w.Env.TryGetValue(key, out var y); Must(x == y || Regex.IsMatch(key, Meant), $"{what}: Play and its warm-up differ in {key}: {x ?? "none"}, {y ?? "none"}"); }
                        foreach (var g in new[] { p, w }) { Must(g.Env["PATH"] == "p" && g.Env["SCCACHE_DIR"] == "s" && !g.Env.ContainsKey("VICTORY_SHELL") && !g.Env.ContainsKey(g.Kind.Env + "SHELL"), what + ": the Lab's own environment"); Must(!g.Env.Values.Contains(""), what + ": an empty setting is passed"); }
                        Must(Engine.OwnPanels.All(x => p.Env["VICTORY_" + x] == "0") && !w.Env.Keys.Any(x => x.EndsWith("_PERF_OVERLAY")), what + ": the build's own panels");
                        var psi = p.Info(); Must(psi.Environment.Count == p.Env.Count && p.Env.All(kv => psi.Environment[kv.Key] == kv.Value) && psi.WorkingDirectory == k.Dir && !psi.UseShellExecute, what + ": what is started is not what was worked out");
                        Must(w.Block() == string.Concat(w.Env.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase).Select(kv => kv.Key + "=" + kv.Value + "\0")) + "\0", what + ": the block of the warm-up");
                        Must(p.Passed().All(l => p.Ours(l)) && p.Passed().Count == p.Env.Keys.Count(p.Ours), what + ": the settings told in the play log");
                    }
                    const string fork = "--execute\0LARP_GAME_DIR\0ultrawide\\uw-options.ini\0x LARP_ULTRAWIDE\0VICTORY_SKIP_BINK\0"; string ext = OperatingSystem.IsWindows() ? ".exe" : "";

                    Is("a VIctory build", build("one", "victory.exe", "", "--console series-s -- -skipToIIS", "VICTORY_FRAME_RATE=60", "LARP_OTHER=1", "SPEED=3"), null, true,
                        "LOCALAPPDATA={cache} VICTORY_DATA_DIR={save} VICTORY_FRAME_RATE=60", "LOCALAPPDATA={cache} VICTORY_FRAME_RATE=60", "run \"{gamefile}\" --console series-x --execute -- -skipToIIS", null);

                    // (the launcher's options.ini, then the saved settings, then the person's own: the later wins, an empty one is not passed)
                    var k2 = build("two", "madeup" + ext, fork, "--x", "LARP_RESOLUTION=2560x1440", "VICTORY_FOO=2", "LARP_BAR=", "VICTORY_BAR=3", "LARP_GONE=1");
                    File.WriteAllLines(Path.Combine(k2.Dir, "options.ini"), new[] { "frame_rate = 60", "upscaler=fsr ; x", "resolution=1920x1080", "frame_rate=30", "rr_model=default" });
                    mine(k2, "# x", "LARP_UPSCALER=xess", "LARP_GONE=", "XCL_NO=1", "INI:motion_blur=off", "LARP_DATA_DIR=" + Path.Combine(root, "copy"));
                    var both = "LARP_BAR=3 {0}LARP_FOO=2 LARP_FRAME_RATE=60 LARP_RESOLUTION=2560x1440 {1}LARP_UPSCALER=xess LOCALAPPDATA={{cache}} VICTORY_BAR=3 {2}VICTORY_FOO=2{3}"; var copy = "LARP_DATA_DIR=" + Path.Combine("{root}", "copy") + " ";
                    Is("a fork with its launcher's, saved and the person's settings", k2, null, true, string.Format(both, copy, "LARP_SKIP_BINK=1 LARP_ULTRAWIDE=0 ", "VICTORY_DATA_DIR=" + Path.Combine("{root}", "copy") + " ", " VICTORY_SKIP_BINK=1"), string.Format(both, copy, "", "", ""), "run \"{gamefile}\" --execute --x --console series-x", null);
                    var start = GameStart.Of(k2, StartFor.Play, "series-x", from, false); Must(start.Write() == null, "the save was not given"); var ini = Path.Combine(root, "copy", "7952987A", "settings.ini");
                    Must(Regex.IsMatch(U.Read(ini), @"(?m)^\s*motion_blur\s*=\s*off\s*$") && !File.Exists(PictureShape.UwIni(k2.Exe)), "the game's own settings: " + U.Read(ini));
                    // (a program that reads another file in the save, as VOID's Native engine does: written there too, and only for such a one)
                    var native = Path.Combine(Path.GetDirectoryName(ini), Ini.Native); Must(!File.Exists(native) && Ini.InSave(root, k2.Exe).Count == 1, "a file its program doesn't read");
                    var kn = build("reads-native", "madeup" + ext, fork + Ini.Native + "\0", "", "LARP_BAR=3"); mine(kn, "INI:motion_blur=off", "LARP_DATA_DIR=" + Path.Combine(root, "copy")); Must(GameStart.Of(kn, StartFor.Play, "series-x", from, false).Write() == null, "the save was not given to it");
                    Must(Regex.IsMatch(U.Read(native) ?? "", @"(?m)^\s*motion_blur\s*=\s*off\s*$") && Ini.InSave(root, kn.Exe).Count == 2, "settings-native.ini: " + U.Read(native)); File.Delete(native);

                    // (4:3: the add-on's switch, and no size of the build's own beside it)
                    var k3 = build("three", "madeup" + ext, fork, "", "LARP_RESOLUTION=2560x1440", "HOME=user"); mine(k3, "LAB:SHAPE=4:3", "LAB:SHAPE_RES=1600x1200", "LARP_DATA_DIR=" + Path.Combine(root, "copy"));
                    Is("a preset with the player's own folder, at 4:3", k3, null, false, copy + "LARP_ULTRAWIDE=1 VICTORY_DATA_DIR=" + Path.Combine("{root}", "copy"), copy + "LARP_RESOLUTION=2560x1440", "run \"{gamefile}\" --execute --console series-x", null);
                    start = GameStart.Of(k3, StartFor.Play, "series-x", from, false); start.Write(); Must(start.Cache == null && start.ShapeNote.StartsWith("Picture shape: 4:3 at 1600x1200") && U.Read(PictureShape.UwIni(k3.Exe)).Contains("res_y = 1200"), "4:3: " + start.ShapeNote);

                    // (other ways to 4:3, each by what the program holds: its own list of sizes, its setting for the shape, or none)
                    (string Note, string Set) shaped(string folder, string words, string size, string shape = "4:3")
                    {
                        var k = build(folder, "madeup" + ext, words, "", "LARP_RESOLUTION=2560x1440"); mine(k, "LAB:SHAPE=" + shape, "LAB:SHAPE_RES=" + size);
                        var g = GameStart.Of(k, StartFor.Play, "series-x", from, false); g.Write(); Must(File.Exists(PictureShape.UwIni(k.Exe)) == g.ShapeNote.Contains("uw-options"), "4:3, the add-on's file: " + g.ShapeNote);
                        return (g.ShapeNote ?? "", string.Join(" ", g.Set.Where(x => Regex.IsMatch(x.Key, "^LARP_(RESOLUTION|ASPECT|ULTRAWIDE)$")).OrderBy(x => x.Key).Select(x => x.Key + "=" + x.Value)));
                    }
                    const string plain = "--execute\0LARP_GAME_DIR\0LARP_RESOLUTION\02560x14401920x1080\0", listed = plain + "1680x10501664x9361600x12001440x1080\0", asks = plain + "LARP_ASPECT\04:3 (1920 × 1440)\021:9 (3440 × 1440)\0";
                    var first = PictureShape.Sizes("4:3").First(z => listed.Contains(z.Key)).Key;   // (this screen's own size comes first)
                    foreach (var (what, got, note, set) in new[] {
                        ("a size of its own list", shaped("shape1", listed, "1600x1200"), "4:3 at 1600x1200", "LARP_RESOLUTION=1600x1200"),
                        ("a size it does not list", shaped("shape2", listed, "2048x1536"), "4:3 at " + first, "LARP_RESOLUTION=" + first),
                        ("its own setting for the shape", shaped("shape3", asks, "1920x1440"), "4:3 at 1920x1440", "LARP_ASPECT=4:3 LARP_RESOLUTION=2560x1440"),
                        ("its own setting, wider", shaped("shape4", asks, "3440x1440", "wide"), "wide at 3440x1440", "LARP_ASPECT=21:9 LARP_RESOLUTION=2560x1440"),
                        ("16:9 only", shaped("shape5", plain, "1600x1200"), "16:9 (this build has no 4:3 picture)", "LARP_RESOLUTION=2560x1440"),
                        ("a list and the add-on", shaped("shape6", fork + listed, "1600x1200"), "4:3 at 1600x1200", "LARP_RESOLUTION=1600x1200"),
                        ("the add-on for a size not listed", shaped("shape7", fork + listed, "2048x1536"), "4:3 at 2048x1536", "LARP_ULTRAWIDE=1") })
                        Must(got.Note.StartsWith("Picture shape: " + note) && got.Set == set, $"4:3, {what}: {got.Note} | {got.Set}");

                    // (no switch of its own for the videos, but it hands the game its arguments, as VODKA does: the game's own word for it, once, after the "--")
                    const string hands = "--execute\0LARP_GAME_DIR\0LARP_SKIP_BINK_LOG\0Arguments for the title, after `--` (it reads\0"; string line(KnownBuild k, bool skip = true) => GameStart.Of(k, StartFor.Play, "series-x", from, skip).Args.Split(" --execute ").Last();
                    var k5 = build("five", "madeup" + ext, hands, "--x"); Must(line(k5) == "--x --console series-x -- -skipToIIS" && line(k5, false) == "--x --console series-x", "past the videos: " + line(k5) + " | " + line(k5, false));
                    k5.Args = "--x -- -skipToIIS"; Must(line(k5) == "--x --console series-x -- -skipToIIS", "the launcher passes it already: " + line(k5)); k5.Args = "--x -- -y"; Must(line(k5) == "--x --console series-x -- -skipToIIS -y", "the game has other arguments: " + line(k5));
                    var k6 = build("six", "madeup" + ext, hands + "LARP_SKIP_BINK\0", "--x"); Must(line(k6) == "--x --console series-x -- -skipToIIS" && GameStart.Of(k6, StartFor.Play, "series-x", from, true).Set["LARP_SKIP_BINK"] == "1", "a build with a switch of its own: " + line(k6));

                    var pack = Packs.Parse("name=mypack\nexe=mypack.exe\nenv=MYPACK_\nconsole=0\nrun=--data \"{gamefile}\"\nprepare=--prepare\nsave=MYPACK_SAVE_DIR\nset=MYPACK_ASK=0\nset=MYPACK_Q=5\nshape_size=MYPACK_SIZE_RESOLUTION\nplay=MYPACK_WINDOW=fullscreen\nplay=MYPACK_OUTPUT={main_screen}\n");
                    Must(pack != null, "the pack was not read");
                    // (Cobalt 1.0.0 and NEAT 0.18.3, public reports 80 and 81: "unlimited" was passed on as it was asked, they refused it and stayed at 30 fps)
                    var k8 = build("eight", "madeup" + ext, hands + "LARP_FRAME_RATE\0unlimited\0 is nothing \0 can be; the file counts\0", ""); var k9 = build("nine", "madeup" + ext, hands + "LARP_FRAME_RATE\0unlimited\0", "");
                    string played(KnownBuild k, string cap) { mine(k, "LARP_FRAME_RATE=" + cap); return GameStart.Of(k, StartFor.Play, "series-x", from, false).Set["LARP_FRAME_RATE"]; }
                    Must(played(k8, "unlimited") == "1000" && played(k8, "60") == "60" && played(k9, "unlimited") == "1000", "no cap in Play: " + played(k8, "unlimited") + ", " + played(k9, "unlimited"));
                    string tested(KnownBuild k, string cap) { var e = new Dictionary<string, string> { ["LARP_FRAME_RATE"] = cap }; var did = Runner.CapsGiven("LARP_", k.Exe, e, null, "CAP=keep", "LARP_FRAME_RATE=" + cap); return e["LARP_FRAME_RATE"] + (did.Contains("LARP_FRAME_RATE=" + e["LARP_FRAME_RATE"]) ? "" : " kept"); }
                    Must(tested(k8, "unlimited") == "1000" && tested(k8, "0") == "1000" && tested(k8, "60") == "60 kept" && tested(k9, "unlimited") == "1000", "no cap asked for in a test: " + tested(k8, "unlimited") + ", " + tested(k8, "60") + ", " + tested(k9, "unlimited"));
                    var script = Packs.Parse("name=mypack\nexe=mypack.exe\nenv=MYPACK_\ntest=MYPACK_SKIP_INTRO=1\ntest=MYPACK_PAD=off\n"); var k7 = build("seven", "mypack.exe", "#!/bin/sh", ""); string film(bool skip) { var at = GameStart.Of(k7, StartFor.Play, "series-x", from, skip, kind: script).Set; return (at.TryGetValue("MYPACK_SKIP_INTRO", out var f) ? f : "") + at.ContainsKey("MYPACK_PAD"); }
                    Must(film(true) == "1False" && film(false) == "False", "a start script with a pack, past the videos: " + film(true) + " | " + film(false));
                    var k4 = build("four", "mypack.exe", "", "--a b", "MYPACK_Q=1", "VICTORY_Q=2");
                    Is("a build with a pack", k4, pack, true, "LOCALAPPDATA={cache} MYPACK_ASK=0 MYPACK_DATA_DIR={save} MYPACK_OUTPUT=DP-1 MYPACK_Q=1 MYPACK_SAVE_DIR={save} MYPACK_WINDOW=fullscreen VICTORY_DATA_DIR={save} VICTORY_Q=2",
                        "LOCALAPPDATA={cache} MYPACK_ASK=0 MYPACK_Q=1 VICTORY_Q=2", "--data \"{gamefile}\" --a b", Lab.GameDir);
                    mine(k4, "LAB:SHAPE=4:3", "LAB:SHAPE_RES=1024x768", "MYPACK_OUTPUT=DP-2 27\""); start = GameStart.Of(k4, StartFor.Play, "series-x", from, false, () => "DP-1", pack);
                    Must(start.Fill == "DP-2" && start.Set["MYPACK_SIZE_RESOLUTION"] == "1024x768" && !GameStart.Of(k4, StartFor.WarmUp, null, from, false, null, pack).Set.ContainsKey("MYPACK_SIZE_RESOLUTION"), "a pack's own size and screen: " + start.Fill);
                }
                finally
                {
                    foreach (var n in made) { try { File.Delete(PlaySets.FileOf(n)); Lab.Set("PlayIniKeys." + n, null); if (Directory.Exists(Path.Combine(Lab.Cache, n))) Directory.Delete(Path.Combine(Lab.Cache, n), true); } catch { } }
                    try { Directory.Delete(root, true); } catch { }
                }
            });
            step("Play goes straight into the city: a key through each start screen, none once they are over", () =>
            {
                // (a start as the game was seen to go: the stage at each second)
                int? at(int s) => s < 2 ? 0 : s < 5 ? 1 : s < 8 ? 3 : s < 9 ? 6 : s < 23 ? 13 : 0; var go = new StraightIn.Steps(); var pressed = new List<int>();
                for (int s = 0; s < 60; s++)
                {
                    var d = go.Next(s, at(s), s != 6); if (d == StraightIn.Do.Enter || d == StraightIn.Do.Space) pressed.Add(s);
                    Must(s != 6 || d == StraightIn.Do.Nothing, "a key while another window is in front"); Must((d == StraightIn.Do.Done) == (s >= 23), $"second {s}: {d}");
                }
                Must(pressed.Contains(5) && pressed.Contains(7) && pressed.Contains(9) && pressed.Max() == 22, "pressed at " + string.Join(" ", pressed));
                go = new StraightIn.Steps(); var stuck = Enumerable.Range(0, 20).Select(s => go.Next(s, 3, true)).ToList();
                Must(stuck.Take(6).All(d => d == StraightIn.Do.Enter) && stuck.Contains(StraightIn.Do.Space) && stuck.Last() != StraightIn.Do.Done, "a screen that Enter doesn't pass: " + string.Join(" ", stuck));
                go = new StraightIn.Steps(); Must(go.Next(20, null, true) == StraightIn.Do.Enter && go.Next(31, null, true) == StraightIn.Do.Nothing, "a game that can't be read: Enter for half a minute");
                go = new StraightIn.Steps(); go.Next(1, 3, true); Must(go.Next(2, null, true) == StraightIn.Do.Nothing, "a key into a game that is closing");
                IntPtr titled = 1, picture = 2, small = 3; int tall(IntPtr w) => w == small ? 263 : 1080; IntPtr to(IntPtr front, bool games) => StraightIn.Target(titled, front, games, tall);
                Must(to(picture, true) == picture && to(titled, true) == titled && to(small, true) == titled && to(picture, false) == titled && to(IntPtr.Zero, true) == titled, "the key doesn't go to the game's window that has the keyboard");
                Must(StraightIn.Presses(3, 0, null) == "3 key presses by the Lab" && StraightIn.Presses(0, 81, "Alt was held") == "0 key presses by the Lab, 81 not made: Alt was held", "what the presses came to");
                using (var own = Os.GameMemory.Open(Environment.ProcessId)) Must(StraightIn.Image(own, true) == 0 && StraightIn.Stage(own, 0) == null, "the Lab taken for the game");
            });
            step("the way into the city: a build that starts itself anew on it gets keys the next time, until its program is another", () =>
            {
                bool counts(bool open, int stage, bool anew = true) => OwnWayIn.EndedOnIt(open, stage, () => anew); Must(counts(true, 6) && !counts(true, 1) && !counts(true, OwnWayIn.Account) && !counts(false, 13), "when it counts"); Must(!counts(true, 6, false), "a game that was closed there, or crashed, is no build that starts itself anew");
                var exe = Path.Combine(Lab.Data, "selftest-way.exe"); var list = Lab.R("start-screens-by-key.txt"); var was = U.Read(list);
                try
                {
                    File.WriteAllText(exe, "x"); Must(!OwnWayIn.NotFor(exe) && !OwnWayIn.NotFor(null), "not seen yet"); OwnWayIn.Remember(exe); OwnWayIn.Remember(exe); Must(OwnWayIn.NotFor(exe) && U.Lines(list).Count(l => l.Contains("selftest-way")) == 1, "not remembered, or twice");
                    string told = null; OwnWayIn.Follow(Environment.ProcessId, exe, l => told = l, 0, null, _ => throw new Exception("opened")); Must(told?.Contains("with keys") == true, "told: " + told);
                    File.SetLastWriteTimeUtc(exe, new DateTime(2026, 1, 1)); Must(!OwnWayIn.NotFor(exe), "a newer program is tried again");
                }
                finally { File.Delete(exe); if (was == null) File.Delete(list); else U.Write(list, was); }
            });
            step("the way into the city: no press screen, the city comes in once, and the game's own code is put back", () =>
            {
                // A start as the game was seen to go: the stage and how black the picture is, at each tenth of a second.
                (int Stage, float Black) at(double s) => s < 2 ? (0, 0) : s < 5 ? (1, 0) : s < 8 ? (3, 0) : s < 23 ? (13, 0) : s < 34 ? (0, 0) : s < 35 ? (s < 34.3 ? 10 : s < 34.5 ? 0 : 11, 1) : s < 45 ? (0, 1) : s < 46 ? (0, 0.5f) : s < 51 ? (0, 0) : s < 52 ? (0, 0.5f) : s < 55 ? (0, 1) : s < 56 ? (0, 0.5f) : (0, 0);
                var way = new OwnWayIn.Way(); double from = 0, to = 0, skipped = 0;
                for (int i = 0; i < 700; i++) { double s = i / 10.0; var (stage, black) = at(s); way.Next(s, stage, black); if (way.Skip) skipped = s; if (way.Hold) { if (from == 0) from = s; to = s; } }
                Must(way.Over && !way.Again && skipped > 22.8 && skipped < 23 && from > 35.9 && from < 36.2 && to >= 49.9 && to < 50.2, $"screens until {skipped}, black kept {from} to {to}");   // (the second black late: not waited for)
                (int Stage, float Black) soon(double s) => s < 47 ? at(s) : (0, s < 48 ? 0.5f : s < 50 ? 1 : s < 51 ? 0.5f : 0);
                way = new OwnWayIn.Way(); from = to = 0; for (int i = 0; i < 700; i++) { double s = i / 10.0; way.Next(s, soon(s).Stage, soon(s).Black); if (way.Hold) { if (from == 0) from = s; to = s; } }
                Must(way.Over && way.Again && from > 35.9 && from < 36.2 && to > 49.8 && to < 50, $"black kept {from} to {to}");
                way = new OwnWayIn.Way(); from = to = 0; for (int i = 0; i < 1000; i++) { double s = i / 10.0; way.Next(s, soon(s).Stage, soon(s).Black, s >= 46); if (way.Hold) { if (from == 0) from = s; to = s; } }
                Must(way.Over && from > 35.9 && from < 36.2 && to > 80.8 && to < 81.1, $"black kept for the flight {from} to {to}");
                // Play, as it was seen (25 Dec 2026): the second black comes 7 s after the first picture. And one that never comes.
                (int Stage, float Black) play(double s) => s < 53 ? (s < 46 ? at(s) : (0, 0)) : (0, s < 55.3 ? 1 : 0);
                foreach (var (start, end) in new (Func<double, (int Stage, float Black)>, double)[] { (play, 55.3), (s => s < 46 ? at(s) : (0, 0), 56.1) })
                {
                    way = new OwnWayIn.Way(OwnWayIn.Way.InPlay); from = to = 0; for (int i = 0; i < 700; i++) { double s = i / 10.0; way.Next(s, start(s).Stage, start(s).Black); if (way.Hold) { if (from == 0) from = s; to = s; } }
                    Must(way.Over && way.Again == (end < 56) && from > 35.9 && from < 36.2 && to > end - 0.3 && to < end + 0.1, $"Play: black kept {from} to {to}, not {end}");
                }
                // The player's own view: ends the wait once it stays, not when it flashes by, and not after the second black has begun.
                double shows(Func<double, (int Stage, float Black)> start, Func<double, bool> own) { var w = new OwnWayIn.Way(OwnWayIn.Way.InPlay); double last = 0; for (int i = 0; i < 700; i++) { double s = i / 10.0; w.Next(s, start(s).Stage, start(s).Black, own: own(s)); if (w.Hold) last = s; } return last; }
                double home = shows(s => s < 46 ? at(s) : (0, 0), s => s >= 48 || s > 46.5 && s < 46.8), away = shows(play, s => s >= 53.5), early = shows(s => s < 46 ? at(s) : (0, 0), s => s >= 40);
                Must(home > 48.2 && home < 48.7 && away > 55 && away < 55.4 && early > 46.2 && early < 46.7, $"the player's own view: shown at {home}, {away}, {early}");
                way = new OwnWayIn.Way(); for (int s = 0; s < 80; s++) { way.Next(s, at(s).Stage, s < 47 ? at(s).Black : 1); Must(!way.Hold || s < 57, "keeps the black for ever"); } Must(way.Over, "not over");
                way = new OwnWayIn.Way(); for (int s = 0; s < 47; s++) way.Next(s, at(s).Stage, at(s).Black); Must(way.Hold, "not kept"); way.Next(47, 7, 0); Must(!way.Hold && way.Over, "a world begun anew: the black is its own");
                // Its three changes, in a made-up game: in, out, and never into another one.
                const long image = 0x7FF610000000; var m = new BenchmarkIdeasChecks.FakeGame(image); byte[] read(long a, int n) { var b = new byte[n]; return m.Read(image + a, b) ? b : null; }
                Must(!OwnWayIn.Screens(m, image, true) && !OwnWayIn.Fade(m, image, true), "changed a game it doesn't know");
                m.Put(image + 0x266A70, new byte[] { 0x48, 0x83 }); m.Put(image + 0x220C960, new byte[] { 0x56, 0x48, 0x83, 0xEC, 0x20, 0x80, 0x3D, 0x4C, 0x81, 0xF2, 0x04, 0x00, 0x40, 0xB6, 0x01, 0x75 });
                var hands = new byte[] { 0xC5, 0xF8, 0x10, 0x05, 0x81, 0x1F, 0x42, 0x09 }; m.Put(image + 0x49F4AF, hands); m.Put(image + 0xABCE800, new byte[16]); m.Put(image + 0x98C1438, new byte[16]);
                var black16 = BitConverter.GetBytes(1f).Concat(BitConverter.GetBytes(1f)).Concat(new byte[] { 0, 0, 0, 255, 6, 0, 0, 0 }).ToArray(); Must(!OwnWayIn.Fade(m, image, true), "kept a black that isn't there"); m.Put(image + 0x98C1438, black16);
                Must(StraightIn.Image(m, true) == image && OwnWayIn.Screens(m, image, true) && OwnWayIn.Fade(m, image, true), "not changed"); Must(StraightIn.Image(m, true) == image, "the changed game isn't known any more");
                Must(read(0x266A70, 1)[0] == 0xC3 && read(0x220C960, 3).SequenceEqual(new byte[] { 0xB0, 1, 0xC3 }) && 0x49F4B7 + BitConverter.ToInt32(read(0x49F4B3, 4), 0) == 0xABCE800 && read(0xABCE800, 16).SequenceEqual(black16), "changed to something else");
                Must(OwnWayIn.Screens(m, image, false) && OwnWayIn.Fade(m, image, false) && read(0x266A70, 1)[0] == 0x48 && read(0x220C960, 4).SequenceEqual(new byte[] { 0x56, 0x48, 0x83, 0xEC }) && read(0x49F4AF, 8).SequenceEqual(hands), "not put back"); Must(OwnWayIn.Fade(m, image, true) && OwnWayIn.Fade(m, image, false) && read(0x49F4AF, 8).SequenceEqual(hands), "the black can't be kept a second time");
                m.Put(image + OwnWayIn.Camera, new byte[8]); m.Put(image + OwnWayIn.PlayersCamera, new byte[8]); Must(!OwnWayIn.OwnView(m, image), "a view without a camera"); m.Put(image + OwnWayIn.PlayersCamera, BitConverter.GetBytes(7L)); Must(!OwnWayIn.OwnView(m, image), "another camera taken for the player's"); m.Put(image + OwnWayIn.Camera, BitConverter.GetBytes(7L)); Must(OwnWayIn.OwnView(m, image), "the player's view not known");
                // The writing itself, in the Lab's own memory: only where it was opened for that.
                var mine = new byte[] { 1, 2, 3, 4 }; var pin = System.Runtime.InteropServices.GCHandle.Alloc(mine, System.Runtime.InteropServices.GCHandleType.Pinned);
                try
                {
                    long to4 = (long)pin.AddrOfPinnedObject(); using var own = Os.GameMemory.Open(Environment.ProcessId, true); using var reader = Os.GameMemory.Open(Environment.ProcessId);
                    Must(own.Write(to4, new byte[] { 9, 8 }) && mine.SequenceEqual(new byte[] { 9, 8, 3, 4 }), "not written: " + string.Join(" ", mine)); Must(!reader.Write(to4, new byte[] { 7 }) && mine[0] == 9, "written by one that only reads");
                }
                finally { pin.Free(); }
            });
            step("what a test's game is started with: the launcher, the test, then the Lab's own, the last one wins", () =>
            {
                string of(TestEnv t, params string[] but) => string.Join(" ", t.Env.Where(kv => !but.Contains(kv.Key) && !kv.Key.EndsWith("_KEYS")).OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + "=" + kv.Value));
                void Is(string what, string got, string want) => Must(got == want, $"{what}: {got}\nnot {want}");
                var none = new KeyValuePair<string, string>[0];
                // (a build with LARP_ settings was seen on this PC: then they are a build's, not a word nobody knows)
                var seen = Lab.R("selftest-larp-" + Guid.NewGuid().ToString("N")); try { Must(Engine.Probe(LauncherChecks.Program(seen, "larp", "LARP_GAME_DIR", "LARP_GAME_DIR"))?.Env == "LARP_", "a LARP_ build was not known"); } finally { Directory.Delete(seen, true); }
                // VIctory: the benchmark's save and skipped intro stay over its launcher's, and a cap for the background goes
                var v = new TestEnv(Engine.Victory, new[] { "VICTORY_DATA_DIR=mine", "VICTORY_FOO=1", "VICTORY_BAR=1", "VICTORY_UNFOCUSED_FPS=30", "PATH=x" }, new[] { "VICTORY_FOO=2", "ROUTE=a.txt", "LARP_X=1" });
                Must(v.Own == null && v.Prefix == "VICTORY_", "VIctory's prefix"); v.Bench("save", "cache", 4, false); v.ForBuild("save", new string[0], none, null); v.Guards(true, true);
                Is("VIctory", of(v), "LARP_GAMERTAG=Benchmark LOCALAPPDATA=cache LTL_HOOK=1 SDL_GAMECONTROLLER_IGNORE_DEVICES_EXCEPT=0x0000/0x0001 VICTORY_AUTO_A=150 VICTORY_BAR=1 VICTORY_DATA_DIR=save VICTORY_FOO=2 VICTORY_SKIP_BINK=1");
                Must(v.Env["VICTORY_KEYS"].StartsWith("4:Enter,6:Enter,") && v.Env["VICTORY_KEYS"].EndsWith(",150:Enter"), "the presses: " + v.Env["VICTORY_KEYS"]);
                // a fork: each VICTORY_ setting under its own name too; the no-cap lines stay over the test's own cap; its own home
                var fork = new Engine { Name = "madeup", Shown = "madeup", Env = "LARP_", VictoryKin = true };
                var f = new TestEnv(fork, new[] { "LARP_SKIP_BINK=0", "LARP_FOO=1", "VICTORY_BAR=1", "LARP_BAR=launcher" }, new[] { "LARP_FRAME_RATE=60", "VICTORY_BAR=2", "LARP_OWN=5" });
                f.Env["LARP_FRAME_RATE"] = "unlimited"; f.Bench("save", null, 10, true);
                f.ForBuild("save", new[] { "LARP_FRAME_RATE=unlimited" }, new[] { KeyValuePair.Create("LARP_DLSS_DIR", "dlss"), KeyValuePair.Create("LARP_FOO", "no") }, null); f.Guards(false, false);
                Must(f.Env["LARP_FRAME_RATE"] == "unlimited", "a test's own cap came back over the no-cap lines: " + f.Env["LARP_FRAME_RATE"]);
                Must(f.Env["LARP_BAR"] == "2" && f.Env["LARP_FOO"] == "1" && f.Env["LARP_OWN"] == "5" && f.Env["LARP_DATA_DIR"] == "save" && f.Env["LARP_SKIP_BINK"] == "1" && f.Env["LARP_CARD_TIMES"] == "1" && f.Env["LARP_KEYS"].StartsWith("10:Enter"), "a fork: " + of(f));
                Must(f.RuntimeKeys.SequenceEqual(new[] { "LARP_DLSS_DIR" }) && !f.Env.ContainsKey("LOCALAPPDATA") && !f.Env.ContainsKey("LTL_HOOK") && !f.Env.Keys.Any(k => k.StartsWith("SDL_")), "a fork's folders: " + of(f));
                // a pack: its defaults unless the test says otherwise, its save's name, and its settings for a test
                var pack = Packs.Parse("name=mypack\nexe=mypack.exe\nenv=MYPACK_\nconsole=0\nsave=MYPACK_SAVE_DIR\nset=MYPACK_ASK=0\nset=MYPACK_Q=5\n");
                var p = new TestEnv(pack, new[] { "MYPACK_Q=1", "MYPACK_ASK=1" }, new[] { "MYPACK_Q=2" }); p.Bench("save", "cache", 4, false); p.ForBuild("save", new string[0], none, null);
                Must(p.Env["MYPACK_Q"] == "2" && p.Env["MYPACK_ASK"] == "0" && p.Env["MYPACK_SAVE_DIR"] == "save", "a pack: " + of(p));
            });
            // (a shell script stands in for the program here; on Windows that would take a compiler)
            if (OperatingSystem.IsLinux()) step("the shader warm-up asks the build's command what it takes, and gives it the build's cache", () =>
            {
                var root = Path.Combine(Path.GetTempPath(), "selftest-warm-" + Guid.NewGuid().ToString("N")); var exe = Path.Combine(root, "game"); var cache = Path.Combine(root, "cache"); Directory.CreateDirectory(cache);
                try
                {
                    File.WriteAllText(exe, "#!/bin/sh\n[ \"$*\" = 'precompile --help' ] && echo '  --cache-dir <CACHE_DIR>'\n"); if (OperatingSystem.IsLinux()) File.SetUnixFileMode(exe, (UnixFileMode)0b111_101_101);
                    var g = new GameStart { Program = exe, Cache = cache }; g.Set["LOCALAPPDATA"] = cache;
                    Must(!g.WarmArgs("precompile"), "a command with no cache folder yet: " + g.Args);   // (issue #47: the person is told to play once)
                    var at = Path.Combine(cache, "victory"); foreach (var d in new[] { "pipelines", "shaders" }) Directory.CreateDirectory(Path.Combine(at, d));
                    Must(!g.WarmArgs("precompile"), "a first start that ended before the build wrote its list: " + g.Args); File.WriteAllText(Path.Combine(at, "pipelines", "created-pipelines.bin"), "x");
                    Must(g.WarmArgs("precompile") && g.Args == $"precompile --cache-dir \"{at}\"", "precompile: " + g.Args);
                    // (names that differ only in capitals are two settings here: http_proxy and HTTP_PROXY)
                    var k = new KnownBuild { Name = Path.GetFileName(root), Dir = root, Exe = exe, Args = "", Settings = new[] { "HOME=user" } };
                    foreach (var what in new[] { StartFor.Play, StartFor.WarmUp }) Must(GameStart.Of(k, what, null, new Dictionary<string, string> { ["a_proxy"] = "1", ["A_PROXY"] = "2" }, false).Block().Contains("a_proxy=1\0"), "one of two names was lost");
                }
                finally { Directory.Delete(root, true); }
            });
        }
    }
}
