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
        // sha256: the checksum the maker publishes; a download that does not match it, or that has none, is deleted and refused.
        public static void Download(string url, string file, string sha256)
        {
            if (string.IsNullOrWhiteSpace(sha256)) throw new Exception($"{Path.GetFileName(file)} has no published checksum to check it against, so it was not downloaded");
            using (var w = new WebClient()) { w.Headers[HttpRequestHeader.UserAgent] = "Leonida-Test-Lab"; w.DownloadFile(url, file); }
            string got; using (var s = File.OpenRead(file)) using (var h = SHA256.Create()) got = BitConverter.ToString(h.ComputeHash(s)).Replace("-", "");
            if (!string.Equals(got, sha256.Trim(), StringComparison.OrdinalIgnoreCase)) { try { File.Delete(file); } catch { } throw new Exception($"{Path.GetFileName(file)} did not match the checksum its maker publishes: not kept"); }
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
            using (var w = new WebClient()) { w.Headers[HttpRequestHeader.UserAgent] = "Leonida-Test-Lab"; w.DownloadFile(url, file); }
        }
        public static string Get(string url)
        {
            using (var w = new WebClient()) { w.Headers[HttpRequestHeader.UserAgent] = "Leonida-Test-Lab"; w.Encoding = Encoding.UTF8; return w.DownloadString(url); }
        }
    }
}
