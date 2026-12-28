// Git, as the Test Lab uses it: one commit of a project into a folder, and a build pack's patches.
using System;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace Ltl
{
    static class GitCopy
    {
        // One commit into a new folder: what is its whole name, or HEAD or a branch (refs/heads/...) for the newest. Gives its name,
        // date and first line. A commit's name is made from all that is in it, and Git checks what it gets against that
        // name: a copy of a project gives the very same files as the project itself did, or it fails.
        public static string Fetch(string git, string from, string what, string dir, Action<string> log, Action check)
        {
            if (!Regex.IsMatch(what, "^([0-9a-f]{40}|HEAD|refs/heads/.+)$")) throw new Exception("not a whole commit name: " + what);
            Delete(dir); Directory.CreateDirectory(dir);
            Must(git, dir, log, check, "init", "--quiet");
            Must(git, dir, log, check, "fetch", "--quiet", "--depth", "1", "--no-tags", from, what);
            Must(git, dir, log, check, "checkout", "--quiet", "--detach", "FETCH_HEAD");
            var told = ""; Must(git, dir, s => told = s, check, "log", "-1", "--format=%H (%cI) %s"); return told;
        }
        static void Must(string git, string dir, Action<string> log, Action check, params string[] args)
        {
            if (!Run(git, dir, log, check, args)) throw new Exception("Git could not get the source code (" + args[0] + " failed; the build log says why)");
        }

        // check: throws when the person stops the test; Git is ended then.
        public static bool Run(string git, string dir, Action<string> log, Action check, params string[] args)
        {
            var psi = new ProcessStartInfo(git) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true, WorkingDirectory = dir };
            // (line ends as they are in the project, long paths on Windows, and never a question for a name and password, nothing left running)
            foreach (var a in new[] { "-c", "core.autocrlf=false", "-c", "core.eol=lf", "-c", "core.longpaths=true", "-c", "credential.helper=", "-c", "gc.auto=0", "-c", "maintenance.auto=false" }) psi.ArgumentList.Add(a);
            foreach (var a in args) psi.ArgumentList.Add(a);
            psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
            using (var p = Process.Start(psi))
            {
                var said = p.StandardError.ReadToEndAsync(); var other = p.StandardOutput.ReadToEndAsync();
                try { while (!p.WaitForExit(200)) check(); }
                catch { try { p.Kill(true); p.WaitForExit(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } throw; }
                var text = (other.Result + said.Result).Trim(); if (text != "") log(text);
                return p.ExitCode == 0;
            }
        }

        // (Git marks its own files read-only, and Windows does not delete such a file)
        public static void Delete(string dir)
        {
            if (!Directory.Exists(dir)) return;
            if (OperatingSystem.IsWindows()) foreach (var f in Directory.EnumerateFiles(dir, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint })) if ((File.GetAttributes(f) & FileAttributes.ReadOnly) != 0) File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(dir, true);
        }
    }
}
