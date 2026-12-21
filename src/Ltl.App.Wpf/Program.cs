// Leonida Test Lab: one program.
//   Leonida Test Lab.exe                 the window
//   Leonida Test Lab.exe --helper        the frame-timer helper (the only part with administrator rights)
//   Leonida Test Lab.exe agent ...       the AI-agent interface (MCP server or command line)
using System;
using System.Linq;

namespace Ltl
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            Os.Use(new WindowsPlatform()); LabScreen.Now = new WindowScreen(); NotOnThisSystem.Told = Diagnostics.Missing;
            // (a folder that cannot be written, such as one inside Program Files, or a results folder on a drive that is gone)
            try { Lab.Init(); }
            catch (Exception e) when (args.Length > 0 && (args[0] == "agent" || args[0] == "--helper")) { Console.Error.WriteLine("The Test Lab cannot use its folder: " + e.Message); return 1; }   // (no window to answer a box: an agent or the helper is told on its error stream)
            catch (Exception e) { System.Windows.MessageBox.Show("The Test Lab cannot use its folder: " + e.Message + "\n\nUnzip it somewhere you can write to, such as a folder on your games drive.", "Leonida Test Lab"); return 1; }
            if (args.Length > 0 && args[0] == "--helper") return Helper.Main(args);
            if (args.Length > 0 && args[0] == "--regression") return MainUi.RegressionTest();
            if (args.Length > 0 && args[0] == "--selftest") return MainUi.SelfTest();
            if (args.Length > 0 && args[0] == "agent") { Native.ToConsole(); return Agent.Main(args.Skip(1).ToArray()); }
            int pi = Array.IndexOf(args, "--play"); if (pi >= 0 && pi + 1 < args.Length) Runner.PlayAsked = MainUi.PlayArg = args[pi + 1];
            // (LTL_PREVIEW=<name>: a preview copy that may open beside the Test Lab in use)
            using (var m = new System.Threading.Mutex(true, "Local\\LeonidaTestLab.Window" + Environment.GetEnvironmentVariable("LTL_PREVIEW"), out bool mine))
            {
                // (--wait: started by a window that is restarting itself; it is closing.)
                if (!mine && args.Contains("--wait")) { try { mine = m.WaitOne(15000); } catch (System.Threading.AbandonedMutexException) { mine = true; } }
                if (!mine) { if (MainUi.PlayArg != null) MainUi.RequestPlay(MainUi.PlayArg); Native.BringToFront(); return 0; }
                Lab.MoveIntoData(); Engine.WriteList();
                // (started: the version an update replaced is not needed any more)
                try { var me = System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName; foreach (var o in System.IO.Directory.GetFiles(System.IO.Path.GetDirectoryName(me), System.IO.Path.GetFileNameWithoutExtension(me) + ".old-*.exe")) try { System.IO.File.Delete(o); } catch { } } catch { }
                new MainUi().Run();
            }
            return 0;
        }
    }
}
