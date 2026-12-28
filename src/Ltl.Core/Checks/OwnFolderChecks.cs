// Regression checks for what may be added as a build (OwnFolder.cs): a program with a folder of its own, not one that lies loose
// among a person's other files. Run by --regression (tests\regression.ps1).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class OwnFolderChecks
    {
        static void Must(bool ok, string what) { if (!ok) throw new Exception(what); }

        internal static void Run(Action<string, Action> step)
        {
            step("a build loose in Downloads is refused, one in a folder of its own there is not, nor one in a folder that is only called Downloads", () =>
            {
                var at = Path.Combine(Path.GetTempPath(), "ltl-own-" + Guid.NewGuid().ToString("N")); var downloads = Path.Combine(at, "T\u00e9l\u00e9chargements"); var other = Path.Combine(at, "Downloads"); var mine = Path.Combine(downloads, "MyBuild");
                foreach (var d in new[] { mine, other }) Directory.CreateDirectory(d);
                try
                {
                    var persons = new List<(string, string)> { (downloads, "your Downloads folder"), (Path.Combine(at, "not there"), "your desktop") };
                    var loose = OwnFolder.Refuse(downloads, true, persons); Must(loose != null && loose.Contains("loose in your Downloads folder") && loose.Contains("folder of its own"), "loose: " + loose);
                    Must(OwnFolder.Refuse(downloads + Path.DirectorySeparatorChar, false, persons)?.StartsWith("This is your Downloads folder") == true, "the folder itself was taken");
                    foreach (var ok in new[] { mine, other, at }) foreach (var program in new[] { true, false }) Must(OwnFolder.Refuse(ok, program, persons) == null, "refused: " + ok);
                    Must(OwnFolder.Refuse(Path.GetPathRoot(at), true, persons) != null, "the top of a drive was taken");
                    if (Os.Name == "Linux")   // (on Windows a link needs a right most people do not have; a moved Downloads is told by the system itself)
                    {
                        var link = Path.Combine(at, "link"); Directory.CreateSymbolicLink(link, downloads);
                        Must(OwnFolder.Refuse(link, true, persons) != null && OwnFolder.Refuse(downloads, true, new[] { (link, "x") }) != null, "taken by way of a link");
                    }
                }
                finally { Directory.Delete(at, true); }
            });
            step("the system says where Downloads, the desktop, Documents and the home folder are", () =>
            {
                var all = Os.Desktop.PersonFolders(); foreach (var name in new[] { "your Downloads folder", "your desktop", "your Documents folder" }) Must(all.Any(f => f.Name == name && Path.IsPathFullyQualified(f.Dir)), "not told: " + name);
                Must(OwnFolder.Shared(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)) != null, "the home folder counts as a build's own");
                Must(OwnFolder.Shared(Lab.Builds) == null && OwnFolder.Shared(Path.Combine(Lab.Builds, "x")) == null, "a folder in Builds does not");
            });
            step("agent: a build is not added or queued from a folder where a person keeps everything", () =>
            {
                var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); if (!Directory.Exists(home)) return;
                int before = Lab.QueueFiles(Lab.Queue).Length; var folder = Json.Write(home);
                foreach (var (tool, call) in new[] { ("add_build", "{\"folder\":" + folder + "}"), ("queue_benchmark", "{\"folder\":" + folder + ",\"name\":\"selftest-loose\"}"),
                    ("queue_test", "{\"label\":\"selftest-loose\",\"lines\":[" + Json.Write("REPO=" + home) + "]}"), ("queue_ab", "{\"stem\":\"selftest-loose\",\"dry_run\":true,\"base\":[" + Json.Write("REPO=" + home) + "],\"change\":[\"VICTORY_SELFTEST=1\"]}") })
                {
                    var said = Agent.Ask(tool, call) as string; if (said?.Contains("folder of its own") != true || Lab.QueueFiles(Lab.Queue).Length != before) { Agent.Ask("cancel_queued", "{\"label\":\"selftest-loose\"}"); throw new Exception(tool + ": " + said); }
                }
            });
        }
    }
}
