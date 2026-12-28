// A link to a project on a site that runs Forgejo or Gitea (GTA Hub, Codeberg, a build's own site): its page, a branch or its
// releases. Such a site is known by its own answer, not by its name, so one that opens tomorrow works too. GitHub's links are
// read where they are fetched (RunnerFetch.cs).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    sealed class BuildLink
    {
        public string Host, Owner, Repo, At = "";   // At: a release's tag or a branch, "" for the newest
        public bool Release;                         // a link to a release; else to the source code
        public string Api => $"https://{Host}/api/v1/repos/{Owner}/{Repo}";
        public string Git => $"https://{Host}/{Owner}/{Repo}.git";
        public string Page => $"https://{Host}/{Owner}/{Repo}" + (Release ? "/releases" + (At == "" ? "" : "/tag/" + At) : At == "" ? "" : "/src/branch/" + At);

        // null: no such project, so the link is a plain download. get: reads a page, and throws when there is none.
        public static BuildLink Of(string link, Func<string, string> get)
        {
            var m = Regex.Match(link, @"^https?://([^/]+)/([^/?#]+)/([^/?#]+?)(?:\.git)?(?:/(?:(releases)(?:/tag/([^/?#]+)|/latest)?|src/branch/([^?#]+?)))?/?$");
            if (!m.Success || m.Groups[1].Value.Equals("github.com", StringComparison.OrdinalIgnoreCase)) return null;
            bool release = m.Groups[4].Success, page = !release && !m.Groups[6].Success;
            if (page && BuildFile.IsFile(m.Groups[3].Value)) return null;
            var l = new BuildLink { Host = m.Groups[1].Value, Owner = m.Groups[2].Value, Repo = m.Groups[3].Value, Release = release, At = release ? m.Groups[5].Value : m.Groups[6].Value };
            if (Regex.IsMatch(l.Host, @"^(git\.gtahub\.st|codeberg\.org)$", RegexOptions.IgnoreCase)) return l;   // (known: also while they are too busy to answer)
            object Ask(string url) { try { return Json.Parse(get(url)); } catch (Exception skipped) { Diagnostics.Skipped(skipped); return null; } }
            if (!string.IsNullOrEmpty(Json.S(Ask(l.Api), "full_name"))) return l;
            // (git.vodka.build: its pages lead to a website, and only its list of releases to the site the project moved to)
            var first = (Ask(l.Api + "/releases?limit=1") as List<object>)?.FirstOrDefault();
            var home = Regex.Match(Json.S(first, "html_url") ?? "", @"^https://([^/]+)/([^/]+)/([^/]+)/releases/"); if (!home.Success) return null;
            l.Host = home.Groups[1].Value; l.Owner = home.Groups[2].Value; l.Repo = home.Groups[3].Value; return l;
        }
    }
}
