// Only one launcher window at a time. Opening the launcher again brings the one that's already open to the front.
using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace LswLauncher
{
    static class OneWindow
    {
        const string Prefix = @"Local\JoeysLSW1Launcher.";
        [DllImport("user32")] static extern bool AllowSetForegroundWindow(int pid);
        [DllImport("user32")] static extern bool ShowWindow(IntPtr w, int how);
        [DllImport("user32")] static extern IntPtr GetLastActivePopup(IntPtr w);

        static Mutex only;                                       // held until this program ends
        static EventWaitHandle show;

        // False if another launcher window is open; that one has been asked to come to the front.
        // After an update the previous launcher may still be closing, so then it's given some time.
        public static bool Mine(bool wait)
        {
            try
            {
                show = new EventWaitHandle(false, EventResetMode.AutoReset, Prefix + "Show");
                only = new Mutex(false, Prefix + "Window");
                if (only.WaitOne(wait ? 15000 : 0)) return true;
            }
            catch (AbandonedMutexException) { return true; }     // it crashed or was closed from Task Manager
            catch (UnauthorizedAccessException)                  // it's running as administrator, so it can't be asked
            {
                MessageBox.Show(App.Name + " is already open.", App.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }
            AllowSetForegroundWindow(-1);                        // Windows lets only the newest program do this
            show.Set();
            return false;
        }

        public static void Listen(Form f)
        {
            var t = new System.Windows.Forms.Timer { Interval = 100 };
            t.Tick += (o, e) =>
            {
                if (show == null || !show.WaitOne(0)) return;
                if (f.WindowState == FormWindowState.Minimized) ShowWindow(f.Handle, 9);   // SW_RESTORE, maximized again if it was
                GameWatch.TakeFront(GetLastActivePopup(f.Handle));   // the window itself, or a question it's asking
            };
            f.FormClosed += (o, e) => t.Dispose();
            t.Start();
        }
    }
}
