// Is there a newer Test Lab: the newest release on its GitHub page against this version.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

namespace Ltl
{
    // One published release of the Test Lab that this system can install.
    public sealed class LabRelease
    {
        public Version Version; public string Number, Page, Notes, Url, Sha256;
        public Version Version3 => new(Version.Major, Version.Minor, Math.Max(0, Version.Build), Math.Max(0, Version.Revision));   // (as the program itself says it: 4.1.0.0)
    }

    // The releases on the Test Lab's GitHub page. All of them are looked through, never GitHub's "latest" alone:
    // that mark is set by hand and stayed on 2.0.13 until 4.0.0.
    public static class LabReleases
    {
        const int PerPage = 100;
        // Newest first. Left out: drafts, pre-releases, a tag without a version, and a release without a file for this system (isOurs).
        // page: the text GitHub answers for page 1, 2, ...
        public static List<LabRelease> Read(Func<int, string> page, Func<string, bool> isOurs)
        {
            var all = new List<LabRelease>();
            for (int n = 1; n <= 20; n++)
            {
                if (!(Json.Parse(page(n)) is List<object> list)) throw new Exception("GitHub's answer was not a list of releases");
                foreach (var r in list)
                {
                    if (Json.B(r, "draft") || Json.B(r, "prerelease") || !(VersionIn(Json.S(r, "tag_name"), out var number) is Version v)) continue;
                    var file = Json.L(r, "assets").FirstOrDefault(a => isOurs(Json.S(a, "name") ?? "")); if (file == null) continue;
                    all.Add(new LabRelease { Version = v, Number = number, Page = Json.S(r, "html_url"), Notes = Json.S(r, "body") ?? "", Url = Json.S(file, "browser_download_url"), Sha256 = (Json.S(file, "digest") ?? "").Replace("sha256:", "") });
                }
                if (list.Count < PerPage) break;
            }
            return all.OrderByDescending(r => r.Version).ToList();
        }
        public static List<LabRelease> Get(string repo, Func<string, bool> isOurs)
        {
            try { return Read(n => Net.Get($"https://api.github.com/repos/{repo}/releases?per_page={PerPage}&page={n}"), isOurs); }
            catch (WebException e) when (Why(e) is string why) { throw new Exception(why, e); }
        }
        // Why GitHub gave no list, in plain words. null: something else.
        static string Why(WebException e)
        {
            int code = e.Response is HttpWebResponse r ? (int)r.StatusCode : 0;
            return code == 403 || code == 429 ? "GitHub answers only so many questions an hour, and this connection has used them up. Try again in an hour"
                : code == 0 ? "no answer from GitHub (is this PC online?)" : null;
        }
        // "v3.0.10" is 3.0.10. Compared as numbers, so it is newer than 3.0.9.
        public static Version VersionIn(string tag, out string number)
        {
            number = Regex.Match(tag ?? "", @"\d+(\.\d+){0,3}").Value;
            return Version.TryParse(number.Contains(".") ? number : number + ".0", out var v) ? v : null;
        }
        // The Windows download by its name, "Leonida-Test-Lab-3.0.0.zip": a release may hold other .zip files.
        public static bool IsWindowsFile(string name) => Regex.IsMatch(name, @"^Leonida-Test-Lab-\d+(\.\d+){1,3}\.zip$", RegexOptions.IgnoreCase);
        public static bool IsLinuxFile(string name) => Regex.IsMatch(name, @"^Leonida-Test-Lab-\d+(\.\d+){1,3}-linux-x64\.tar\.gz$", RegexOptions.IgnoreCase);

