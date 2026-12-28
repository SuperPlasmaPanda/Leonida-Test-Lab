using System;
using System.IO;
using System.Linq;

namespace Ltl
{
    // Keep staging and rollback on the same volume, one level below the report scanner.
    internal static class RunExport
    {
        internal static void Replace(string target, string label, Action<string> write)
        {
            string root = Path.Combine(Path.GetDirectoryName(target), ".ltl-export");
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            CheckDirectory(Path.GetDirectoryName(target));
            Directory.CreateDirectory(root);
            CheckDirectory(root);
            string previous = Path.Combine(root, Path.GetFileName(target) + ".previous");
            Recover(target, previous);
            string stage = Path.Combine(root, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stage);
            try
            {
                if (Directory.Exists(target)) CheckDirectory(target);
                var note = Path.Combine(target, "note.txt");
                var saved = Path.Combine(stage, "note.txt");
                if (File.Exists(note)) File.Copy(note, saved);
                FirstTry.Carry(target, stage);
                write(stage);
                var data = Json.Parse(File.ReadAllText(Path.Combine(stage, "run.json")));
                if (Json.S(data, "label") != label || new FileInfo(Path.Combine(stage, "run.md")).Length == 0)
                    throw new InvalidDataException("Incomplete report for " + label);
                if (Directory.Exists(target))
                {
                    Directory.Move(target, previous);
                    try
                    {
                        // A concurrent note edit must survive, even if it arrived during analysis.
                        var current = Path.Combine(previous, "note.txt");
                        if (File.Exists(current) != File.Exists(saved) ||
                            (File.Exists(current) && !File.ReadAllBytes(current).SequenceEqual(File.ReadAllBytes(saved))))
                            throw new IOException("The run note changed during export. Retry the export.");
                        Directory.Move(stage, target);
                    }
                    catch { Recover(target, previous); throw; }
                    Archive(previous);
                }
                else Directory.Move(stage, target);
            }
            finally
            {
                if (Directory.Exists(stage))
                    try { Directory.Delete(stage, true); }
                    catch (Exception e) { Warn(stage, e); }
            }
        }

        static void CheckDirectory(string path)
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Refusing to replace a linked report folder: " + path);
        }

        static void Warn(string path, Exception e) =>
            U.Log(Lab.R("runner-errors.txt"), $"{DateTime.Now:s} export {path}: {e.Message}");

        // Retain replaced reports, including any user-added files, outside the run index.
        static void Archive(string previous)
        {
            try { Directory.Move(previous, previous + "-" + Guid.NewGuid().ToString("N")); }
            catch (IOException e) { Warn(previous, e); }
            catch (UnauthorizedAccessException e) { Warn(previous, e); }
        }

        static void Recover(string target, string previous)
        {
            if (!Directory.Exists(previous)) return;
            CheckDirectory(previous);
            if (Directory.Exists(target)) Archive(previous);
            else Directory.Move(previous, target);
        }

        internal static void RecoverPending(string export)
        {
            foreach (var build in Directory.GetDirectories(export))
            {
                var root = Path.Combine(build, ".ltl-export");
                try
                {
                    if (!Directory.Exists(root)) continue;
                    CheckDirectory(build);
                    CheckDirectory(root);
                    foreach (var previous in Directory.GetDirectories(root, "*.previous"))
                    {
                        var name = Path.GetFileNameWithoutExtension(previous);
                        if (System.Text.RegularExpressions.Regex.IsMatch(name, @"^(run|warm|r\d+)$"))
                            Recover(Path.Combine(build, name), previous);
                    }
                }
                catch (Exception e) { Warn(root, e); }
            }
        }

        internal static void WriteIndex(string path, string contents)
        {
            var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                U.Write(tmp, contents);
                if (File.Exists(path)) File.Replace(tmp, path, null);
                else File.Move(tmp, path);
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }
    }
}
