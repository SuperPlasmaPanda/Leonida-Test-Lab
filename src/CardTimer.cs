// The Lab's card timer (timer\cardtimer.cpp): a DLL the Lab puts into a game it starts, which times the card's work in
// any build and writes it where the Lab hook would (Local\LTL-timer-<pid>, read by HookReader).
using System.IO;

namespace Ltl
{
    public static class CardTimer
    {
        // The DLL in Data\App (shipped with the Lab: the repo's app\ltl-cardtimer.dll), or beside the Lab; else null.
        public static string Dll()
        {
            foreach (var dir in new[] { Lab.AppDir, System.AppDomain.CurrentDomain.BaseDirectory })
            {
                if (string.IsNullOrEmpty(dir)) continue;
                var f = Path.Combine(dir, "ltl-cardtimer.dll");
                if (File.Exists(f)) return f;
            }
            return null;
        }
    }
}
