using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Ltl
{
    internal static class DiagnosticBundle
    {
        const int TailBytes = 64 * 1024;

        internal static bool ValidLabel(string label) =>
            !string.IsNullOrWhiteSpace(label) && label != "." && label != ".." &&
            label.IndexOfAny(Paths.NotInNames) < 0 && !label.EndsWith(".") && !label.EndsWith(" ") &&
            !string.IsNullOrWhiteSpace(Report.BuildName(label).Trim('.'));

        internal static string Redact(string text)
        {
            text = Regex.Replace(text, @"(?im)^.*(?:password|passphrase|authorization|cookie|token|secret|api[_ -]?key)\s*[:=].*$", "[credential line removed]");
            text = Regex.Replace(text, @"(?i)(?:https?|ftp)://[^\s""'<>]+", "[URL]");
            // Quoted and JSON-encoded paths, including UNC shares.
            text = Regex.Replace(text, @"(?i)(?<q>[""'])(?:[A-Z]:[\\/]|\\\\)[^\r\n]*?\k<q>", "\"[path]\"");
            // (Linux: whatever disk or folder it starts at, /run/media/<name>/ too)
            if (Os.Name == "Linux") text = Regex.Replace(text, @"(?m)(?<![\w/:.<>~-])/(?!/)[^\s/]+/[^\r\n]*", "[path]");
            // Drop the remainder of a line containing an unquoted absolute path, including spaces in its name.
            return Regex.Replace(text, @"(?im)(?:[A-Z]:[\\/]|\\\\|(?<!\w)/(?:home|mnt|users)/)[^\r\n]*", "[path]");
        }

        internal static Dictionary<string, string> Prepare(string label, bool redact)
        {
            if (!ValidLabel(label)) throw new ArgumentException("Invalid run name.");
            var dir = Path.Combine(Lab.Export, Report.BuildName(label), Report.RunName(label));
            var entries = new Dictionary<string, string>(); var asked = BugReport.AskedOf(label);   // (a name given in a setting, such as the gamertag, goes wherever it was written)
            void Add(string name, string path)
            {
                if (!File.Exists(path)) return;
                CleanupPlan.CheckPath(path);
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(stream, Encoding.UTF8))
                {
                    var cut = Math.Max(0, stream.Length - TailBytes);
                    stream.Seek(cut, SeekOrigin.Begin);
                    if (cut > 0) reader.ReadLine(); // Skip the first partial line.
                    var buffer = new char[TailBytes];
                    var count = reader.ReadBlock(buffer, 0, buffer.Length);
                    var data = new string(buffer, 0, count);
                    entries.Add(name, (cut > 0 ? "[earlier lines omitted]\n" : "") + (redact ? Redact(BugReport.Without(asked, new[] { data }).First()) : data));
                }
            }
            foreach (var name in new[] { "run.md", "game-log.txt", "game-warnings.txt", "frames-error.txt" })
                Add(name, Path.Combine(dir, name));
            foreach (var kv in new[] { "status", "switches", "tools" })
                Add(kv + ".txt", Lab.R(label + "-" + kv + ".txt"));
            if (entries.Count == 0) throw new FileNotFoundException("No diagnostic files for that run.");
            entries.Add("bundle.txt", $"Leonida Test Lab {Report.Version}\nPath filtering enabled: {redact}\nReview the selected text for sensitive information before sharing.\n");
            return entries;
        }

        internal static void Write(string destination, Dictionary<string, string> entries)
        {
            string staging = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var zip = ZipFile.Open(staging, ZipArchiveMode.Create))
                    foreach (var kv in entries)
                        using (var writer = new StreamWriter(zip.CreateEntry(kv.Key).Open(), new UTF8Encoding(false)))
                            writer.Write(kv.Value);
                if (File.Exists(destination)) File.Replace(staging, destination, null);
                else File.Move(staging, destination);
            }
            finally { if (File.Exists(staging)) File.Delete(staging); }
        }
    }
}
