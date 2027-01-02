// Going back to the version before (WayBack.cs has what is kept and how): from the menu, by opening the program kept beside this one, or by
// saying yes when a new version didn't open. Who notices that: the version that installed it, which waits until it has opened (WatchUpdate),
// and the new version itself at its next start (GoBackFirst).
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace Ltl
{
    public partial class MainUi
    {
        static Process opening; static bool updated;   // (the new version, started by this one after an update)
        const string Stays = "Your builds, settings and results stay.";

        static void Log(string what) => U.Log(Lab.R("lab-updates.txt"), $"{DateTime.Now:s} {what}");
        static void OpenProgram(string program) => OwnTemp.Outside(() => opening = Process.Start(new ProcessStartInfo(program, Shell.RestartWith) { UseShellExecute = true, WorkingDirectory = Lab.Root }));

        // ---------------- before there is a window ----------------
        // This program is one kept to go back to, opened under that name. free: no Test Lab is open.
        internal static bool Kept => WayBack.MainOf(ProgramPath) != null;
        internal static void AskBack(bool free, bool notOpened, Func<string, bool> ask, Action<string> tell)
        {
            string main = WayBack.MainOf(ProgramPath), newer = WayBack.After;
            if (WayBack.Program is not { } kept || Path.GetFileName(kept) != Path.GetFileName(ProgramPath)) { tell("There is nothing to go back to any more. You can delete this file:\n\n" + Path.GetFileName(ProgramPath)); return; }
            if (!free) { tell("The Test Lab is open. Close it first, then open this again."); return; }
            if (!ask((notOpened ? $"The new version of the Test Lab, {newer}, didn't open.\n\n" : "") + $"Go back to version {Report.Version}?\n\n{Stays}")) return;
            var wrong = WayBack.Swap(main); if (wrong != null) { tell($"Could not go back: {wrong}. Nothing was changed.\n\nClose everything that uses the Test Lab's folder and try again."); return; }
            Log($"going back from {newer} to {Report.Version}"); OpenProgram(main);
        }
        // The first step of a start. true: the version before was started instead of this one.
        internal static bool GoBackFirst(Func<string, bool> ask, Action<string> tell)
        {
            if (Report.TestCopy || Environment.GetEnvironmentVariable("LTL_PREVIEW") != null) return false;   // (its Lab is another's, or only tried)
            try
            {
                if (!WayBack.Starting(Lab.Get("LabVersionSeen", ""))) return false;
                string to = WayBack.To; bool whole = WayBack.Whole;
                if (!ask($"The Test Lab {Report.Version} didn't open the last time.\n\nGo back to version {to}? {Stays}" + (whole ? "" : $" It is downloaded from the Test Lab's GitHub page first, which can take a few minutes. The Test Lab opens by itself when it is done.") + $"\n\nNo: try {Report.Version} once more.")) return false;
                var wrong = whole ? WayBack.Swap(ProgramPath) : FetchBack(to); if (wrong != null) { tell($"Could not go back to {to}: {wrong}\n\nYou can also download it from https://github.com/{Updates.Repo}/releases and unzip it over this folder."); return false; }
                Log($"going back from {Report.Version} to {to}, as this one didn't open"); OpenProgram(ProgramPath); return true;
            }
            catch (Exception e) { Diagnostics.Log("the way back to the version before", e); return false; }   // (never what keeps the Lab from opening)
        }
        static string FetchBack(string version)
        {
            var dir = Path.Combine(Lab.Cache, "LabUpdate"); var files = Path.Combine(dir, "files"); var packed = Path.Combine(dir, "update" + (Os.Name == "Linux" ? ".tar.gz" : ".zip"));
            try
            {
                var it = Updates.Release(version); if (it == null) return "it is not on the Test Lab's GitHub page.";
                Directory.CreateDirectory(dir); if (Directory.Exists(files)) Directory.Delete(files, true); Net.Download(it.Url, packed, it.Sha256); Updates.Unpack(packed, files);
                var exe = Directory.GetFiles(files, Updates.Program, SearchOption.AllDirectories).FirstOrDefault(); if (Shell.VersionOf(exe) != it.Version3) return "the download holds another version.";
                return Install(exe, true);
            }
            catch (Exception e) { return e.Message; }
        }

        // ---------------- after an update ----------------
        // This version has closed and the new one was started: if that ends before its window was open, the program kept is opened, which asks.
        internal static void WatchUpdate()
        {
            if (!updated) return; var until = DateTime.UtcNow.AddMinutes(2);
            while (opening != null)
            {
                if (WayBack.HasOpened || DateTime.UtcNow > until) return;
                if (opening.HasExited) { if (opening.ExitCode == 0) return; break; }
                System.Threading.Thread.Sleep(250);
            }
            if (WayBack.HasOpened || WayBack.Program is not { } kept) return;
            Log($"the new version {WayBack.After} didn't open" + (opening == null ? "" : $" (it ended with {opening.ExitCode})"));
            try { OwnTemp.Outside(() => Process.Start(new ProcessStartInfo(kept, Shell.RestartWith + " --not-opened") { UseShellExecute = true, WorkingDirectory = Lab.Root })); } catch (Exception e) { Diagnostics.Log("offer the way back", e); }
        }

        // ---------------- in the window ----------------
        void GoBack()
        {
            var to = WayBack.To; if (to == null) return; bool whole = WayBack.Whole;
            if (!Box($"Go back from {Report.Version} to version {to}?\n\n{Stays} What only {Report.Version} can do is gone until you update again." + (whole ? "" : $"\n\n{to} is downloaded again from the Test Lab's GitHub page."), "Go back", $"Go back to {to}")) return;
            if (!whole) { UpdateLab(to); return; }
            var no = playProc != null && !playProc.HasExited || U.PlayingNow() ? "A game is running. Close it first." : Runner.Current != null ? "A benchmark is running. Go back when it is over." : Runner.Warming != null ? "Shaders are being warmed up. Go back when that is done, or stop it."
                : !Runner.BeginCleanup("going back") ? "The Test Lab is busy. Try again in a moment." : null;
            if (no != null) { Box(no, "Go back"); return; }
            var wrong = WayBack.Swap(ProgramPath); if (wrong != null) { Runner.Cleaning = false; EnsureRunner(false); Box("Could not go back: " + wrong + ". Nothing was changed.", "Go back"); return; }
            Log($"going back from {Report.Version} to {to}"); Runner.Stop(); updateWith = null; restarting = true; Restart();
        }
    }
}
