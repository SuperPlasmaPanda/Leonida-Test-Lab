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
        // sha256: the checksum the maker publishes; a download that does not match it is deleted and refused.
        public static void Download(string url, string file, string sha256 = null)
        {
            using (var w = new WebClient()) { w.Headers[HttpRequestHeader.UserAgent] = "Leonida-Test-Lab"; w.DownloadFile(url, file); }
            if (string.IsNullOrEmpty(sha256)) return;
            string got; using (var s = File.OpenRead(file)) using (var h = SHA256.Create()) got = BitConverter.ToString(h.ComputeHash(s)).Replace("-", "");
            if (!string.Equals(got, sha256.Trim(), StringComparison.OrdinalIgnoreCase)) { try { File.Delete(file); } catch { } throw new Exception($"{Path.GetFileName(file)} did not match the checksum its maker publishes: not kept"); }
        }
        public static string Get(string url)
        {
            using (var w = new WebClient()) { w.Headers[HttpRequestHeader.UserAgent] = "Leonida-Test-Lab"; w.Encoding = Encoding.UTF8; return w.DownloadString(url); }
        }
    }
}
