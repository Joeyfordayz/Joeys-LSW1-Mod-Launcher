using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace LswLauncher
{
    public class MainForm : Form
    {
        readonly Session s;
        readonly ListView list = new ListView();
        readonly Label title = new Label(), byline = new Label(), about = new Label(), note = new Label(), state = new Label();
        readonly Panel info = new Panel();
        readonly TableLayoutPanel page = new TableLayoutPanel();
        readonly TableLayoutPanel options = new TableLayoutPanel();
        readonly LinkLabel status = new LinkLabel();
        readonly Button launch = new Button(), vanilla = new Button();
        readonly ToolTip tips = new ToolTip();
        readonly DisplayPanel display;
        readonly ControllerPanel pads;
        readonly TrackerWindows tracker;
        readonly GameWatch watch = new GameWatch();
        readonly Timer watchTimer = new Timer { Interval = 50 };
        bool filling, going;
        string notice;                             // shown instead of the game folder until the next launch
        DateTime lastStart;

        public MainForm(Session session, bool justUpdated)
        {
            s = session;
            if (justUpdated) notice = "Updated to version " + App.Version;
            Text = App.Name + " " + App.Version;
            Font = SystemFonts.MessageBoxFont;
            AutoScaleMode = AutoScaleMode.Font;
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = true;
            AllowDrop = true;
            using (var ico = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico")) if (ico != null) Icon = new Icon(ico);
            int u = Font.Height;                       // everything is sized from the font, so it scales with DPI
            ClientSize = new Size(u * 60, u * 41);
            MinimumSize = new Size(u * 44, u * 26);

            // --- toolbar
            var bar = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(u / 2, u / 3, u / 2, u / 3), Renderer = new OutlineRenderer(), BackColor = SystemColors.Control };
            bar.Items.Add(Item("Add mod...", (o, e) => AddMod()));
            bar.Items.Add(Item("Reload", (o, e) => Reload()));
            var open = new ToolStripDropDownButton("Open") { DisplayStyle = ToolStripItemDisplayStyle.Text };
            open.DropDownItems.Add("Mods folder", null, (o, e) => Open(s.ModsDir));
            open.DropDownItems.Add("Game folder", null, (o, e) => Open(s.Engine.Game));
            bar.Items.Add(open);
            bar.Items.Add(Item("Change game folder...", (o, e) => PickGame()));
            var close = new CheckBox { Text = "Close after launching", Checked = s.CloseAfterLaunch, AutoSize = true, Margin = new Padding(6, 0, 6, 0) };
            close.CheckedChanged += (o, e) => { s.CloseAfterLaunch = close.Checked; Try(s.Save); };
            var quick = new CheckBox { Text = "Quick restart", Checked = s.QuickRestart, AutoSize = true, Margin = new Padding(6, 0, 6, 0) };
            quick.CheckedChanged += (o, e) => { s.QuickRestart = quick.Checked; Try(s.Save); ShowRunning(); };
            tips.SetToolTip(quick, "While the game is running, Launch closes it and starts it again right away, without asking.\nAnything you haven't saved is lost.");
            var ticks = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Anchor = AnchorStyles.Left, Margin = Padding.Empty };
            ticks.Controls.Add(quick); ticks.Controls.Add(close);

            var restore = Item("Restore game files", (o, e) => Go(Job.Restore));
            restore.ToolTipText = "Undoes every change the launcher made to the game's own files.";
            bar.Items.Add(restore);

            var updates = new ToolStripDropDownButton("Updates") { DisplayStyle = ToolStripItemDisplayStyle.Text };
            updates.DropDownItems.Add("Check now", null, (o, e) => CheckForUpdate(true));
            var auto = new ToolStripMenuItem("Check when the launcher opens") { CheckOnClick = true, Checked = s.CheckUpdates };
            auto.CheckedChanged += (o, e) => { s.CheckUpdates = auto.Checked; Try(s.Save); };
            updates.DropDownItems.Add(auto);
            var game = updates.DropDownItems.Add("Update the game to 1.0.0.2...", null, (o, e) => UpdateGame(true));
            updates.DropDownOpening += (o, e) => game.Visible = s.GameUpdateNeeded && !updating;
            bar.Items.Add(updates);

            foreach (ToolStripItem i in bar.Items) { i.Padding = new Padding(u / 3, u / 5, u / 3, u / 5); i.Margin = new Padding(0, 0, u / 3, 0); }

            // --- mod list
            list.Dock = DockStyle.Fill;
            list.View = View.Details;
            list.CheckBoxes = true;
            list.FullRowSelect = true;
            list.HideSelection = false;
            list.MultiSelect = false;
            list.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            list.Columns.Add("Mod", u * 16);
            list.Columns.Add("Version", u * 5);
            list.ItemChecked += OnTicked;
            list.SelectedIndexChanged += (o, e) => ShowInfo();
            list.Resize += (o, e) => FitColumns();
            var menu = new ContextMenuStrip();
            menu.Items.Add("Open mod folder", null, (o, e) => { var m = Selected; if (m != null) Open(m.Dir); });
            menu.Items.Add("Remove from launcher", null, (o, e) => RemoveMod());
            menu.Opening += (o, e) => { e.Cancel = Selected == null; };
            list.ContextMenuStrip = menu;

            // --- details
            info.Dock = DockStyle.Fill;
            info.AutoScroll = true;
            info.Padding = new Padding(u, u / 2, u / 2, u / 2);
            info.BackColor = SystemColors.Window;
            info.ForeColor = SystemColors.WindowText;
            title.Font = new Font(Font.FontFamily, Font.Size * 1.6f, FontStyle.Bold);
            foreach (var l in new[] { title, byline, about, note, state }) { l.AutoSize = true; l.UseMnemonic = false; l.Margin = new Padding(0, 0, 0, u * 2 / 3); }
            title.Margin = new Padding(0, 0, 0, u / 4);
            state.ForeColor = SystemColors.GrayText;
            note.ForeColor = Color.FromArgb(200, 0, 0);
            note.Font = new Font(Font, FontStyle.Bold);
            options.AutoSize = true;
            options.ColumnCount = 1;
            options.Margin = new Padding(0, 0, 0, u / 2);
            page.Dock = DockStyle.Top;
            page.AutoSize = true;
            page.ColumnCount = 1;
            page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (var c in new Control[] { title, byline, options, about, note, state }) page.Controls.Add(c);
            info.Controls.Add(page);
            info.Resize += (o, e) => WrapInfo();

            var split = new SplitContainer { Dock = DockStyle.Fill, Size = ClientSize, FixedPanel = FixedPanel.None };
            split.Panel1.Controls.Add(list);
            split.Panel2.Controls.Add(info);
            split.SplitterDistance = ClientSize.Width * 54 / 100;

            // --- bottom bar
            var bottom = new TableLayoutPanel { Dock = DockStyle.Bottom, ColumnCount = 4, RowCount = 1, AutoSize = true, Padding = new Padding(u / 2) };
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int i = 0; i < 3; i++) bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            status.AutoSize = false;
            status.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            status.Height = u * 3 / 2;
            status.TextAlign = ContentAlignment.MiddleLeft;
            status.AutoEllipsis = true;
            status.UseMnemonic = false;
            status.LinkClicked += (o, e) => StatusClicked();
            SetButton(vanilla, "Launch without mods", u * 11, u * 2);
            SetButton(launch, "Launch", u * 9, u * 2);
            launch.Font = new Font(Font, FontStyle.Bold);
            tips.SetToolTip(vanilla, "Starts the original game, with its own display, framerate and controls too. Your choices are kept for next time.");
            vanilla.Click += (o, e) => Go(Job.Plain);
            launch.Click += (o, e) => Go(Job.Play);
            bottom.Controls.Add(status, 0, 0);
            bottom.Controls.Add(ticks, 1, 0);
            bottom.Controls.Add(vanilla, 2, 0);
            bottom.Controls.Add(launch, 3, 0);

            // --- tabs: outlined buttons that swap the page underneath
            display = new DisplayPanel(s, Font);
            var strip = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = false, Padding = new Padding(u / 2, 0, u / 2, u / 3) };
            strip.Controls.Add(Tab("Mods", split, true));
            strip.Controls.Add(Tab("Display", display, false));
            pads = new ControllerPanel(s, Font);
            tracker = new TrackerWindows(s, this);
            strip.Controls.Add(Tab("Controller", pads, false));
            strip.Controls.Add(new VolumePanel(s, Font, tips));
            var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(1) };
            body.Paint += (o, e) => ControlPaint.DrawBorder(e.Graphics, body.ClientRectangle, SystemColors.ControlDark, ButtonBorderStyle.Solid);
            body.Controls.Add(split);
            body.Controls.Add(display);
            body.Controls.Add(pads);
            Controls.Add(body);
            Controls.Add(strip);
            Controls.Add(bar);
            Controls.Add(bottom);

            DragEnter += (o, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            DragDrop += (o, e) => { var f = (string[])e.Data.GetData(DataFormats.FileDrop); BeginInvoke((Action)(() => Add(f))); };
            FormClosing += (o, e) => { pads.CloseInput(); tracker.CloseAll(); };
            KeyDown += (o, e) => { if (e.KeyCode == Keys.F5) { Reload(); e.Handled = true; } };
            Activated += (o, e) => RefreshStates();
            Shown += (o, e) => { if (s.Engine.Game == null) PickGame(); else { Reload(); FirstSetup(); } list.Focus(); watchTimer.Start(); if (s.CheckUpdates) CheckForUpdate(false); };
            watchTimer.Tick += (o, e) => Watch();
        }

        // ---------------------------------------------------------- helpers

        RadioButton Tab(string text, Control shows, bool on)
        {
            int u = Font.Height;
            var t = new RadioButton
            {
                Text = text, Appearance = Appearance.Button, FlatStyle = FlatStyle.Flat, TextAlign = ContentAlignment.MiddleCenter,
                Size = new Size(u * 8, u * 2), Margin = new Padding(0, 0, u / 3, 0), Checked = on, UseMnemonic = false
            };
            t.FlatAppearance.CheckedBackColor = SystemColors.Window;
            Action look = () =>
            {
                shows.Visible = t.Checked;
                t.Font = new Font(Font, t.Checked ? FontStyle.Bold : FontStyle.Regular);
                t.FlatAppearance.BorderColor = t.Checked ? SystemColors.Highlight : SystemColors.ControlDark;
                t.FlatAppearance.BorderSize = t.Checked ? 2 : 1;
            };
            t.CheckedChanged += (o, e) => look();
            look();
            return t;
        }

        static ToolStripButton Item(string text, EventHandler click)
        {
            var b = new ToolStripButton(text) { DisplayStyle = ToolStripItemDisplayStyle.Text };
            b.Click += click;
            return b;
        }
        static void SetButton(Button b, string text, int w, int h) { b.Text = text; b.Size = new Size(w, h); b.Margin = new Padding(6, 3, 0, 3); }

        Mod Selected { get { return list.SelectedItems.Count == 0 ? null : (Mod)list.SelectedItems[0].Tag; } }

        void Try(Action a)
        {
            try { a(); }
            catch (Exception e) { MessageBox.Show(this, e.Message, App.Name, MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }

        void Open(string path)
        {
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) { MessageBox.Show(this, "That folder doesn't exist yet.", App.Name); return; }
            Try(() => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }));
        }

        // ------------------------------------------------------------- list

        void Reload()
        {
            if (s.Engine.Game == null) { UpdateStatus(); return; }
            Try(() =>
            {
                var keep = Selected == null ? null : Selected.Id;
                s.Reload();
                filling = true;
                list.BeginUpdate();
                list.Items.Clear();
                list.Groups.Clear();
                foreach (var g in s.AllMods.GroupBy(m => m.Category).OrderBy(g => Rank(g.Key)).ThenBy(g => g.Key))
                {
                    var group = new ListViewGroup(g.Key);
                    list.Groups.Add(group);
                    foreach (var m in g.OrderBy(m => m.Title))
                    {
                        var it = new ListViewItem(new[] { m.Title, m.Version }, group) { Tag = m, Checked = s.On[m.Id] };
                        list.Items.Add(it);
                        if (m.Id == keep) it.Selected = true;
                    }
                }
                list.EndUpdate();
                filling = false;
                if (list.SelectedItems.Count == 0 && list.Items.Count > 0) list.Items[0].Selected = true;
                FitColumns();
                RefreshStates();
                ShowInfo();
                if (list.Items.Count == 0)
                    MessageBox.Show(this, "No mods were found. If you opened the launcher from inside the zip, extract the whole folder first and run it from there.", App.Name);
                if (s.LibraryErrors.Count > 0)
                    MessageBox.Show(this, "These mods have a problem in their Meta.ini and were left out:\n\n" + string.Join("\n", s.LibraryErrors), App.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            });
            filling = false;
        }

        static int Rank(string category)
        {
            int i = Array.IndexOf(new[] { "Speedrunning", "Tools", "Graphics", "Game Stability Fixes", "Miscellaneous", "Other" }, category);
            return i < 0 ? 50 : i;
        }

        void FitColumns()
        {
            if (list.Columns.Count < 2) return;
            int w = list.ClientSize.Width - list.Columns[1].Width - 4;
            if (w > 80 && list.Columns[0].Width != w) list.Columns[0].Width = w;
        }

        void OnTicked(object o, ItemCheckedEventArgs e)
        {
            if (filling || e.Item.Tag == null) return;
            var m = (Mod)e.Item.Tag;
            s.On[m.Id] = e.Item.Checked;
            Try(s.Save);
            RefreshStates();
        }

        void RefreshStates()
        {
            UpdateStatus();
            display.UpdateHints();
            var m = Selected;
            if (m == null) return;
            try { state.Text = s.Engine.HasFileChanges(m) ? "This mod has changed files in your game folder. They change back when you launch without it, or click Restore game files." : ""; }
            catch (IOException) { state.Text = ""; } // the game may be holding a file
            catch (UnauthorizedAccessException) { state.Text = ""; }
            state.Visible = state.Text.Length > 0;
        }

        void UpdateStatus()
        {
            bool game = s.Engine.Game != null;
            launch.Enabled = vanilla.Enabled = game;
            string text = game ? notice ?? s.Engine.Game : "Game not found. Choose the game folder";
            string link = game ? null : "Choose the game folder";
            status.Links.Clear();
            status.Text = text;
            status.LinkArea = link == null ? new LinkArea(0, 0) : new LinkArea(text.Length - link.Length, link.Length);
        }

        void StatusClicked()
        {
            PickGame();
        }

        // ---------------------------------------------------------- details

        void ShowInfo()
        {
            var m = Selected;
            info.SuspendLayout();
            options.Controls.Clear();
            options.RowCount = 0;
            title.Text = m == null ? "" : m.Title;
            byline.Text = m == null ? "" : string.Join("   ", new[] { m.Author.Length > 0 ? "By " + m.Author : "", m.Version.Length > 0 ? "version " + m.Version : "" }.Where(x => x.Length > 0));
            byline.Visible = byline.Text.Length > 0;
            about.Text = m == null ? "" : m.Description;
            note.Text = m == null ? "" : m.Note;
            note.Visible = note.Text.Length > 0;
            if (m == null) state.Visible = false; else RefreshStates();
            if (m != null)
            {
                foreach (var set in m.Settings) AddSetting(m, set);
                if (IsTracker(m))
                {
                    var open = new Button { Text = "Open tracker", Width = Font.Height * 24, Height = Font.Height * 2, FlatStyle = FlatStyle.Flat, BackColor = SystemColors.Window, Margin = new Padding(0, 0, 0, Font.Height / 2) };
                    open.FlatAppearance.BorderColor = SystemColors.ControlDark;
                    open.Click += (o, e) => tracker.Open(true);
                    options.Controls.Add(open);
                }
            }
            options.Visible = options.Controls.Count > 0;
            WrapInfo();
            info.ResumeLayout();
            info.AutoScrollPosition = Point.Empty;
        }

        static bool IsTracker(Mod m) { return m.CoreOptions.Any(o => o.Variable == Progress.Variable); }

        void AddSetting(Mod m, ModSetting set)
        {
            int u = Font.Height;
            options.Controls.Add(new Label { Text = set.Title, AutoSize = true, UseMnemonic = false, Margin = new Padding(0, 0, 0, 2) });
            var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = u * 18, Margin = new Padding(0, 0, 0, u / 4) };
            foreach (var o in set.Options) box.Items.Add(o.Text);
            box.SelectedIndex = Math.Max(0, set.Options.FindIndex(o => o.Value == s.Values[m.Id][set.Name]));
            var hint = new Label { Text = set.Description, AutoSize = true, UseMnemonic = false, ForeColor = SystemColors.GrayText, Margin = new Padding(0, 0, 0, u / 2) };
            Action showHint = () => hint.Visible = set.Description.Length > 0 && (set.DescriptionWhen.Length == 0 || set.DescriptionWhen == s.Values[m.Id][set.Name]);
            box.SelectedIndexChanged += (o, e) =>
            {
                s.Values[m.Id][set.Name] = set.Options[box.SelectedIndex].Value;
                showHint();
                Try(s.Save);
                RefreshStates();
            };
            options.Controls.Add(box);
            options.Controls.Add(hint);
            showHint();
        }

        void WrapInfo()
        {
            int w = info.Width - info.Padding.Horizontal - SystemInformation.VerticalScrollBarWidth - 8;
            if (w < 80) return;
            foreach (var l in new[] { title, byline, about, note, state }) l.MaximumSize = new Size(w, 0);
            foreach (Control c in options.Controls) { if (c is Label) c.MaximumSize = new Size(w, 0); else c.Width = Math.Min(Font.Height * 24, w); }
        }

        // ---------------------------------------------------------- actions

        // Runs all the time the launcher is open. A game started some other way is closed and started again from here,
        // so it gets the same mods and settings as clicking Launch.
        void Watch()
        {
            int id = watch.Look(s.Engine.Game == null ? null : s.Engine.Exe);
            ShowRunning();
            if (found != null && !watch.Running && !going && !GameWatch.HasDialogOpen(Handle)) OfferUpdate();
            if (id == 0 || going || GameWatch.HasDialogOpen(Handle)) return;
            try { using (var p = Process.GetProcessById(id)) { p.Kill(); p.WaitForExit(5000); } }
            catch (ArgumentException) { return; }                // already closed again
            catch (InvalidOperationException) { return; }
            catch (System.ComponentModel.Win32Exception)
            {
                notice = "The game was started as administrator, so mods weren't added";
                UpdateStatus();
                return;
            }
            GameWatch.TakeFront(Handle);
            Go(Job.Play);
        }

        // ---- updates. The answer comes from another thread, and is only shown while the game isn't running.
        Release found;
        UpdateForm offer;
        bool checking;

        void CheckForUpdate(bool asked)
        {
            if (checking || offer != null) return;
            checking = true;
            var t = new System.Threading.Thread(() =>
            {
                Release r = null; string error = null;
                try { r = Updater.Latest(); } catch (Exception e) { error = e.Message; }
                try { BeginInvoke((Action)(() => Checked(r, error, asked))); } catch (InvalidOperationException) { }   // closed meanwhile
            });
            t.IsBackground = true; t.Start();
        }

        void Checked(Release r, string error, bool asked)
        {
            checking = false;
            bool newer = r != null && r.Number > Updater.Current;
            if (asked && error != null) MessageBox.Show(this, "Couldn't check for updates.\n\n" + error, App.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            else if (asked && !newer) MessageBox.Show(this, "You have the latest version (" + App.Version + ").", App.Name);
            else if (newer && (asked || Updater.Text(r.Number) != s.SkipVersion)) found = r;
        }

        void OfferUpdate()
        {
            var r = found; found = null;
            offer = new UpdateForm(s, r, Font) { Icon = Icon };
            offer.FormClosed += (o, e) => offer = null;
            offer.Installed += () => { try { Updater.Restart(s.AppDir); } catch (System.ComponentModel.Win32Exception) { } Close(); };
            offer.Show(this);
        }

        void ShowRunning()
        {
            var text = s.QuickRestart && watch.Running ? "Restart" : "Launch";
            if (launch.Text != text) launch.Text = text;
        }

        void Go(Job job)
        {
            if (going) return;
            if (updating) { MessageBox.Show(this, "Finish updating the game first, then close the updater.", App.Name); return; }
            if (offer != null && !offer.Busy) offer.Close();     // it can ask again next time
            going = true;
            try { GoNow(job); } finally { going = false; }
        }

        void GoNow(Job job)
        {
            bool start = job != Job.Restore;
            // a second press that was waiting while the first one was busy
            if (start && s.QuickRestart && (DateTime.UtcNow - lastStart).TotalMilliseconds < 700) return;
            notice = null;
            Try(() =>
            {
                if (Session.RunningGame().Length > 0)
                {
                    if (!(start && s.QuickRestart) && MessageBox.Show(this, "The game is already running. Close it" + (start ? " and restart with these choices?" : " so the game files can be restored?") + "\n\nAnything you haven't saved will be lost.",
                        App.Name, MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
                    try { Session.CloseGame(); }
                    catch (System.ComponentModel.Win32Exception) { MessageBox.Show(this, "Windows won't let the launcher close the game, probably because the game is running as administrator. Close it yourself and try again.", App.Name); return; }
                }

                var warnings = new List<string>();
                Cursor = Cursors.WaitCursor;
                try
                {
                    if (!s.UpToDate(job))
                    {
                        List<string> log;
                        if (!s.Apply(job, null, out log, out warnings)) { return; } // said no to the admin prompt: change nothing, start nothing
                    }
                }
                finally { Cursor = Cursors.Default; RefreshStates(); }

                if (warnings.Count > 0)
                {
                    var text = "Not everything could be applied:\n\n" + string.Join("\n", warnings.Take(12));
                    if (!start) { MessageBox.Show(this, text, App.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                    if (MessageBox.Show(this, text + "\n\nStart the game anyway?", App.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
                }
                if (!start) { MessageBox.Show(this, "The game's own files are back to how they were.", App.Name); return; }
                if (s.StartGame(job == Job.Plain, f => MessageBox.Show(this, Session.FailText(f), App.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes))
                {
                    lastStart = DateTime.UtcNow;
                    if (job == Job.Play && s.AllMods.Any(m => s.On[m.Id] && IsTracker(m))) tracker.Launched();
                    if (s.CloseAfterLaunch && !pads.InputOut && !tracker.AnyOpen) Close(); else if (s.CloseAfterLaunch) WindowState = FormWindowState.Minimized;   // those windows live in here
                }
            });
        }

        void PickGame()
        {
            using (var d = new OpenFileDialog { Title = "Find " + Engine.ExeName + " in your game folder", Filter = Engine.ExeName + "|" + Engine.ExeName })
            {
                if (Directory.Exists(s.Engine.Game ?? "")) d.InitialDirectory = s.Engine.Game;
                if (d.ShowDialog(this) != DialogResult.OK) { UpdateStatus(); return; }
                s.Engine.Game = Path.GetDirectoryName(d.FileName);
                Try(s.Save);
                Reload();
                FirstSetup();
            }
        }

        // The game isn't 1.0.0.2 yet: offer the official updater. True while that has to be finished first.
        bool updating;
        bool UpdateGame(bool asked)
        {
            if (updating) return true;
            if (!s.GameUpdateNeeded || (!asked && s.NoGameUpdate) || Session.RunningGame().Length > 0) return false;
            using (var f = new UpdateGameForm(Font, Icon))
            {
                bool yes = f.ShowDialog(this) == DialogResult.Yes;
                if (f.Never != s.NoGameUpdate) { s.NoGameUpdate = f.Never; Try(s.Save); }
                if (!yes) return false;
            }
            System.Diagnostics.Process p = null;
            Try(() => p = GameUpdate.Start(s.AppDir, s.Engine.Exe));
            if (p == null) return false;
            updating = true;
            var wait = new System.Threading.Thread(() => { p.WaitForExit(); try { BeginInvoke((Action)GameUpdated); } catch (InvalidOperationException) { GameUpdate.RemoveShortcut(); } });
            wait.IsBackground = true; wait.Start();
            return true;
        }

        void GameUpdated()
        {
            updating = false;
            GameUpdate.RemoveShortcut();
            Activate();
            if (s.GameUpdateNeeded) { MessageBox.Show(this, "The game wasn't updated. You can try again from the Updates menu.", App.Name, MessageBoxButtons.OK, MessageBoxIcon.Information); }
            else s.SetupDone = false;                            // it's a new exe, without the 4GB patch
            Reload();
            FirstSetup(false);
        }

        // First time with this game folder: update the game if it needs it, then apply the 4GB patch.
        void FirstSetup(bool ask = true)
        {
            if (ask && UpdateGame(false)) return;
            try
            {
                List<string> log, warn;
                if (s.Engine.Game == null || s.UpToDate(Job.Setup) || Session.RunningGame().Length > 0) return;
                s.Apply(Job.Setup, () => MessageBox.Show(this, "First-time setup: the launcher will patch LegoStarwars.exe so the game can use up to 4 GB of memory, which helps with stability. A backup is kept.\n\nWindows will ask for permission next.", App.Name), out log, out warn);
            }
            catch (IOException) { }                      // the exe is busy; it's tried again next time
        }

        void AddMod()
        {
            using (var d = new OpenFileDialog { Title = "Add mods", Multiselect = true, Filter = "Mods (*.asi, *.dll, *.zip)|*.asi;*.dll;*.zip" })
                if (d.ShowDialog(this) == DialogResult.OK) Add(d.FileNames);
        }

        void Add(string[] files)
        {
            if (s.Engine.Game == null) return;
            var msgs = new List<string>();
            foreach (var f in files)
            {
                try { msgs.AddRange(Installer.Install(s, f)); }
                catch (Exception e) { msgs.Add(Path.GetFileName(f) + ": " + e.Message); }
                s.LibraryErrors = s.Engine.LoadLibrary(new[] { s.ModsDir, Path.Combine(s.AppDir, "Mods") });
            }
            Reload();
            if (msgs.Count > 0) MessageBox.Show(this, string.Join("\n", msgs), App.Name);
        }

        void RemoveMod()
        {
            var m = Selected;
            if (m == null || m.Dir == null) return;
            Try(() =>
            {
                if (s.Engine.HasFileChanges(m)) { MessageBox.Show(this, m.Title + " still has changes in your game folder. Click Restore game files first.", App.Name); return; }
                if (MessageBox.Show(this, "Remove " + m.Title + " from the launcher?\n\nIts folder is moved to _Removed, next to the Mods folder, in case you want it back.", App.Name, MessageBoxButtons.OKCancel) != DialogResult.OK) return;
                var bin = Path.Combine(s.DataDir, "_Removed");
                Directory.CreateDirectory(bin);
                Directory.Move(m.Dir, Path.Combine(bin, m.Id + " " + DateTime.Now.ToString("yyyy-MM-dd HHmmss")));
                Reload();
            });
        }
    }
}
