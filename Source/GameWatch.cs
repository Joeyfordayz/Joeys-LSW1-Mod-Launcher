// Notices when the game is started by something other than the launcher (a shortcut, a script, a command prompt).
// Every game the launcher starts carries a mark, so those are left alone, including ones started without mods.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace LswLauncher
{
    public class GameWatch
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct PROCESSENTRY32W
        {
            public int size, usage, id; public IntPtr heap; public int module, threads, parent, priority, flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string file;
        }
        [DllImport("kernel32", SetLastError = true)] static extern IntPtr CreateToolhelp32Snapshot(uint what, int pid);
        [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern bool Process32FirstW(IntPtr h, ref PROCESSENTRY32W e);
        [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern bool Process32NextW(IntPtr h, ref PROCESSENTRY32W e);
        [DllImport("kernel32", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageNameW(IntPtr p, int flags, StringBuilder path, ref int size);
        [DllImport("kernel32")] static extern uint WaitForSingleObject(IntPtr h, uint ms);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateEventW(IntPtr sec, bool manual, bool set, string name);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr OpenEventW(uint access, bool inherit, string name);
        [DllImport("kernel32")] static extern bool DuplicateHandle(IntPtr from, IntPtr h, IntPtr to, out IntPtr result, uint access, bool inherit, uint options);
        [DllImport("kernel32")] static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32")] static extern bool CloseHandle(IntPtr h);
        const uint SYNCHRONIZE = 0x100000, QUERY_LIMITED = 0x1000, WAIT_TIMEOUT = 0x102;
        const string Prefix = @"Local\JoeysLSW1Launcher.";

        // ---- the mark: a named event that the game's own process holds, so it lasts exactly as long as the game
        // "Starting" exists while a game has been created but isn't marked yet.
        public static IntPtr BeginStart() { return CreateEventW(IntPtr.Zero, true, false, Prefix + "Starting"); }
        public static void EndStart(IntPtr h) { if (h != IntPtr.Zero) CloseHandle(h); }
        public static void Mark(IntPtr process, int id)
        {
            IntPtr h = CreateEventW(IntPtr.Zero, true, false, Prefix + "Game." + id), copy;
            if (h != IntPtr.Zero && DuplicateHandle(GetCurrentProcess(), h, process, out copy, 0, false, 2)) CloseHandle(h);
        }
        static bool Exists(string name)
        {
            var h = OpenEventW(SYNCHRONIZE, false, Prefix + name);
            if (h != IntPtr.Zero) { CloseHandle(h); return true; }
            return Marshal.GetLastWin32Error() == 5;             // there, but made by a launcher running as administrator
        }

        // ---- watching
        readonly Mutex only = new Mutex(false, Prefix + "Watcher");   // with two launchers open, just one of them watches
        readonly HashSet<int> seen = new HashSet<int>();
        IntPtr game;                                             // the running game, to notice cheaply when it ends
        bool mine, first = true; int skip;
        public bool Running;

        // Call often, always from the same thread. Returns the id of a game that something else just started, or 0.
        public int Look(string exe)
        {
            if (game != IntPtr.Zero)
            {
                if (WaitForSingleObject(game, 0) == WAIT_TIMEOUT) return 0;
                CloseHandle(game); game = IntPtr.Zero;
            }
            if (skip > 0) { skip--; return 0; }
            var now = Games();
            Running = now.Count > 0;
            seen.IntersectWith(now.Keys);
            int found = 0;
            foreach (var g in now)
            {
                if (seen.Contains(g.Key)) continue;
                if (Exists("Starting")) return 0;                // look again in a moment
                seen.Add(g.Key);
                if (!first && !Exists("Game." + g.Key) && !Exists("Game." + g.Value) && SameFile(g.Key, exe)) found = g.Key;
            }
            first = false;
            if (!mine) { try { mine = only.WaitOne(0); } catch (AbandonedMutexException) { mine = true; } }
            if (found == 0 && now.Count == 1)
                foreach (var id in now.Keys) { game = OpenProcess(SYNCHRONIZE, false, id); if (game == IntPtr.Zero) skip = 5; }
            return mine ? found : 0;
        }

        // process id, and the id of whatever started it
        static Dictionary<int, int> Games()
        {
            var r = new Dictionary<int, int>();
            var h = CreateToolhelp32Snapshot(2, 0);
            if (h == new IntPtr(-1)) return r;
            var e = new PROCESSENTRY32W(); e.size = Marshal.SizeOf(typeof(PROCESSENTRY32W));
            for (bool ok = Process32FirstW(h, ref e); ok; ok = Process32NextW(h, ref e))
                if (string.Equals(e.file, Engine.ExeName, StringComparison.OrdinalIgnoreCase)) r[e.id] = e.parent;
            CloseHandle(h);
            return r;
        }

        // Another copy of the game in another folder is none of the launcher's business.
        static bool SameFile(int id, string exe)
        {
            var h = OpenProcess(QUERY_LIMITED, false, id);
            if (h == IntPtr.Zero || exe == null) return false;
            var path = new StringBuilder(1024); int n = path.Capacity;
            bool ok = QueryFullProcessImageNameW(h, 0, path, ref n);
            CloseHandle(h);
            return ok && string.Equals(Path.GetFullPath(path.ToString()), Path.GetFullPath(exe), StringComparison.OrdinalIgnoreCase);
        }

        // ---- Windows only lets the program in front open a window in front. The launcher may be minimized when a script
        // starts the game, so it takes that place for a moment and hands it on to the game.
        [DllImport("user32")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr w);
        [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr w, out uint pid);
        [DllImport("user32")] static extern bool AttachThreadInput(uint a, uint b, bool attach);
        [DllImport("kernel32")] static extern uint GetCurrentThreadId();
        [DllImport("user32")] static extern bool AllowSetForegroundWindow(int pid);
        [DllImport("user32")] static extern bool IsWindowEnabled(IntPtr w);

        public static bool HasDialogOpen(IntPtr window) { return !IsWindowEnabled(window); }
        public static void TakeFront(IntPtr window)
        {
            uint pid, me = GetCurrentThreadId(), other = GetWindowThreadProcessId(GetForegroundWindow(), out pid);
            bool joined = other != 0 && other != me && AttachThreadInput(me, other, true);
            SetForegroundWindow(window);
            if (joined) AttachThreadInput(me, other, false);
        }
        public static void GiveFront(int pid) { AllowSetForegroundWindow(pid); }
    }
}
