// The Lab's card timer (timer\cardtimer.cpp): a DLL the Lab puts into a game it starts, which times the card's work in
// any build and writes it where the Lab hook would (Local\LTL-timer-<pid>, read by HookReader).
using System.IO;

namespace Ltl
{
    public static class CardTimer
    {
        // The DLL beside the Lab, or null.
        public static string Dll()
        {
            var f = Path.Combine(System.AppDomain.CurrentDomain.BaseDirectory, "ltl-cardtimer.dll");
            return File.Exists(f) ? f : null;
        }
    }
}
