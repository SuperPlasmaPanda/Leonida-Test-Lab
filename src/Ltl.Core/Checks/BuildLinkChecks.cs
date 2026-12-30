// Regression checks for the links builds come from (BuildLink.cs), the names they give, and the copy of a pinned commit a build
// pack asks for (GitCopy.cs). No site is asked here: the answers are made up. Run by --regression (tests\regression.ps1).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class BuildLinkChecks
    {
        static void Must(bool ok, string what) { if (!ok) throw new Exception(what); }
        const string Repo = "{\"full_name\":\"o/r\",\"html_url\":\"http://localhost:3000/o/r\"}";

        internal static void Run(Action<string, Action> step, List<string> log)
        {
            // What a link is read as, when the sites answer so: "host owner repo release|source at", "direct" for a plain download.
            string Read(string link, params (string Url, string Says)[] site)
            {
                var l = BuildLink.Of(link, u => site.Where(s => s.Url == u).Select(s => s.Says).FirstOrDefault() ?? throw new Exception("404"));
                return l == null ? "direct" : string.Join(" ", l.Host, l.Owner, l.Repo, l.Release ? "release" : "source", l.At).TrimEnd();
            }
            void Reads(string link, string want, params (string, string)[] site) { var got = Read(link, site); Must(got == want, link + " was read as " + got); }

            step("a build's link: a project page is known on any Forgejo or Gitea site, by the site's own answer", () =>
            {
                var there = ("https://git.new.example/api/v1/repos/o/r", Repo);
                Reads("https://git.new.example/o/r", "git.new.example o r source", there);
                Reads("https://git.new.example/o/r.git", "git.new.example o r source", there);
                Reads("https://git.new.example/o/r/src/branch/feature/x", "git.new.example o r source feature/x", there);
                Reads("https://git.new.example/o/r/releases", "git.new.example o r release", there);
                Reads("https://git.new.example/o/r/releases/latest", "git.new.example o r release", there);
                Reads("https://git.new.example/o/r/releases/tag/v1.2", "git.new.example o r release v1.2", there);
            });
            step("a build's link: any other link is a plain download", () =>
            {
                Reads("https://files.example/o/r", "direct");
                Reads("https://files.example/o/r", "direct", ("https://files.example/api/v1/repos/o/r", "<!doctype html><title>Welcome</title>"));
                Reads("https://files.example/o/r/file/x.zip", "direct");
                bool asked = false; BuildLink.Of("https://files.example/builds/game.zip", u => { asked = true; return Repo; }); Must(!asked, "a site was asked about a .zip");
                Reads("https://github.com/o/r", "direct", ("https://github.com/api/v1/repos/o/r", Repo));
            });
            step("a build's link: a site that sends its releases on to another one is followed there", () =>
            {
                var moved = ("https://git.old.example/api/v1/repos/o/r/releases?limit=1", "[{\"tag_name\":\"v2\",\"html_url\":\"https://git.home.example/p/q/releases/tag/v2\"}]");
                Reads("https://git.old.example/o/r", "git.home.example p q source", moved);
                Reads("https://git.old.example/o/r/releases/tag/v1", "git.home.example p q release v1", moved);
                var l = BuildLink.Of("https://git.old.example/o/r/releases/tag/v1", u => u == moved.Item1 ? moved.Item2 : throw new Exception("404")); Must(l?.Page == "https://git.home.example/p/q/releases/tag/v1", "its page: " + l?.Page);
            });
            step("a build's link: GTA Hub and Codeberg are known without an answer", () =>
            {
                Reads("https://git.gtahub.st/o/r", "git.gtahub.st o r source"); Reads("https://codeberg.org/o/r/releases/tag/v3", "codeberg.org o r release v3");
            });
            step("a build's name: from a release or branch link of any such site it is the project's, with the tag", () =>
            {
                foreach (var (link, want) in new[] { ("https://git.new.example/o/larp/releases/latest", "larp"), ("https://git.new.example/o/larp/releases", "larp"), ("https://git.new.example/o/larp/releases/tag/v1.3", "larp-v1.3"), ("https://git.new.example/o/larp/src/branch/dev", "larp-dev"),
                    ("https://git.new.example/o/larp/releases/download/v1.3/win.zip", "larp-v1.3"), ("https://git.new.example/o/larp.git", "larp"), ("https://files.example/builds/game-2.zip", "game-2"), ("https://github.com/o/larp/releases/tag/v1", "larp-v1") })
                    Must(Data.NameFrom(link) == want, link + " was named " + Data.NameFrom(link));
            });
            step("Add a build: what was pasted is said, and that it is here already", () =>
            {
                var here = new[] { new KnownBuild { Name = "larp-v1.3", Folder = "larp-v1.3", Dir = "/zq/larp-v1.3", Exe = "/zq/larp-v1.3/larp.exe" } };
                foreach (var (typed, want) in new[] { ("", ""), ("https://git", ""), ("https://github.com/o", ""), ("larp", ""), ("https://github.com/o/larp/releases/tag/v1.3", "A release on GitHub: Larp"), ("https://github.com/o/larp/releases", "The newest release on GitHub: Larp"),
                    ("https://github.com/o/larp", "A project's source code on GitHub"), ("https://github.com/o/larp/tree/dev", "A branch with source code on GitHub"), ("https://git.new.example/o/larp/releases/tag/v1.4", "A release on git.new.example"), ("https://files.example/builds/game-2.zip", "A download"), (Path.GetTempPath(), "A folder") })
                {
                    var got = AddBuildSays.Of(typed, here); if (want == "" ? got != "" : !got.StartsWith(want, StringComparison.OrdinalIgnoreCase)) throw new Exception($"\"{typed}\": \"{got}\", not \"{want}\"");
                    if (got.Contains("already on this PC") != typed.EndsWith("v1.3")) throw new Exception($"\"{typed}\": \"{got}\"");
                }
            });
            step("Add a build: a download whose name has no version is told so, before its results are refused", () =>
            {
                foreach (var (typed, name, told) in new[] { ("https://files.example/builds/vodka-win64.zip", "vodka-win64", true), ("https://files.example/builds/vodka-win64.zip", "vodka-0.9.1", false), ("https://files.example/builds/vodka-win64.zip", "", false), ("", "vodka", false), ("https://github.com/o/larp/releases/tag/v1.3", "larp-v1.3", false), (Path.GetTempPath(), "my-build", false) })
                    Must(AddBuildSays.NoVersion(typed, name) != "" == told, $"\"{typed}\", \"{name}\": \"{AddBuildSays.NoVersion(typed, name)}\"");
            });
            step("a release's files: Intel's Arc files are for Intel cards, and an update alone is no build", () =>
            {
                string end = Os.Name == "Linux" ? "linux" : "windows";
                var files = new[] { "SHA256SUMS.txt", $"larp-amd-{end}-amd-FULL.zip", $"larp-amd-{end}-amd-UPDATE.zip", $"larp-arc-{end}-arc-FULL.zip", $"larp-arc-{end}-arc-UPDATE.zip", $"larp-{end}-UPDATE.zip", $"larp-{end}-FULL.zip" };
                foreach (var (card, want) in new[] { ("nvidia", $"larp-{end}-FULL.zip"), ("amd", $"larp-amd-{end}-amd-FULL.zip"), ("intel", $"larp-arc-{end}-arc-FULL.zip"), ("", $"larp-{end}-FULL.zip") })
                    foreach (var order in new[] { files, files.Reverse() }) Must(BuildFile.Pick(order, card) == want, $"for \"{card}\": {BuildFile.Pick(order, card)}");
            });
            step("a release with files for other systems only is refused, and says so", () =>
            {
                foreach (var file in new[] { Os.Name == "Linux" ? "game-windows-x64.zip" : "game-linux-x64.zip", "game-arm64.zip", "game-macos.zip" })
                { string said = null; try { BuildFile.Pick(new[] { file }, "nvidia"); } catch (Exception e) { said = e.Message; } Must(said?.Contains(file) == true, file + ": " + (said ?? "taken")); }
                foreach (var file in new[] { "game.zip", "Build-windows-linux.zip", "game-x64-arm64.zip" }) Must(BuildFile.Pick(new[] { file }, "nvidia") == file, file + " was refused");
            });
            step("a build pack's pinned commit: from a copy of the project, that commit and no other", () =>
            {
                var git = Packs.GitHere(); if (git == null) { log?.Add("left out, not checked: a build pack's pinned commit: no Git on this PC"); return; }   // (no Git on this PC: it is downloaded when a pack needs it)
                var at = Path.Combine(Path.GetTempPath(), "ltl-git-" + Guid.NewGuid().ToString("N")); var project = Path.Combine(at, "project"); var into = Path.Combine(at, "into"); Directory.CreateDirectory(project);
                var said = new List<string>(); void Git(params string[] args) => Must(GitCopy.Run(git, project, said.Add, () => { }, args), "git " + args[0] + ": " + string.Join(" ", said));
                try
                {
                    Git("init", "--quiet"); var names = new List<string>();
                    foreach (var text in new[] { "one\n", "two\n" })
                    {
                        File.WriteAllText(Path.Combine(project, "a.txt"), text); Git("add", ".");
                        Git("-c", "user.name=x", "-c", "user.email=x@example.invalid", "-c", "commit.gpgsign=false", "commit", "--no-verify", "--quiet", "-m", "x"); said.Clear(); Git("rev-parse", "HEAD"); names.Add(said[0]);
                    }
                    for (int time = 0; time < 2; time++) GitCopy.Fetch(git, project, names[0], into, said.Add, () => { });   // (twice: the second takes the place of the first)
                    Must(File.ReadAllText(Path.Combine(into, "a.txt")) == "one\n", "not that commit's file");
                    var newest = GitCopy.Fetch(git, project, "HEAD", into, said.Add, () => { });
                    Must(newest.StartsWith(names[1] + " (2") && newest.EndsWith(") x") && File.ReadAllText(Path.Combine(into, "a.txt")) == "two\n", "the newest: " + newest);
                    foreach (var wrong in new[] { new string('a', 40), names[0].Substring(0, 12) })
                    {
                        bool refused = false; try { GitCopy.Fetch(git, project, wrong, into, said.Add, () => { }); } catch (Exception) { refused = true; }
                        Must(refused, "taken: " + wrong);
                    }
                }
                finally { GitCopy.Delete(at); }
            });
        }
    }
}
