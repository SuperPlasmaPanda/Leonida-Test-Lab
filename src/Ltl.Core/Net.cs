// Downloads from makers' own servers, checked against the checksum they publish.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Ltl
{
    public static class Net
    {
        static Net() { ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | (SecurityProtocolType)12288; }
        // sha256: the checksum the maker publishes; a download that does not match it, or that has none, is refused and not kept.
        public static void Download(string url, string file, string sha256)
        {
            if (string.IsNullOrWhiteSpace(sha256)) throw new Exception($"{Path.GetFileName(file)} has no published checksum to check it against, so it was not downloaded");
            Whole(url, file, part =>
            {
                string got; using (var s = File.OpenRead(part)) using (var h = SHA256.Create()) got = BitConverter.ToString(h.ComputeHash(s)).Replace("-", "");
                if (!string.Equals(got, sha256.Trim(), StringComparison.OrdinalIgnoreCase)) throw new Exception($"{Path.GetFileName(file)} did not match the checksum its maker publishes: not kept");
            });
        }
        // A list of Microsoft's own, which has no checksum that holds: the one its channel file names for the Visual Studio catalogue did not
        // fit the file Microsoft served (Dec 2026), and every compile stopped there. That checksum came over the same connection from the
        // same place, so what vouches for the list is that it is sent, to the end, by Microsoft's own host over https. What the list names is still checked
        // file by file (Download).
        public static void DownloadMicrosoft(string url, string file)
        {
            if (!IsMicrosoft(new Uri(url))) throw new Exception("not an address of Microsoft's: " + url);
            Whole(url, file, null, IsMicrosoft);
        }
        internal static bool IsMicrosoft(Uri u) => u.Scheme == "https" && u.Host.EndsWith(".microsoft.com", StringComparison.OrdinalIgnoreCase);
        // Into <file>.part, and in its place once it is all there and good: a download cut off half-way was taken for the whole file later.
        static void Whole(string url, string file, Action<string> good = null, Func<Uri, bool> from = null)
        {
            var part = file + ".part";
            try
            {
                using (var w = new Sent()) { w.Headers[HttpRequestHeader.UserAgent] = "Leonida-Test-Lab"; w.DownloadFile(url, part); if (from != null && !(w.By is { } by && from(by))) throw new Exception($"{Path.GetFileName(file)} was sent by {w.By?.Host ?? "nobody known"}: not kept"); }
                good?.Invoke(part); File.Move(part, file, true);
            }
            finally { try { File.Delete(part); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
        }
        // A file of a GitHub release (https://github.com/<owner>/<repo>/releases/download/<tag>/<name>), checked against the
        // checksum GitHub publishes for it.
        public static void DownloadRelease(string url, string file)
        {
            var m = Regex.Match(url, @"github\.com/([^/]+)/([^/]+)/releases/download/([^/]+)/([^/?#]+)");
            if (!m.Success) throw new Exception("not a GitHub release file: " + url);
            var rel = Json.Parse(Get($"https://api.github.com/repos/{m.Groups[1].Value}/{m.Groups[2].Value}/releases/tags/{m.Groups[3].Value}"));
            var asset = Json.L(rel, "assets").FirstOrDefault(a => Json.S(a, "name") == Uri.UnescapeDataString(m.Groups[4].Value));
            Download(url, file, (Json.S(asset, "digest") ?? "").Replace("sha256:", ""));
        }
        // A build the person gave the link of (its source, as GitHub zips it): no checksum exists for it; what it is, is
        // the person's choice. Never for a tool the Test Lab runs itself (those go through Download, checked).
        public static void DownloadBuild(string url, string file)
        {
            Whole(url, file);
        }
        // (knows who sent the file in the end, after any redirect)
        sealed class Sent : WebClient { public Uri By; protected override WebResponse GetWebResponse(WebRequest q) { var r = base.GetWebResponse(q); By = r?.ResponseUri; return r; } }
        public static string Get(string url)
        {
            using (var w = new WebClient()) { w.Headers[HttpRequestHeader.UserAgent] = "Leonida-Test-Lab"; w.Encoding = Encoding.UTF8; return w.DownloadString(url); }
        }
    }
}
