// The starter: the small "Leonida Test Lab.exe" of the Windows download. The Update button of a Lab before 3.0 (.NET
// Framework) takes only a .NET Framework program of that name, and copies only it and Data\App. The real 3.0 program is
// neither, so it travels in Data\App\Program. The first start puts it in this file's place and starts it: from then on
// "Leonida Test Lab.exe" is the real one, for shortcuts and the taskbar too. Every later update comes the same way.
//
// Safe to cut off anywhere: the real program is used only when its checksum is right, it is moved, never copied over
// anything, and the program before it stays beside it (.old-<time>.exe) until the new one runs. The next start goes on
// from what it finds, or puts the version before back.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Ltl
{
    static class Starter
    {
        const string Name = "Leonida Test Lab", Releases = "https://github.com/SuperPlasmaPanda/Leonida-Test-Lab/releases";
        // (Exe: this program's place, as it was when it started. Next: the real program on its way there.)
        static readonly string Exe = typeof(Starter).Assembly.Location, Folder = Path.GetDirectoryName(Exe), Stem = Path.GetFileNameWithoutExtension(Exe);
        static readonly string Next = Path.Combine(Folder, Stem + ".new.exe"), Parts = Path.Combine(Folder, "Data", "App", "Program");
        static readonly string Packed = Path.Combine(Parts, Name + ".program"), Sum = Packed + ".sha256";

        [STAThread]
        static int Main(string[] args)
        {
            // (an agent, the helper and the self-tests: no box, there may be nobody to answer it)
            bool quiet = args.Length > 0 && new[] { "agent", "--helper", "--selftest", "--regression" }.Contains(args[0]);
            string told = null;
            // One starter at a time in a folder: a second one waits, finds the real program in place, and starts it (which
            // brings the window that is already open to the front).
            using (var one = new Mutex(false, "Local\\LeonidaTestLab.Starter." + Hex(Encoding.UTF8.GetBytes(Exe.ToLowerInvariant())).Substring(0, 32)))
            {
                try { one.WaitOne(TimeSpan.FromMinutes(2)); } catch (AbandonedMutexException) { }
                // (a virus scanner may hold a new file for a moment: tried for five seconds; each try goes on from what is there)
                try { for (int i = 0; i < 10; i++) try { told = null; if (IsStarter(Exe)) told = Place(); break; } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { told = Refused(e); Thread.Sleep(500); } }
                catch (Exception e) { told = Refused(e); }
                finally { try { one.ReleaseMutex(); } catch (ApplicationException) { } }
            }
            if (told != null) { if (quiet) Console.Error.WriteLine(told); else MessageBox.Show(told, Name, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            if (!File.Exists(Exe) || IsStarter(Exe)) return 1;
            // (not through the shell: this program was allowed to start, and the real one came with it)
            using (var p = Process.Start(new ProcessStartInfo(Exe, Rest(Environment.CommandLine)) { UseShellExecute = false, WorkingDirectory = Environment.CurrentDirectory }))
            {
                if (!quiet) return 0;
                p.WaitForExit(); return p.ExitCode;
            }
        }

        // Puts the real program in this one's place. null: done; else what to tell.
        static string Place()
        {
            var want = File.Exists(Sum) ? File.ReadAllText(Sum).Trim() : "";
            if (Whole(Packed, want)) { File.Delete(Next); File.Move(Packed, Next); }
            else if (!Whole(Next, want)) return Before();
            Swap(Next);
            try { Directory.Delete(Parts, true); } catch { }   // (only its checksum is left in there)
            return null;
        }

        // The real program is missing or damaged: an update that was cut off goes back to the version before, when it is still here.
        static string Before()
        {
            var old = Directory.GetFiles(Folder, Stem + ".old-*.exe").Where(f => !IsStarter(f) && Version(f) != null).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
            if (old == null)
                return "A part of the Test Lab is missing or damaged beside this program (Data\\App\\Program).\n\nUnzip the whole download into a folder, not only this file, and start it there. If that does not help, download it again:\n" + Releases;
            var back = Path.Combine(Folder, Stem + ".back.exe"); File.Copy(old, back, true); var was = Version(old);
            Swap(back);
            return $"The update to {typeof(Starter).Assembly.GetName().Version.ToString(3)} was cut off before all of it was copied, so version {was} is back in place. Nothing of yours was changed.\n\nPress Update again to try once more.";
        }

        // A program that runs can be renamed but not overwritten: Windows' own replace renames this one to .old-<time>.exe and
        // the new one to this one's name. Stopped between the two, the second is done here, or the first undone.
        static void Swap(string with)
        {
            var old = Path.Combine(Folder, Stem + $".old-{DateTime.Now:HHmmssfff}.exe");
            try { File.Replace(with, Exe, old, true); }
            catch when (!File.Exists(Exe) && File.Exists(old)) { try { File.Move(with, Exe); } catch { File.Move(old, Exe); throw; } }
        }

        static string Refused(Exception e) => "The Test Lab could not be put in place: " + e.Message
            + (e is UnauthorizedAccessException ? "\n\nThe folder cannot be written, or another program holds the file. Move the Test Lab's whole folder to a place you can write to, such as your games drive, and start it again."
                                                : "\n\nClose other copies of the Test Lab and start it again. Nothing of yours was changed.");

        // Is the file there now this small program? Read from the file itself: Windows answers a question about the version of a
        // program that runs from memory, so after the swap this one's own name still "was" the starter (22 Dec 2026).
        static bool IsStarter(string exe) => new FileInfo(exe).Length < 1000000 && Encoding.Unicode.GetString(File.ReadAllBytes(exe)).Contains(Name + " starter");
        static string Version(string exe) { try { var v = FileVersionInfo.GetVersionInfo(exe); return v.ProductName == Name ? $"{v.FileMajorPart}.{v.FileMinorPart}.{v.FileBuildPart}" : null; } catch { return null; } }
        static bool Whole(string file, string want)
        {
            if (want.Length != 64 || !File.Exists(file)) return false;
            using (var f = File.OpenRead(file)) using (var sha = new SHA256CryptoServiceProvider()) return Hex(sha.ComputeHash(f), false).Equals(want, StringComparison.OrdinalIgnoreCase);
        }
        static string Hex(byte[] b, bool hash = true) { if (hash) using (var sha = new SHA256CryptoServiceProvider()) b = sha.ComputeHash(b); return BitConverter.ToString(b).Replace("-", ""); }
        // The command line without the program's own name, exactly as it was given.
        static string Rest(string line)
        {
            int i = 0; bool q = false;
            for (; i < line.Length; i++) { if (line[i] == '"') q = !q; else if (!q && char.IsWhiteSpace(line[i])) break; }
            return line.Substring(i).TrimStart();
        }
    }
}
