// Is there a newer Test Lab: the newest release on its GitHub page against this version.
using System;

namespace Ltl
{
    public static class Updates
    {
        // Each system has a download of its own on the release's page. (The Windows one stays the only .zip: Labs before 3.0 take the first .zip there is.)
        const string LinuxEnd = "-linux-x64.tar.gz";
        static bool Linux => Os.Name == "Linux";
        public static bool IsOurs(string download) => (download ?? "").EndsWith(Linux ? LinuxEnd : ".zip", StringComparison.OrdinalIgnoreCase);
        public static string Program => Linux ? "leonida-test-lab" : "Leonida Test Lab.exe";
        public static void Unpack(string file, string folder)
        {
            System.IO.Directory.CreateDirectory(folder);
            if (!Linux) { System.IO.Compression.ZipFile.ExtractToDirectory(file, folder); return; }
            using (var f = System.IO.File.OpenRead(file)) using (var packed = new System.IO.Compression.GZipStream(f, System.IO.Compression.CompressionMode.Decompress)) System.Formats.Tar.TarFile.ExtractToDirectory(packed, folder, false);
        }
        public static string Repo => Lab.Get("UpdateRepo", Report.Repo);
        public static string NewerVersion(out string page)
        {
            page = "https://github.com/" + Repo + "/releases"; if (Report.TestCopy) return null;
            var j = Json.Parse(Net.Get("https://api.github.com/repos/" + Repo + "/releases/latest")); var tm = System.Text.RegularExpressions.Regex.Match(Json.S(j, "tag_name") ?? "", @"\d+(\.\d+){1,3}"); if (!tm.Success) throw new Exception("the newest release has no version number in its name"); var tag = tm.Value; page = Json.S(j, "html_url") ?? page;
            Version mine, theirs; if (!Version.TryParse(Report.Version, out mine) || !Version.TryParse(tag.Contains(".") ? tag : tag + ".0", out theirs)) return null;
            return theirs > mine ? tag : null;
        }
    }
}
