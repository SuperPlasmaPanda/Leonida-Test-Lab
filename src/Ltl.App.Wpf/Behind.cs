// The Lab's windows stay behind the person's while an AI agent uses them: a window, box or menu that opens then doesn't come to the
// front and doesn't take the keyboard. Always in a Lab started for a try (LTL_BEHIND=1), and in the Lab in use for some seconds after an
// agent's request, unless the person has it in front at that moment. A click in it, the taskbar and Alt+Tab bring it to the front as ever.
// Windows asks a thread's own hook before one of its windows is made active or put on the screen; it hears of this program's windows only.
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Ltl
{
    static class Behind
    {
        internal static readonly bool Always = Environment.GetEnvironmentVariable("LTL_BEHIND") == "1";
        static long until; static IntPtr hook, last; static HookProc kept; static bool person, refused; static DispatcherTimer watch;   // (last: the person's window that was in front; person: they brought ours there)
        internal static IntPtr Overlay;   // (never put at the back: it lies over the game, takes no click and no keyboard, and the game is kept just under it)
        internal static bool Now => Always || Environment.TickCount64 < until;

        // On the window's thread. For so long nothing of the Lab's comes to the front.
        internal static void For(int ms) { if (!Always && Ours(GetForegroundWindow())) return; until = Environment.TickCount64 + ms; Start(); }
        internal static void Start()
        {
            if (hook == IntPtr.Zero) hook = SetWindowsHookExW(5, kept = Asked, IntPtr.Zero, GetCurrentThreadId());
            Look(); if (watch != null) { watch.Start(); return; }
            watch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) }; watch.Tick += (s, e) => { Look(); if (Now) return; watch.Stop(); UnhookWindowsHookEx(hook); hook = IntPtr.Zero; person = false; }; watch.Start();
        }
        // Front or not, whatever way it came there: the window that was in front gets its place and the keyboard back.
        static void Look()
        {
            if (Now && !person) PutBack();
            var front = GetForegroundWindow(); if (front != IntPtr.Zero && !Ours(front)) { last = front; person = refused = false; return; }
            if (person || !Now || last == IntPtr.Zero || (front == IntPtr.Zero && !refused)) return;
            refused = false; SetForegroundWindow(last);
        }
        // A menu or a drop-down is made to lie over everything: put at the back as well.
        internal static void PutBack() => EnumThreadWindows(GetCurrentThreadId(), (h, l) => { if (h != Overlay && (GetWindowLongW(h, -20) & 8) != 0) { SetWindowPos(h, -2, 0, 0, 0, 0, 0x13); SetWindowPos(h, 1, 0, 0, 0, 0, 0x13); } return true; }, IntPtr.Zero);
        static IntPtr Asked(int what, IntPtr window, IntPtr about)
        {
            if (what == 5 && Now)   // (HCBT_ACTIVATE)
            {
                if (Marshal.ReadInt32(about) != 0 || Ours(GetForegroundWindow()) && person || Switching()) person = true; else { refused = true; return 1; }
            }
            if (what == 3 && Now && !person && (Marshal.ReadInt32(Marshal.ReadIntPtr(about), Style) & 0x40000000) == 0) Marshal.WriteIntPtr(about, IntPtr.Size, 1);   // (HCBT_CREATEWND, no child: put at the very back, HWND_BOTTOM)
            return CallNextHookEx(IntPtr.Zero, what, window, about);
        }
        const int Style = 48;   // (CREATESTRUCTW.style on 64-bit Windows: four pointers and four numbers before it)
        // The person is picking a window: the taskbar or Alt+Tab is what is in front.
        static bool Switching()
        {
            var name = new System.Text.StringBuilder(64); GetClassNameW(GetForegroundWindow(), name, 64);
            return name.ToString() is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "XamlExplorerHostIslandWindow" or "MultitaskingViewFrame" or "TaskSwitcherWnd" or "ForegroundStaging" or "TopLevelWindowForOverflowXamlIsland";
        }
        static bool Ours(IntPtr window) { if (window == IntPtr.Zero) return false; GetWindowThreadProcessId(window, out int id); return id == Environment.ProcessId; }

        delegate IntPtr HookProc(int what, IntPtr window, IntPtr about); delegate bool Each(IntPtr window, IntPtr about);
        [DllImport("user32.dll")] static extern bool EnumThreadWindows(uint thread, Each f, IntPtr about);
        [DllImport("user32.dll")] static extern int GetWindowLongW(IntPtr window, int index);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint how);
        [DllImport("user32.dll")] static extern IntPtr SetWindowsHookExW(int kind, HookProc f, IntPtr module, uint thread);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int what, IntPtr window, IntPtr about);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr window, out int process);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(IntPtr window, System.Text.StringBuilder name, int most);
    }
}
