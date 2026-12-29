// The game's official update to version 1.0.0.2 (lego1_patch2.exe, in the Core folder, unchanged). The launcher only checks
// whether it's needed, asks, and opens it.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LswLauncher
{
    static class GameUpdate
    {
        const uint Built = 0x43C5009A;                           // when 1.0.0.2's LegoStarwars.exe was made, which is written in it: January 11, 2006

        public static string Updater(string appDir) { return Path.Combine(appDir, "Core", "lego1_patch2.exe"); }

        public static bool Needed(string exe)
        {
            try
            {
                var b = new byte[4096];
                using (var f = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) if (f.Read(b, 0, b.Length) < b.Length) return false;
                int pe = BitConverter.ToInt32(b, 60);
                if (b[0] != 'M' || b[1] != 'Z' || pe < 64 || pe > b.Length - 12 || b[pe] != 'P' || b[pe + 1] != 'E') return false;
                uint t = BitConverter.ToUInt32(b, pe + 8);
                return t != 0 && t < Built;
            }
            catch (IOException) { return false; } catch (UnauthorizedAccessException) { return false; }
        }

        // The updater finds the game through its shortcut in the Start menu. Where there is none, it gets one while the updater is open.
        [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLink { }
        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
        interface IShellLink                                     // only SetPath is used, the others keep its place
        {
            void GetPath(); void GetIDList(); void SetIDList(); void GetDescription(); void SetDescription(); void GetWorkingDirectory(); void SetWorkingDirectory(); void GetArguments(); void SetArguments(); void GetHotkey(); void SetHotkey();
            void GetShowCmd(); void SetShowCmd(); void GetIconLocation(); void SetIconLocation(); void SetRelativePath(); void Resolve();
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
        }

        static string shortcut;
        static void AddShortcut(string exe)
        {
            const string giant = "Giant", name = "Lego Star Wars game", older = "Lego Starwars game";
            try
            {
                foreach (var menu in new[] { Environment.SpecialFolder.CommonPrograms, Environment.SpecialFolder.Programs })
                    foreach (var n in new[] { name, older })
                    {
                        var d = Path.Combine(Environment.GetFolderPath(menu), giant, n);
                        if (Directory.Exists(d) && Directory.GetFiles(d, "*.lnk").Length > 0) return;
                    }
                var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), giant, name);
                Directory.CreateDirectory(dir);
                var file = Path.Combine(dir, "LEGO Star Wars.lnk");
                var link = (IShellLink)new ShellLink();
                link.SetPath(exe);
                ((System.Runtime.InteropServices.ComTypes.IPersistFile)link).Save(file, true);
                shortcut = file;
            }
            catch (Exception) { }                                // the updater says so itself if it can't find the game
        }

        public static void RemoveShortcut()
        {
            if (shortcut == null) return;
            try
            {
                File.Delete(shortcut);
                for (var d = Path.GetDirectoryName(shortcut); new[] { "Lego Star Wars game", "Giant" }.Contains(Path.GetFileName(d)) && !Directory.EnumerateFileSystemEntries(d).Any(); d = Path.GetDirectoryName(d)) Directory.Delete(d);
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
            shortcut = null;
        }

        // Opens it and returns straight away. null if Windows' question was answered with no.
        public static Process Start(string appDir, string exe)
        {
            AddShortcut(exe);
            try { return Process.Start(new ProcessStartInfo(Updater(appDir)) { UseShellExecute = true, Verb = "runas", WorkingDirectory = Path.GetDirectoryName(Updater(appDir)) }); }
            catch (Win32Exception e) { RemoveShortcut(); if (e.NativeErrorCode == 1223) return null; throw; }
        }
    }

    class UpdateGameForm : Form
    {
        readonly CheckBox never = new CheckBox { Text = "Don't ask again", AutoSize = true };
        public bool Never { get { return never.Checked; } }

        public UpdateGameForm(Font font, Icon icon)
        {
            Font = font; Icon = icon; int u = font.Height;
            Text = App.Name; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent; BackColor = SystemColors.Window; ForeColor = SystemColors.WindowText;
            var page = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Location = new Point(u, u) };
            page.Controls.Add(new Label { Text = "Your game needs an update", AutoSize = true, Font = new Font(font, FontStyle.Bold), Margin = new Padding(0, 0, 0, u / 2) });
            page.Controls.Add(new Label { Text = "It isn't version 1.0.0.2 yet, and mods need that version. Open the official updater now?", AutoSize = true, MaximumSize = new Size(u * 26, 0), Margin = new Padding(0, 0, 0, u) });
            never.Margin = new Padding(0, 0, 0, u); page.Controls.Add(never);
            var line = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Anchor = AnchorStyles.Right, Margin = Padding.Empty };
            Func<string, DialogResult, Button> button = (t, r) => { var b = new Button { Text = t, DialogResult = r, Size = new Size(u * 8, u * 2), FlatStyle = FlatStyle.Flat, BackColor = SystemColors.Window, Margin = new Padding(u / 2, 0, 0, 0) }; b.FlatAppearance.BorderColor = SystemColors.ControlDark; line.Controls.Add(b); return b; };
            var yes = button("Open updater", DialogResult.Yes); yes.Font = new Font(font, FontStyle.Bold); button("Not now", DialogResult.No);
            AcceptButton = yes; CancelButton = (IButtonControl)line.Controls[1];
            page.Controls.Add(line); Controls.Add(page);
            ClientSize = new Size(page.PreferredSize.Width + u * 2, page.PreferredSize.Height + u * 2);
        }
    }
}
