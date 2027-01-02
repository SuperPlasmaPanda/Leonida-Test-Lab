// A short code for every way a test can fail ("E43"): shown with the reason, kept in the result and named in a bug report, so a person can
// just say the code and the same failure is counted as one, whatever its numbers and names are.
//   Of     the code of a test, from its crash record, its last status and why it was not counted; null: it did not fail (done, skipped, waiting)
//   All    the whole list, first match wins
// A CODE NEVER CHANGES ITS MEANING and is never used again for something else: reports from older Labs name it. A new way to fail gets a new
// number in its group. A failure text without a line here still gets its group's last number (E39, E59, E79, E98), and the self-check tells.
//   E10-E39  the test could not start        E40-E59  it stopped before its result
//   E60-E79  timed, but not counted          E80-E99  the game crashed or closed
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    sealed class FailCode
    {
        public readonly string Code, Means; public readonly bool Theirs; readonly Regex says;   // (Theirs: something on the person's side, or as they chose: no bug report is offered)
        FailCode(int n, string means, string says, bool theirs = false) { Code = "E" + n; Means = means; Theirs = theirs; this.says = says == null ? null : new Regex(says, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant); }
        public override string ToString() => Code + ": " + Means;

        static readonly FailCode[] start =
        {
            new FailCode(10, "the test's file could not be read", "queue file refused|A run name is required|Preflight could not read"),
            new FailCode(11, "the game folder is not set", "game folder is (not set|gone)|Set the game folder|game executable is missing", theirs: true),
            new FailCode(12, "the build's program is missing", "build folder or executable is missing|^no \\S+ at |no (source \\(Cargo\\.toml\\) or )?game exe"),
            new FailCode(13, "the benchmark save is missing", "benchmark save (is missing|folder is missing)"),
            new FailCode(14, "the build did not take the benchmark save", "benchmark save could not be given"),
            new FailCode(15, "the camera flight can't be flown in this build", "route file is missing|don't work in this build|script host can't be trusted"),
            new FailCode(16, "a build for another system", "Windows version|is a Windows program|runs native", theirs: true),
            new FailCode(17, "a file the build needs is not on this PC", "cannot start on this PC|not on this PC"),
            new FailCode(18, "too little room on the drive", "GB free|MB free|not enough space on|No space left", theirs: true),
            new FailCode(19, "the Lab's folder path is too long", "path exceeds", theirs: true),
            new FailCode(20, "the build could not be downloaded", "^download failed"),
            new FailCode(21, "a download it needs was not agreed to", "not agreed to|needs files from Microsoft", theirs: true),
            new FailCode(22, "the build pack could not be downloaded", "build pack for .* could not be downloaded"),
            new FailCode(23, "source code that was not made into a game yet", "has to be made into a game first", theirs: true),
            new FailCode(24, "source code the Lab can't compile", "source code|makes several programs"),
            new FailCode(25, "the build could not be compiled", "^build failed|no game was built"),
            new FailCode(26, "the build's own setup did not finish", "own tool|got ready|getting the build ready"),
            new FailCode(27, "the build's shader preparation did not finish", "shader preparation"),
            new FailCode(28, "a kind of test the Lab no longer has", "no longer supported|nothing to get", theirs: true),
            new FailCode(29, "the Lab's frame timer is missing", "frame timer|PresentMon"),
            new FailCode(30, "the test's input script is missing", "input script", theirs: true),
            new FailCode(31, "the same cars and people every run are not possible here", "cars, people, wind and clouds"),
            new FailCode(32, "the tools to compile with could not be installed", "Rust could not|compiler files could not|toolchain-install"),
            new FailCode(33, "the game's program could not be opened", "the game did not start"),
            new FailCode(34, "the build isn't set up yet", "isn't set up yet|makes its program from your own copy", theirs: true),
            new FailCode(35, "a kind of build the Lab can't start", "does not know how to start|small file that is not there"),
            new FailCode(39, "the test could not start", null),
        };
        static readonly FailCode[] stopped =
        {
            new FailCode(40, "the game never opened a window", "never opened a window"),
            new FailCode(41, "the game stood still on a menu", "stuck on a menu"),
            new FailCode(42, "the game froze", "the game froze|run froze"),
            new FailCode(43, "the graphics card crashed and the game hung", "graphics card crashed"),
            new FailCode(44, "the game closed by itself", "closed by itself"),
            new FailCode(45, "the test took too long", "stopped after"),
            new FailCode(46, "the camera flight never started", "flight never started"),
            new FailCode(47, "the game gave no camera", "gave no camera"),
            new FailCode(48, "the picture stayed black", "picture (stayed|went) black"),
            new FailCode(49, "another camera drew the picture", "another camera drew"),
            new FailCode(50, "a call into the game failed", "native faulted"),
            new FailCode(51, "the camera flight did not end", "flight did not end"),
            new FailCode(52, "no frames could be measured", "recorded no frames|capture timed out|no frame times"),
            new FailCode(53, "too little room on the drive while it ran", "GB free|MB free", theirs: true),
            new FailCode(59, "the test stopped before its result", null),
        };
        static readonly FailCode[] notCounted =
        {
            new FailCode(60, "keyboard or mouse was used in the game", "person's keyboard or mouse", theirs: true),
            new FailCode(61, "a menu was timed, not the game", "start screen or menu"),
            new FailCode(62, "shaders were compiled while timed", "shaders were compiled"),
            new FailCode(63, "the camera stood still", "camera (stood still|did not turn|did not fly)"),
            new FailCode(64, "the picture was broken", "picture was broken"),
            new FailCode(65, "frame generation was on", "frame generation|new frame every"),
            new FailCode(66, "the game was covered or in the background", "window was over the game|not the window in front|next to none of the game's frames", theirs: true),
            new FailCode(67, "drawn at another size than asked", "drawn at another size"),
            new FailCode(68, "the deck was not recognised", "deck was not recognised"),
            new FailCode(69, "frames are missing in the record", "lost .* frames|frame times|fewer than 30 frames|title readings|route (summary|frame count)|almost no frames|cut to the flight|missing in its record"),
            new FailCode(70, "not the same test as every other run", "not the same as every other run"),
            new FailCode(71, "the build refused a setting this test needs", "this build refuses"),
            new FailCode(79, "the result was not counted", null),
        };
        static readonly FailCode[] crashed =
        {
            new FailCode(99, "the build doesn't know an option or setting the Lab gave it", "^the build doesn't know"),
            new FailCode(80, "video memory ran out", "^video memory ran out"),
            new FailCode(81, "the graphics card dropped the game", "^the graphics card dropped the game|driver reported a fault"),
            new FailCode(82, "the graphics driver was reset", "driver stopped answering"),
            new FailCode(83, "the PC ran out of memory", "ran out of memory|^out of memory"),
            new FailCode(84, "the game stopped answering", "a hang"),
            new FailCode(85, "the build's own DirectX file is missing", "own DirectX 12 file is missing"),
            new FailCode(86, "Windows refused the build's DirectX version", "refused the DirectX version"),
            new FailCode(87, "a crash in the graphics driver", "^the graphics driver \\("),
            new FailCode(88, "a crash in the upscaler", "^the upscaler \\("),
            new FailCode(89, "a crash in DirectX", "^DirectX \\("),
            new FailCode(90, "a shader could not be built", "shader or pipeline could not"),
            new FailCode(91, "a crash in the build's own code", "^the build's own code|by its own crash report"),
            new FailCode(92, "the build called off its own start", "called off its own start", theirs: true),
            new FailCode(93, "the game was closed from outside, or by an error of its own", "from outside"),
            new FailCode(94, "the game closed as if asked to quit", "exit code 0, as if"),
            new FailCode(95, "the game stopped on a Windows or DirectX error", "a Windows or DirectX error"),
            new FailCode(96, "the game stopped with an exit code of its own", "its own exit code"),
            new FailCode(97, "a crash with no error report", "^the game (read or wrote|ran |stopped|ended|hit|crashed|overran|divided|was )"),
            new FailCode(98, "the game closed and left no sign of why", null),
        };
        internal static IEnumerable<FailCode> All => start.Concat(stopped).Concat(notCounted).Concat(crashed);
        static FailCode In(FailCode[] group, string text) => group.First(c => c.says == null || c.says.IsMatch(text));

        // crash: the whole crash record; status: the last line of the test's status; issue: why its result was not counted.
        internal static FailCode Of(string crash, string status, string issue)
        {
            status = (status ?? "").Trim(); issue = (issue ?? "").Trim();
            if (Regex.IsMatch(status, @"^(waiting|(not run: |done \()?skipped)")) return null;
            if (!string.IsNullOrWhiteSpace(crash)) return In(crashed, Crash.Cause(crash) ?? "");
            if (Regex.IsMatch(status, "^(not run|not done|build failed)")) return In(start, Regex.Replace(status, "^not (run|done): ", ""));
            var why = Regex.Replace(status, @"^done \(", ""); bool refused = issue != "" || why.StartsWith("not counted");
            if (Purpose.IsMatch(issue)) return null;
            // (a test stopped for what the add-on or the Lab saw is told as "not counted", but what stopped it says more)
            var both = issue + "\n" + why; var known = stopped.FirstOrDefault(c => c.says != null && c.says.IsMatch(both));
            if (known != null) return known;
            if (refused) return In(notCounted, both);
            if (why == "" || status.StartsWith("done") && !Regex.IsMatch(why, "^(not timed|stopped: |bench route: (FAILED|STOPPED))")) return null;
            return notCounted.FirstOrDefault(c => c.says != null && c.says.IsMatch(why)) ?? In(stopped, why);
        }
        // (left out on purpose: a test of the Lab's own tools, one made for its video)
        static readonly Regex Purpose = new Regex("^(a test of the Test Lab's own tools|made only for its video|its own purpose)");

        // The code of a test by its name in the results.
        internal static FailCode OfTest(string label) => Of(U.Read(Lab.R(label + "-crash.txt")), U.First(Lab.R(label + "-status.txt")), Json.S(SavedResult.ReadReport(label), "integrity_issue"));
    }
}
