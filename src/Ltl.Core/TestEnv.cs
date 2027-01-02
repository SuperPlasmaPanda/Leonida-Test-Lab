// The settings (environment) a test's game is started with, put together in one place and in this order; a later one wins.
//   TestEnv    the launcher's settings, then the test's own
//   Bench      the benchmark's: the save's copy, the presses through the start screens, the cache
//   ForBuild   the same under the names this kind of build knows, its pack's settings, and what the test says itself
//   NoBlur     motion blur off
//   Home       a home of its own, for a build that keeps everything in the person's
//   Guards     what the Lab always wants: no controller, the Lab hook
// Nothing here writes a file or starts a program, so the self-checks can ask it about any build. (Between the steps the runner
// does what needs files: the cache in a build's folder, its settings file, the no-cap lines. Play's: GameStart.cs.)
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    sealed class TestEnv
    {
        public readonly Dictionary<string, string> Env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public readonly List<string> PackLines = new List<string>(), RuntimeKeys = new List<string>(), AsIs = new List<string>();   // (what ForBuild added, for the events and the run's files)
        public readonly string Own;   // the setting names' prefix of a build other than VIctory (LARP_), or null
        public string Prefix => Own ?? "VICTORY_";
        readonly Engine eng; readonly string[] test;

        // The benchmark's own settings (save, skipped intro, Enter and the pad's A through the start screens) are kept over a launcher's.
        static readonly string[] benchKeys = { "VICTORY_DATA_DIR", "VICTORY_KEYS", "VICTORY_SKIP_BINK", "VICTORY_FRAMETIME_DUMP" };
        bool TestSays(string key) => test.Any(l => l.StartsWith(key + "=", StringComparison.Ordinal));

        public TestEnv(Engine eng, IEnumerable<string> launcher, IEnumerable<string> test)
        {
            this.eng = eng; this.test = test.ToArray(); Own = eng != Engine.Victory && !string.IsNullOrEmpty(eng.Env) ? eng.Env : null;
            Env["VICTORY_AUTO_A"] = "150";
            // (a fork's launcher writes its settings under the fork's own prefix, LARP_ or DARNER_: those count too)
            string asVictory(string k) => Own != null && k.StartsWith(Own) ? "VICTORY_" + k.Substring(Own.Length) : k;
            // (a launcher's cap for a game in the background is left out, as the benchmark's own keys are: the Test Lab gives
            //  the keyboard back to the person, so a timed game is often a background window. LarpMoreBetter's
            //  background_fps = 30 held its flights at 30 fps, 20 Dec 2026. A test's own line still counts.)
            foreach (var l in launcher.Where(l => !benchKeys.Contains(asVictory(l.Split('=')[0])) && !Runner.BackgroundCapKey(l.Split('=')[0])).Concat(this.test))
            {
                if (!Regex.IsMatch(l, @"^VICTORY_\w+=") && !(Own != null && Regex.IsMatch(l, "^" + Regex.Escape(Own) + @"\w+="))) continue;
                var kv = l.Split(new[] { '=' }, 2); Env[kv[0]] = kv[1];
            }
        }

        // cache: null when the test runs in the player's own home. enterFrom: the first automatic Enter, in seconds.
        public void Bench(string save, string cache, int enterFrom, bool cardTimes)
        {
            Env["VICTORY_DATA_DIR"] = save; Env["VICTORY_SKIP_BINK"] = "1";
            if (!Env.ContainsKey("LARP_GAMERTAG")) Env["LARP_GAMERTAG"] = "Benchmark";
            if (cardTimes) Env["VICTORY_CARD_TIMES"] = "1";
            Env["VICTORY_KEYS"] = string.Join(",", Enumerable.Range(2, 74).Select(i => i * 2).Where(t => t >= enterFrom).Select(t => $"{t}:Enter"));
            if (cache != null && !eng.OwnProgram) Env["LOCALAPPDATA"] = cache;
        }

        // A build that is the game's own program is told by settings where the game and its cache are, and which console it is.
        // It keeps the person's %LOCALAPPDATA%: it only looks there, for the shaders Windows and the driver store (hidden from it, it stutters).
        public void OwnProgram(string exe, string cache, string console, IReadOnlyDictionary<string, string> play = null)
        {
            if (eng.OwnProgram) foreach (var (name, value) in Hustler.Folders(eng, exe, cache, console, play ?? new Dictionary<string, string>())) if (!TestSays(name)) Env[name] = value;
            // (LarpCity asks with a window after a start that ended early, and the Lab ends each test itself: no question in a test)
            if (!eng.OwnProgram && !string.IsNullOrEmpty(eng.Env) && ExeWords.Names(exe, eng.Env + "SAFE_MODE", true)) Env.TryAdd(eng.Env + "SAFE_MODE", "0");
        }

        // uncapped: the no-cap and no-generated-frames lines the Lab has just put in Env: they stay, also over the test's own.
        // runtimes: where the build's downloaded upscaler files are. screen: the screen a pack's picture size is shown on.
        public void ForBuild(string save, IEnumerable<string> uncapped, IEnumerable<KeyValuePair<string, string>> runtimes, Func<string, string> screen)
        {
            var kept = new HashSet<string>(uncapped.Select(l => l.Split('=')[0]), StringComparer.OrdinalIgnoreCase);
            // (a VIctory fork that renamed its settings, SCARLETT_ or VILOCITY_: every VICTORY_ setting the Test Lab or the
            //  test made is passed under the fork's own name too: the save folder, the key presses, the intro skip)
            if (eng.VictoryKin) foreach (var kv in Env.Where(p => p.Key.StartsWith("VICTORY_")).ToList())
            {
                var k2 = eng.Env + kv.Key.Substring(8); if (kept.Contains(k2)) continue;
                if (!Env.ContainsKey(k2) || TestSays(kv.Key)) Env[k2] = kv.Value;   // (the test's own line wins over its launcher's)
            }
            foreach (var d in eng.Defaults) { var kv = d.Split(new[] { '=' }, 2); if (!TestSays(kv[0])) Env[kv[0]] = kv[1]; }   // (the pack's own defaults)
            if (eng.Save != "") Env[eng.Save] = save;   // (this run's copy of the benchmark save, under the name this kind of build knows)
            // (other engines: their own NAME=value settings from the test are passed on as they are)
            if (eng != Engine.Victory && !string.IsNullOrEmpty(eng.Env)) foreach (var l in test) if (Regex.IsMatch(l, "^" + Regex.Escape(eng.Env) + @"\w+=")) { var kv = l.Split(new[] { '=' }, 2); if (!kept.Contains(kv[0])) Env[kv[0]] = kv[1]; }
            // (where the build's downloaded DLSS, FSR, XeSS and Streamline files are, as its own launcher tells the game: a test's or its launcher's own line wins)
            foreach (var kv in runtimes) if (!Env.ContainsKey(kv.Key)) { Env[kv.Key] = kv.Value; RuntimeKeys.Add(kv.Key); }
            // (a setting of a build nobody told the Test Lab about: passed on as written, and said in the events)
            foreach (var l in test) if (QueueCheck.Key(l) is string key && QueueCheck.PassedAsIs(key)) { Env[key] = QueueCheck.Value(l); AsIs.Add(key); }
            // (after the test's own settings: one of the pack's may name one of those)
            foreach (var (name, value) in eng.TestSettings(n => Env.TryGetValue(n, out var v) ? v : null, screen)) if (!TestSays(name)) { Env[name] = value; PackLines.Add(name + "=" + value); }
        }

        // Motion blur off, over a launcher's or a pack's own choice, unless the test names it (TestBlur.cs). It is off in the save's
        // settings.ini too; a switch of the build's own goes over that. names: whether the program has a setting of exactly this name.
        public void NoBlur(Func<string, bool> names)
        {
            if (TestBlur.Asked(test) != null) return;
            var own = Env.Keys.Where(TestBlur.Is).ToList(); if (own.Count == 0 && names(Prefix + "MOTION_BLUR")) own.Add(Prefix + "MOTION_BLUR");
            foreach (var key in own)
            {
                if (!Env.TryGetValue(key, out var v) || TestBlur.Asked(new[] { key + "=" + v }) != "off") Env[key] = "0";   // (one that has it off already keeps its own word for it)
                PackLines.RemoveAll(l => l.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase)); PackLines.Add(key + "=" + Env[key]);
            }
            if (own.Count == 0) PackLines.Add(TestBlur.Line);
        }

        // home: where such a build finds "the person's folders" in a test (OwnHome.cs). settings: what was written into its settings file there,
        // told to the run's check like the settings given here.
        public void Home(IEnumerable<KeyValuePair<string, string>> home, IEnumerable<string> settings)
        {
            foreach (var kv in home) Env[kv.Key] = kv.Value;
            foreach (var l in settings) if (!PackLines.Contains(l)) PackLines.Add(l);
        }

        public void Guards(bool noController, bool hook, bool press = false)
        {
            // (the pad nobody holds, for start screens that take no key: xinput_proxy.cpp. With the person's own controller let in, theirs is the pad)
            if (noController && press && eng.PressPad) Env["LTL_PAD_PRESS"] = "1";
            // No controller reaches the game: the larp forks read pads through SDL (a DualSense over USB or Bluetooth), which the
            // stand-in xinput1_4.dll does not cover, and their DUALSENSE=0 only turns haptics off. With this, SDL skips every device.
            if (noController) Env["SDL_GAMECONTROLLER_IGNORE_DEVICES_EXCEPT"] = "0x0000/0x0001";
            // The Lab hook (hook\SPEC.md): a build that carries it keeps its block for the Lab; one without it ignores this.
            if (hook) Env["LTL_HOOK"] = "1";
        }
    }
}
