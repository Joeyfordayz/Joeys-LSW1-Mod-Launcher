// Looks for a newer release on GitHub and installs it if asked to.
//
// The only thing sent is a normal request for the project's latest release. Nothing is downloaded or changed
// until the person clicks Update. Settings.ini, added mods and removed mods are left as they are.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace LswLauncher
{
    public class Release
    {
        public Version Number;
        public string Notes, Page, Zip, Sha256;
        public long Size;
    }

    public static class Updater
    {
        public const string Project = "Joeyfordayz/Joeys-LSW1-Mod-Launcher";
#if TEST_UPDATES
        const string Api = "http://127.0.0.1:8099/latest.json", Files = "http://127.0.0.1:8099/";
#else
        const string Api = "https://api.github.com/repos/" + Project + "/releases/latest", Files = "https://github.com/" + Project + "/releases/download/";
#endif
        public const string Page = "https://github.com/" + Project + "/releases/latest";
        const string ExeFile = "Joeys LSW1 Mod Launcher.exe";
        const long MaxSize = 200L * 1024 * 1024;

        // 1.2, 1.2.0 and v1.2 all mean the same version.
        public static Version Parse(string s)
        {
            Version v;
            s = (s ?? "").Trim().TrimStart('v', 'V');
            if (s.IndexOf('.') < 0) s += ".0";
            return Version.TryParse(s, out v) ? Plain(v) : null;
        }
        static Version Plain(Version v) { return new Version(v.Major, v.Minor, Math.Max(0, v.Build)); }
        public static Version Current { get { return Plain(Assembly.GetExecutingAssembly().GetName().Version); } }
        public static string Text(Version v) { return v.ToString(v.Build > 0 ? 3 : 2); }

        static HttpWebResponse Ask(string url)
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;   // TLS 1.2, which .NET 4.5 leaves off
            var r = (HttpWebRequest)WebRequest.Create(url);
            r.UserAgent = "Joeys-LSW1-Mod-Launcher/" + Text(Current);
            r.Accept = "*/*";
            r.Timeout = r.ReadWriteTimeout = 15000;
            return (HttpWebResponse)r.GetResponse();
        }

        // The latest release, or null if there isn't one that can be used. Throws if GitHub can't be reached.
        public static Release Latest()
        {
            string json;
            try { using (var a = Ask(Api)) using (var t = new StreamReader(a.GetResponseStream())) json = t.ReadToEnd(); }
            catch (WebException e)
            {
                var a = e.Response as HttpWebResponse;
                if (a != null && a.StatusCode == HttpStatusCode.NotFound) return null;   // nothing released yet
                throw;
            }
            var d = new JavaScriptSerializer { MaxJsonLength = 8 << 20 }.DeserializeObject(json) as Dictionary<string, object>;
            if (d == null) return null;
            var rel = new Release { Number = Parse(Str(d, "tag_name")), Notes = Str(d, "body").Trim(), Page = Page };
            object list;
            if (rel.Number == null || !d.TryGetValue("assets", out list) || !(list is IEnumerable)) return null;
            foreach (var o in (IEnumerable)list)
            {
                var f = o as Dictionary<string, object>;
                if (f == null || !Str(f, "name").EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) continue;
                var url = Str(f, "browser_download_url");
                if (!url.StartsWith(Files, StringComparison.OrdinalIgnoreCase)) continue;
                rel.Zip = url;
                long.TryParse(Str(f, "size"), out rel.Size);
                var hash = Str(f, "digest");
                rel.Sha256 = hash.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? hash.Substring(7).ToLowerInvariant() : "";
                return rel;
            }
            return null;
        }
        static string Str(Dictionary<string, object> d, string k) { object o; return d.TryGetValue(k, out o) && o != null ? Convert.ToString(o, System.Globalization.CultureInfo.InvariantCulture) : ""; }

        static string Work(string app) { return Path.Combine(app, "_update"); }

        // Downloads, checks and unpacks a release. Returns the folder with the new files. Nothing in use is touched yet.
        public static string Fetch(Release rel, string app, Action<int> percent)
        {
            var work = Work(app);
            if (Directory.Exists(work)) Directory.Delete(work, true);
            Directory.CreateDirectory(work);
            var zip = Path.Combine(work, "update.zip");
            long got = 0;
            using (var a = Ask(rel.Zip)) using (var from = a.GetResponseStream()) using (var to = File.Create(zip))
            {
                var buf = new byte[65536];
                for (int n; (n = from.Read(buf, 0, buf.Length)) > 0; )
                {
                    to.Write(buf, 0, n); got += n;
                    if (got > MaxSize) throw new IOException("The download is much bigger than it should be.");
                    if (rel.Size > 0) percent((int)Math.Min(100, got * 100 / rel.Size));
                }
            }
            if (rel.Size > 0 && got != rel.Size) throw new IOException("The download was cut short. Try again in a moment.");
            if (rel.Sha256.Length > 0)
                using (var sha = SHA256.Create()) using (var f = File.OpenRead(zip))
                    if (BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "").ToLowerInvariant() != rel.Sha256) throw new IOException("The download was damaged. Try again in a moment.");

            var dir = Path.GetFullPath(Path.Combine(work, "new")) + Path.DirectorySeparatorChar;
            using (var f = File.OpenRead(zip)) using (var z = new ZipArchive(f))
                foreach (var e in z.Entries)
                {
                    var name = Path.GetFullPath(Path.Combine(dir, e.FullName.Replace('\\', '/').Replace('/', Path.DirectorySeparatorChar)));
                    if (!name.StartsWith(dir, StringComparison.OrdinalIgnoreCase)) throw new IOException("The download isn't a normal launcher zip.");
                    if (e.FullName.EndsWith("/") || e.FullName.EndsWith("\\")) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(name));
                    using (var from = e.Open()) using (var to = File.Create(name)) from.CopyTo(to);
                }
            var exe = Directory.GetFiles(dir, ExeFile, SearchOption.AllDirectories).FirstOrDefault();
            if (exe == null || !File.Exists(Path.Combine(Path.GetDirectoryName(exe), "Core", "LSWDisplay.dll"))) throw new IOException("The download is missing the launcher itself.");
            // Without this, a zip posted under the wrong version number would be offered again after every update.
            if (Plain(AssemblyName.GetAssemblyName(exe).Version) != rel.Number) throw new IOException("The release says " + Text(rel.Number) + ", but the launcher inside it is a different version.");
            return Path.GetDirectoryName(exe);
        }

        // Swaps the files. Windows lets a running program be renamed but not overwritten, so each old file is moved out
        // of the way first. If anything goes wrong, everything is put back.
        public static void Install(string fresh, string app, string data)
        {
            var old = Path.Combine(Work(app), "old");
            var moved = new List<KeyValuePair<string, string>>(); var added = new List<string>();
            try
            {
                foreach (var f in Directory.GetFiles(fresh, "*", SearchOption.AllDirectories))
                {
                    var rel = f.Substring(fresh.Length).TrimStart('\\', '/');
                    if (WasRemoved(rel, app, data)) continue;
                    var to = Path.Combine(app, rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(to));
                    if (File.Exists(to))
                    {
                        var keep = Path.Combine(old, rel);
                        Directory.CreateDirectory(Path.GetDirectoryName(keep));
                        Util.MakeWritable(to);
                        File.Move(to, keep);
                        moved.Add(new KeyValuePair<string, string>(to, keep));
                    }
                    else added.Add(to);
                    File.Copy(f, to, true);
                }
            }
            catch
            {
                foreach (var a in added) try { File.Delete(a); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                foreach (var m in moved) { if (File.Exists(m.Key)) File.Delete(m.Key); File.Move(m.Value, m.Key); }
                throw;
            }
        }

        // A mod that came with the launcher and was removed by the person stays removed.
        static bool WasRemoved(string rel, string app, string data)
        {
            var p = rel.Split('\\', '/');
            if (p.Length < 3 || p[0] != "Mods" || Directory.Exists(Path.Combine(app, "Mods", p[1]))) return false;
            var bin = Path.Combine(data, "_Removed");
            return Directory.Exists(bin) && Directory.GetDirectories(bin, p[1] + " ????-??-?? ??????").Length > 0;
        }

        // The version that was replaced can only be deleted once it has closed.
        public static void CleanUp(string app)
        {
            if (!Directory.Exists(Work(app))) return;
            var t = new Thread(() =>
            {
                for (int i = 0; i < 20; i++)
                {
                    Thread.Sleep(500);
                    try { Directory.Delete(Work(app), true); return; } catch (IOException) { } catch (UnauthorizedAccessException) { }
                }
            });
            t.IsBackground = true; t.Start();
        }

        public static void Restart(string app) { using (Process.Start(new ProcessStartInfo(Path.Combine(app, ExeFile), "-updated") { UseShellExecute = false, WorkingDirectory = app })) { } }
    }

    // "Version 1.1 is available"
    public class UpdateForm : Form
    {
        readonly Session s;
        readonly Release rel;
        readonly Button update = new Button(), later = new Button(), skip = new Button();
        readonly ProgressBar bar = new ProgressBar();
        readonly Label note = new Label();
        public bool Busy;
        public event Action Installed;

        public UpdateForm(Session session, Release release, Font font)
        {
            s = session; rel = release;
            Font = font; AutoScaleMode = AutoScaleMode.Font;
            int u = font.Height;
            Text = "Update available"; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(u * 28, u * 20); Padding = new Padding(u);
            BackColor = SystemColors.Window; ForeColor = SystemColors.WindowText;

            var page = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5 };
            page.RowStyles.Add(new RowStyle(SizeType.AutoSize)); page.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            page.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); page.RowStyles.Add(new RowStyle(SizeType.AutoSize)); page.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            page.Controls.Add(new Label { Text = "Version " + Updater.Text(rel.Number) + " is available", AutoSize = true, Font = new Font(font.FontFamily, font.Size * 1.4f, FontStyle.Bold), Margin = new Padding(0, 0, 0, u / 4) });
            note.AutoSize = true; note.UseMnemonic = false; note.MaximumSize = new Size(u * 26, 0); note.Margin = new Padding(0, 0, 0, u / 2);
            note.Text = "You have " + Updater.Text(Updater.Current) + ". Your settings and mods are kept.";
            page.Controls.Add(note);
            page.Controls.Add(new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, BackColor = SystemColors.Window, TabStop = false,
                Text = rel.Notes.Length == 0 ? "No notes for this version." : Tidy(rel.Notes), Margin = new Padding(0, 0, 0, u / 2) });
            bar.Dock = DockStyle.Fill; bar.Height = u; bar.Visible = false; bar.Margin = new Padding(0, 0, 0, u / 2);
            page.Controls.Add(bar);
            var row = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, Margin = Padding.Empty, WrapContents = false };
            Button(update, "Update", u * 7, u); Button(later, "Not now", u * 6, u); Button(skip, "Skip this version", u * 9, u);
            update.Font = new Font(font, FontStyle.Bold);
            row.Controls.Add(update); row.Controls.Add(later); row.Controls.Add(skip);
            page.Controls.Add(row);
            Controls.Add(page);
            AcceptButton = update; CancelButton = later;

            update.Click += (o, e) => Start();
            later.Click += (o, e) => Close();
            skip.Click += (o, e) => { s.SkipVersion = Updater.Text(rel.Number); try { s.Save(); } catch (IOException) { } catch (UnauthorizedAccessException) { } Close(); };
            FormClosing += (o, e) => { if (Busy && e.CloseReason == CloseReason.UserClosing) e.Cancel = true; };
        }

        static void Button(Button b, string text, int w, int u) { b.Text = text; b.Size = new Size(w, u * 2); b.Margin = new Padding(6, 0, 0, 0); b.UseVisualStyleBackColor = true; }

        // Release notes are written in Markdown. This box shows plain text.
        public static string Tidy(string md)
        {
            var lines = md.Replace("\r\n", "\n").Split('\n').Select(l => l.TrimEnd())
                .Select(l => System.Text.RegularExpressions.Regex.Replace(l, @"^#+\s*", ""))
                .Select(l => System.Text.RegularExpressions.Regex.Replace(l, @"^(\s*)[-*]\s+", "$1\u2022 "))
                .Select(l => System.Text.RegularExpressions.Regex.Replace(l, @"\[([^\]]+)\]\([^)]+\)", "$1"))
                .Select(l => l.Replace("**", "").Replace("`", ""));
            return string.Join("\r\n", lines).Trim();
        }

        void Start()
        {
            if (Session.RunningGame().Length > 0) { note.Text = "Close the game first, then click Update."; return; }
            if (!Session.CanWrite(s.AppDir))
            {
                // Somewhere like Program Files. Moving files there would need admin rights, so hand over to the browser.
                try { Process.Start(new ProcessStartInfo(Updater.Page) { UseShellExecute = true }); } catch (System.ComponentModel.Win32Exception) { }
                note.Text = "The launcher can't change files in its own folder, so the download page was opened instead.";
                return;
            }
            Busy = true;
            update.Enabled = later.Enabled = skip.Enabled = false;
            if (Owner != null) Owner.Enabled = false;
            bar.Value = 0; bar.Visible = true; note.Text = "Downloading...";
            var t = new Thread(() =>
            {
                string error = null;
                try
                {
                    var fresh = Updater.Fetch(rel, s.AppDir, p => Tell(() => bar.Value = p));
                    Tell(() => note.Text = "Installing...");
                    Updater.Install(fresh, s.AppDir, s.DataDir);
                }
                catch (Exception e) { error = e.Message; }
                Tell(() => Done(error));
            });
            t.IsBackground = true; t.Start();
        }

        void Tell(Action a) { try { BeginInvoke(a); } catch (InvalidOperationException) { } }

        void Done(string error)
        {
            Busy = false;
            if (Owner != null) Owner.Enabled = true;
            if (error == null) { if (Installed != null) Installed(); return; }
            bar.Visible = false;
            update.Enabled = later.Enabled = skip.Enabled = true;
            note.Text = "The update didn't work, and nothing was changed. " + error;
        }
    }
}
