// Starts the game with DLL mods loaded into it. This is what replaces an ASI loader.
//
//   1. Start LegoStarwars.exe paused, before any of its own code has run
//   2. For each mod, have the game's process call LoadLibraryW on the mod's file
//   3. Let the game run
//
// The mod files stay in the launcher's Mods folder. Nothing is copied into the game.
// This must be built as a 32-bit program, because LoadLibraryW has to be at the same
// address here as in the (32-bit) game.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace LswLauncher
{
    public class NeedsAdminException : Exception { }

    public static class GameStarter
    {
        const uint CREATE_SUSPENDED = 0x4, MEM_COMMIT_RESERVE = 0x3000, MEM_RELEASE = 0x8000, PAGE_READWRITE = 0x4;
        const int ERROR_ELEVATION_REQUIRED = 740;
        const uint LoadTimeoutMs = 20000;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct STARTUPINFO
        {
            public int cb; public string reserved, desktop, title;
            public int x, y, xSize, ySize, xChars, yChars, fill, flags;
            public short show, reserved2; public IntPtr reserved3, stdIn, stdOut, stdErr;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct PROCESS_INFORMATION { public IntPtr process, thread; public int processId, threadId; }

        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CreateProcessW(string app, StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string dir, ref STARTUPINFO si, out PROCESS_INFORMATION pi);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr GetModuleHandleW(string name);
        [DllImport("kernel32", CharSet = CharSet.Ansi, SetLastError = true, ExactSpelling = true)] static extern IntPtr GetProcAddress(IntPtr module, string name);
        [DllImport("kernel32", SetLastError = true)] static extern IntPtr VirtualAllocEx(IntPtr p, IntPtr addr, UIntPtr size, uint type, uint protect);
        [DllImport("kernel32", SetLastError = true)] static extern bool VirtualFreeEx(IntPtr p, IntPtr addr, UIntPtr size, uint type);
        [DllImport("kernel32", SetLastError = true)] static extern bool WriteProcessMemory(IntPtr p, IntPtr addr, byte[] data, UIntPtr size, out UIntPtr written);
        [DllImport("kernel32", SetLastError = true)] static extern IntPtr CreateRemoteThread(IntPtr p, IntPtr sec, UIntPtr stack, IntPtr start, IntPtr arg, uint flags, IntPtr id);
        [DllImport("kernel32", SetLastError = true)] static extern uint WaitForSingleObject(IntPtr h, uint ms);
        [DllImport("kernel32", SetLastError = true)] static extern bool GetExitCodeThread(IntPtr h, out uint code);
        [DllImport("kernel32", SetLastError = true)] static extern uint ResumeThread(IntPtr h);
        [DllImport("kernel32", SetLastError = true)] static extern bool TerminateProcess(IntPtr h, uint code);
        [DllImport("kernel32")] static extern bool CloseHandle(IntPtr h);

        // continueWithout is asked, with the names of any mods that failed, before the game runs any code.
        // Returns the game's process id, or 0 if the answer was no.
        public static int Start(string exe, IList<string> dlls, Func<List<string>, bool> continueWithout)
        {
            if (IntPtr.Size != 4) throw new InvalidOperationException("The launcher was built as 64-bit. Build it with /platform:x86.");
            var si = new STARTUPINFO(); si.cb = Marshal.SizeOf(typeof(STARTUPINFO));
            PROCESS_INFORMATION pi;
            var starting = GameWatch.BeginStart();
            try
            {
                if (!CreateProcessW(exe, new StringBuilder("\"" + exe + "\""), IntPtr.Zero, IntPtr.Zero, false, CREATE_SUSPENDED, IntPtr.Zero, Path.GetDirectoryName(exe), ref si, out pi))
                {
                    int err = Marshal.GetLastWin32Error();
                    if (err == ERROR_ELEVATION_REQUIRED) throw new NeedsAdminException();
                    throw new IOException("Windows couldn't start the game: " + new Win32Exception(err).Message);
                }
                GameWatch.Mark(pi.process, pi.processId);
            }
            finally { GameWatch.EndStart(starting); }
            bool running = false;
            try
            {
                var failed = new List<string>();
                foreach (var dll in dlls)
                {
                    var why = Load(pi.process, dll);
                    if (why != null) failed.Add(Path.GetFileName(dll) + " (" + why + ")");
                }
                if (failed.Count > 0 && !continueWithout(failed)) return 0;
                if (ResumeThread(pi.thread) == 0xFFFFFFFF) throw new IOException("The game was started but wouldn't run: " + new Win32Exception(Marshal.GetLastWin32Error()).Message);
                running = true;
                GameWatch.GiveFront(pi.processId);
                return pi.processId;
            }
            finally
            {
                if (!running) TerminateProcess(pi.process, 1); // never leave a frozen copy behind
                CloseHandle(pi.thread);
                CloseHandle(pi.process);
            }
        }

        // null if it loaded, otherwise the reason it didn't
        static string Load(IntPtr process, string dll)
        {
            var path = Encoding.Unicode.GetBytes(Path.GetFullPath(dll) + "\0");
            var size = new UIntPtr((uint)path.Length);
            var mem = VirtualAllocEx(process, IntPtr.Zero, size, MEM_COMMIT_RESERVE, PAGE_READWRITE);
            if (mem == IntPtr.Zero) return LastError();
            UIntPtr n;
            if (!WriteProcessMemory(process, mem, path, size, out n)) return LastError();
            var loadLibrary = GetProcAddress(GetModuleHandleW("kernel32.dll"), "LoadLibraryW");
            var thread = CreateRemoteThread(process, IntPtr.Zero, UIntPtr.Zero, loadLibrary, mem, 0, IntPtr.Zero);
            if (thread == IntPtr.Zero) return LastError();
            try
            {
                if (WaitForSingleObject(thread, LoadTimeoutMs) != 0) return "it took too long to load"; // the path must stay allocated
                uint module;
                if (!GetExitCodeThread(thread, out module)) return LastError();
                VirtualFreeEx(process, mem, UIntPtr.Zero, MEM_RELEASE);
                return module == 0 ? "Windows refused to load it" : null;
            }
            finally { CloseHandle(thread); }
        }

        static string LastError() { return new Win32Exception(Marshal.GetLastWin32Error()).Message; }
    }
}