        // (the self-test)
        public static void Check()
        {
            string rel(string tag, string files, string more = "") => "{\"tag_name\":\"" + tag + "\",\"html_url\":\"page " + tag + "\"" + more + ",\"assets\":[" + string.Join(",", files.Split('|').Where(f => f != "").Select(f => "{\"name\":\"" + f + "\",\"browser_download_url\":\"get " + f + "\",\"digest\":\"sha256:ab\"}")) + "]}";
            string both(string v) => $"other.zip|Leonida-Test-Lab-{v}.zip|leonida-test-lab-{v}-linux-x64.tar.gz";
            string list(params string[] r) => "[" + string.Join(",", r) + "]";
            void newest(string what, string json, string want, Func<string, bool> ours)
            {
                var got = Read(n => n == 1 ? json : "[]", ours).FirstOrDefault()?.Number; if (got != want) throw new Exception($"{what}: {got ?? "none"} instead of {want ?? "none"}");
            }
            foreach (var ours in new Func<string, bool>[] { IsWindowsFile, IsLinuxFile })
            {
                newest("3.0.10 after 3.0.9", list(rel("v2.0.13", both("2.0.13")), rel("v3.0.9", both("3.0.9")), rel("v3.0.10", both("3.0.10"))), "3.0.10", ours);
                newest("a draft and a pre-release", list(rel("v4.0", both("4.0"), ",\"draft\":true"), rel("v3.9", both("3.9"), ",\"prerelease\":true"), rel("v3.0.0", both("3.0.0"))), "3.0.0", ours);
                newest("a release without a file, and a tag without a version", list(rel("v3.0.2", ""), rel("v3.0.1", "other.zip"), rel("nightly", both("9.9")), rel("v3.0.0", both("3.0.0"))), "3.0.0", ours);
                newest("no release", "[]", null, ours);
                // (a full first page: the next one is read too)
                int asked = 0; var many = Read(n => { asked++; return n == 1 ? list(Enumerable.Range(0, PerPage).Select(i => rel("v2.0." + i, both("2.0." + i))).ToArray()) : list(rel("v3.0.0", both("3.0.0"))); }, ours);
                if (asked != 2 || many.Count != PerPage + 1 || many[0].Number != "3.0.0") throw new Exception($"a second page: {asked} asked, {many.Count} read, newest {many[0].Number}");
            }
            newest("only Linux", list(rel("v3.0.1", "leonida-test-lab-3.0.1-linux-x64.tar.gz"), rel("v3.0.0", both("3.0.0"))), "3.0.0", IsWindowsFile);
            var one = Read(n => list(rel("v3.0.0", both("3.0.0"))), IsWindowsFile)[0];
            if (one.Url != "get Leonida-Test-Lab-3.0.0.zip" || one.Sha256 != "ab" || one.Page != "page v3.0.0") throw new Exception("the wrong file was taken: " + one.Url);
            bool said = false; try { Read(n => "{\"message\":\"Not Found\"}", IsWindowsFile); } catch { said = true; } if (!said) throw new Exception("an answer that is no list was taken for no releases");
        }
    }

    public static class Updates
    {
        // (each system has a download of its own on the release's page)
        static bool Linux => Os.Name == "Linux";
        public static List<LabRelease> Releases() => LabReleases.Get(Repo, Linux ? LabReleases.IsLinuxFile : LabReleases.IsWindowsFile);
        // The newest one if it is newer than this Lab, else null.
        public static LabRelease Newer() => Releases().FirstOrDefault() is LabRelease r && IsNewer(r.Version) ? r : null;
        public static LabRelease Release(string number) => Releases().FirstOrDefault(r => r.Version3.ToString(3) == number);
        // Newer than this Lab. A preview has the number of the version it comes before: the finished one of that number is newer than it.
        public static bool IsNewer(Version v) => v != null && Version.TryParse(Report.Version, out var mine) && (Report.Preview ? v >= mine : v > mine);
        // This Lab as the person is told of it.
        public static string Mine => Report.Version + (Report.Preview ? " preview" : "");
        public static string Program => Linux ? "leonida-test-lab" : "Leonida Test Lab.exe";
        public static void Unpack(string file, string folder)
        {
            System.IO.Directory.CreateDirectory(folder);
            if (!Linux) { System.IO.Compression.ZipFile.ExtractToDirectory(file, folder); return; }
            using (var f = System.IO.File.OpenRead(file)) using (var packed = new System.IO.Compression.GZipStream(f, System.IO.Compression.CompressionMode.Decompress)) System.Formats.Tar.TarFile.ExtractToDirectory(packed, folder, false);
        }
        public static string Repo => Lab.Get("UpdateRepo", Report.Repo);
        public static string NewerVersion(out string page) => NewerVersion(out page, Newer);
        internal static string NewerVersion(out string page, Func<LabRelease> newer)
        {
            page = "https://github.com/" + Repo + "/releases"; if (Report.TestCopy && !Report.Preview) return null;
            var r = newer(); if (r == null) return null;
            page = r.Page ?? page; return r.Number;
        }
    }
}
