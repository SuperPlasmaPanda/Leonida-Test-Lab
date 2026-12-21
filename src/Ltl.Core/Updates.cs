// Is there a newer Test Lab: the newest release on its GitHub page against this version.
using System;

namespace Ltl
{
    public static class Updates
    {
        public static string Repo => Lab.Get("UpdateRepo", Report.Repo);
        public static string NewerVersion(out string page)
        {
            page = "https://github.com/" + Repo + "/releases";
            var j = Json.Parse(Net.Get("https://api.github.com/repos/" + Repo + "/releases/latest")); var tm = System.Text.RegularExpressions.Regex.Match(Json.S(j, "tag_name") ?? "", @"\d+(\.\d+){1,3}"); if (!tm.Success) throw new Exception("the newest release has no version number in its name"); var tag = tm.Value; page = Json.S(j, "html_url") ?? page;
            Version mine, theirs; if (!Version.TryParse(Report.Version, out mine) || !Version.TryParse(tag.Contains(".") ? tag : tag + ".0", out theirs)) return null;
            return theirs > mine ? tag : null;
        }
    }
}
