// Resolution, window, widescreen and frame rate settings. The work happens in Core\LSWDisplay.dll,
// which reads these from an environment variable when the game starts.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LswLauncher
{
    // The color of the FPS counter or the clock
    public class TextColor
    {
        public static readonly string[] Names = { "Iconic LSW1 Orange", "Iconic LSW1 Blue", "Custom" };
        public int Pick;                                         // which of those
        public Color Custom = Color.White;                       // remembered while another one is picked
        public Color Shown { get { return Pick == 0 ? Color.FromArgb(0xFE, 0xBE, 0x00) : Pick == 1 ? Color.FromArgb(0x00, 0x7E, 0xFE) : Custom; } }   // the game's status screen and pause menu
        public int ForDll { get { return Shown.ToArgb() & 0xFFFFFF; } }

        public static TextColor Load(IniSection s, string key)
        {
            var c = new TextColor(); int n;
            if (int.TryParse(s.Get(key), out n) && n >= 0 && n < Names.Length) c.Pick = n;
            if (int.TryParse(s.Get(key + "Custom"), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out n)) c.Custom = Color.FromArgb(255, Color.FromArgb(n));
            return c;
        }
        public void Save(IniSection s, string key) { s.Set(key, Pick.ToString()); s.Set(key + "Custom", (Custom.ToArgb() & 0xFFFFFF).ToString("X6")); }
    }

    public class DisplaySettings
    {
        public TextColor FpsColor = new TextColor(), ClockColor = new TextColor();
        public bool Enabled, BlackOut, Fill, Widescreen, LimitFps = true, ShowFps = true,
            Background, Center = true, HasPosition, ShowClock, ClockSeconds = true;
        public int Top = 1, X, Y;          // Top: 0 normal, 1 on top while playing, 2 always on top
        public int Width, Height, Mode;    // Mode: 0 borderless, 1 window, 2 fullscreen
        public bool AutoSize;              // nobody has picked a size yet, so follow the monitor
        public int Limit = 60;
        public int FpsSize = 50, ClockSize = 50;   // in percent
        public const int MinLimit = 10, MaxLimit = 1000;
        public const int MinW = 320, MinH = 240, Max = 16384;

        public static DisplaySettings Load(IniSection s)
        {
            var screen = Screen.PrimaryScreen.Bounds;
            var d = new DisplaySettings
            {
                Enabled = s.Get("Enabled", "1") == "1", BlackOut = s.Get("BlackOut") == "1", Fill = s.Get("Fill") == "1", Widescreen = s.Get("Widescreen") == "1",
                Width = Num(s, "Width"), Height = Num(s, "Height"), Mode = Math.Min(Num(s, "Mode"), 2),
                LimitFps = s.Get("LimitFps", "1") == "1", ShowFps = s.Get("ShowFps", "1") == "1", FpsColor = TextColor.Load(s, "FpsColor"), ClockColor = TextColor.Load(s, "ClockColor"), Limit = Num(s, "FpsLimit"),
                Background = s.Get("Background") == "1", Center = s.Get("Center", "1") == "1", ShowClock = s.Get("ShowClock") == "1", ClockSeconds = s.Get("ClockSeconds", "1") == "1", Top = s.Get("Top", "1") == "2" ? 2 : s.Get("Top", "1") == "0" ? 0 : 1
            };
            int size;
            if (int.TryParse(s.Get("FpsSize"), out size)) d.FpsSize = Math.Max(0, Math.Min(100, size));
            if (int.TryParse(s.Get("ClockSize"), out size)) d.ClockSize = Math.Max(0, Math.Min(100, size));
            d.HasPosition = int.TryParse(s.Get("X"), out d.X) & int.TryParse(s.Get("Y"), out d.Y);
            if (d.Limit == 0) d.Limit = 60;
            d.Limit = Math.Max(MinLimit, Math.Min(MaxLimit, d.Limit));
            if (d.Width < MinW || d.Height < MinH || d.Width > Max || d.Height > Max)
            {
                d.AutoSize = true;
                // Start with the biggest 4:3 picture the monitor can show.
                d.Height = Math.Min(screen.Height, screen.Width * 3 / 4);
                d.Width = d.Height * 4 / 3;
            }
            return d;
        }

        static int Num(IniSection s, string k) { int n; return int.TryParse(s.Get(k), out n) && n > 0 ? n : 0; }

        public void Save(IniSection s)
        {
            s.Set("Enabled", Enabled ? "1" : "0"); if (!AutoSize) { s.Set("Width", Width.ToString()); s.Set("Height", Height.ToString()); } s.Set("Mode", Mode.ToString());
            s.Set("BlackOut", BlackOut ? "1" : "0"); s.Set("Fill", Fill ? "1" : "0"); s.Set("Widescreen", Widescreen ? "1" : "0");
            s.Set("LimitFps", LimitFps ? "1" : "0"); s.Set("FpsLimit", Limit.ToString()); s.Set("ShowFps", ShowFps ? "1" : "0"); s.Set("FpsSize", FpsSize.ToString());
            s.Set("ShowClock", ShowClock ? "1" : "0"); s.Set("ClockSeconds", ClockSeconds ? "1" : "0"); s.Set("ClockSize", ClockSize.ToString());
            FpsColor.Save(s, "FpsColor"); ClockColor.Save(s, "ClockColor");
            s.Set("Background", Background ? "1" : "0"); s.Set("Top", Top.ToString()); s.Set("Center", Center ? "1" : "0");
            if (HasPosition) { s.Set("X", X.ToString()); s.Set("Y", Y.ToString()); }
        }

        // Is there anything for the DLL to do?
        public bool Needed { get { return Enabled || LimitFps || ShowFps || ShowClock; } }

        public string ForDll()
        {
            return string.Join(";", new[] { Enabled ? 1 : 0, Width, Height, Mode, BlackOut ? 1 : 0, Fill ? 1 : 0, Widescreen && !IsFourThree(Width, Height) ? 1 : 0,
                LimitFps ? Limit : 0, ShowFps ? 1 : 0, Background ? 1 : 0, Top, Center ? 1 : 0, X, Y, FpsSize,
                !ShowClock ? 0 : ClockSeconds ? 2 : 1, ClockSize, FpsColor.ForDll, ClockColor.ForDll });
        }

        // Rounding means 1366x1024 and friends are still 4:3.
        public static bool IsFourThree(int w, int h) { return Math.Abs(w * 3 - h * 4) <= 4; }

        public static string Shape(int w, int h)
        {
            if (IsFourThree(w, h)) return "4:3";
            double r = (double)w / h;
            var known = new Dictionary<string, double> { { "5:4", 1.25 }, { "3:2", 1.5 }, { "16:10", 1.6 }, { "16:9", 16 / 9.0 }, { "21:9", 2.37 }, { "32:9", 32 / 9.0 } };
            foreach (var k in known) if (Math.Abs(r / k.Value - 1) < 0.02) return k.Key;
            return r.ToString("0.00") + ":1";
        }

        // ---- sizes the monitor offers in fullscreen
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string name;
            public ushort spec, driver, size, extra; public uint fields; public int x, y; public uint orient, fixedOut;
            public short color, duplex, yres, tt, collate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string form;
            public ushort logPixels; public uint bpp, width, height, flags, freq, a, b, c, d, e, f, g, h;
        }
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettingsW(string dev, int mode, ref DEVMODE dm);

        public static List<Size> MonitorSizes()
        {
            var list = new List<Size>();
            var m = new DEVMODE(); m.size = (ushort)Marshal.SizeOf(typeof(DEVMODE));
            for (int i = 0; EnumDisplaySettingsW(null, i, ref m); i++)
                if (m.bpp == 32) list.Add(new Size((int)m.width, (int)m.height));
            return list.Distinct().ToList();
        }
    }

    public class DisplayPanel : Panel
    {
        readonly Session s;
        readonly DisplaySettings d;
        readonly CheckBox use = new CheckBox(), black = new CheckBox(), fill = new CheckBox(), wide = new CheckBox(),
            limit = new CheckBox(), show = new CheckBox(), clock = new CheckBox(), seconds = new CheckBox(),
            center = new CheckBox(), back = new CheckBox(), playing = new CheckBox(), always = new CheckBox();
        readonly NumericUpDown width = new NumericUpDown(), height = new NumericUpDown(), fps = new NumericUpDown(), posX = new NumericUpDown(), posY = new NumericUpDown();
        readonly ComboBox mode = new ComboBox();
        readonly TrackBar size = new TrackBar(), clockSize = new TrackBar();
        readonly Label sizeText = new Label(), clockText = new Label();
        readonly FlowLayoutPanel sizeRow = new FlowLayoutPanel(), clockRow = new FlowLayoutPanel(), colorRow = new FlowLayoutPanel(), clockColorRow = new FlowLayoutPanel();
        readonly Timer saveSoon = new Timer { Interval = 300 };   // a slider being dragged changes many times a second
        readonly LinkLabel shape = new LinkLabel();
        readonly Label note = new Label(), wideNote = new Label(), fpsNote = new Label();
        readonly TableLayoutPanel page = new TableLayoutPanel(), body = new TableLayoutPanel(), rates = new TableLayoutPanel();
        readonly FlowLayoutPanel position = new FlowLayoutPanel();
        readonly List<Size> monitor = DisplaySettings.MonitorSizes();
        readonly Size screen = Screen.PrimaryScreen.Bounds.Size;
        bool filling;

        public DisplayPanel(Session session, Font font)
        {
            s = session; d = s.Display;
            Font = font;
            int u = font.Height;
            Dock = DockStyle.Fill; AutoScroll = true; Padding = new Padding(u);
            BackColor = SystemColors.Window; ForeColor = SystemColors.WindowText;

            foreach (var t in new[] { page, body, rates }) { t.AutoSize = true; t.ColumnCount = 1; t.Margin = Padding.Empty; }
            page.ColumnCount = 2;
            page.Location = new Point(u, u);

            use.Text = "Use my own display settings";
            use.Font = new Font(font, FontStyle.Bold);
            use.Margin = new Padding(0, 0, 0, u / 2);
            page.Controls.Add(use, 0, 0);
            page.Controls.Add(body, 0, 1);
            page.Controls.Add(new Label { Text = "Framerate", AutoSize = true, Font = new Font(font, FontStyle.Bold), Margin = new Padding(u * 3, 2, 0, 0) }, 1, 0);
            rates.Margin = new Padding(u * 3, 0, 0, 0);
            page.Controls.Add(rates, 1, 1);

            Row(body, new Label { Text = "Resolution", AutoSize = true }, 2);
            var line = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            foreach (var n in new[] { width, height }) { n.Maximum = DisplaySettings.Max; n.Width = u * 5; n.Margin = new Padding(0, 2, 6, 2); n.TextAlign = HorizontalAlignment.Center; }
            width.Minimum = DisplaySettings.MinW; height.Minimum = DisplaySettings.MinH;
            line.Controls.Add(width);
            line.Controls.Add(new Label { Text = "x", AutoSize = true, Margin = new Padding(0, 6, 6, 0) });
            line.Controls.Add(height);
            var presets = new Button { Text = "Common sizes...", AutoSize = true, Margin = new Padding(6, 0, 0, 0) };
            presets.Click += (o, e) => PresetMenu().Show(presets, new Point(0, presets.Height));
            line.Controls.Add(presets);
            body.Controls.Add(line);
            shape.AutoSize = true; shape.UseMnemonic = false;
            shape.LinkClicked += (o, e) => SetSize(new Size((int)(height.Value * 4 / 3), (int)height.Value));
            Row(body, shape, u / 2);

            wide.Text = "Widescreen fix";
            Row(body, wide, 0);
            wideNote.AutoSize = true; wideNote.ForeColor = SystemColors.GrayText; wideNote.UseMnemonic = false;
            wideNote.Text = "Play in any aspect ratio without stretching the game (yuck).\r\nNot allowed for speedruns.";
            Row(body, wideNote, u);

            Row(body, new Label { Text = "Window", AutoSize = true }, 2);
            mode.DropDownStyle = ComboBoxStyle.DropDownList; mode.Width = u * 14;
            mode.Items.AddRange(new object[] { "Borderless window", "Normal window", "Fullscreen" });
            Row(body, mode, u / 3);
            black.Text = "Black out the rest of the screen";
            fill.Text = "Enlarge the picture to fit the screen";
            Row(body, black, 0);
            Row(body, fill, 0);
            center.Text = "Center it on the screen"; center.Margin = new Padding(0, 4, u / 2, 0);
            position.AutoSize = true; position.WrapContents = false; position.Margin = Padding.Empty;
            foreach (var n in new[] { posX, posY })
            {
                n.Minimum = -DisplaySettings.Max; n.Maximum = DisplaySettings.Max; n.Width = u * 4; n.TextAlign = HorizontalAlignment.Center; n.Margin = new Padding(0, 2, 6, 2);
                position.Controls.Add(new Label { Text = n == posX ? "X" : "Y", AutoSize = true, Margin = new Padding(0, 6, 4, 0) });
                position.Controls.Add(n);
            }
            var place = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, u / 2) };
            place.Controls.Add(center);
            place.Controls.Add(position);
            body.Controls.Add(place);
            playing.Text = "On top while playing (click away to get the taskbar back)";
            always.Text = "Always on top";
            back.Text = "Keep running in the background";
            Row(body, playing, 0);
            Row(body, always, 0);
            Row(body, back, u);

            note.AutoSize = true; note.ForeColor = SystemColors.GrayText; note.UseMnemonic = false;
            Row(body, note, u);

            var rate = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            limit.Text = "Limit the framerate to"; limit.Margin = new Padding(0, 4, 4, 0);
            fps.Minimum = DisplaySettings.MinLimit; fps.Maximum = DisplaySettings.MaxLimit; fps.Width = u * 4; fps.TextAlign = HorizontalAlignment.Center;
            fps.Margin = new Padding(0, 2, 6, 2);
            rate.Controls.Add(limit);
            rate.Controls.Add(fps);
            rate.Controls.Add(new Label { Text = "FPS", AutoSize = true, Margin = new Padding(0, 6, 0, 0) });
            rates.Controls.Add(rate);
            fpsNote.AutoSize = true; fpsNote.ForeColor = SystemColors.GrayText; fpsNote.UseMnemonic = false;
            Row(rates, fpsNote, u / 2);
            show.Text = "Show FPS in the top left corner";
            Row(rates, show, u / 3);
            ColorRow(colorRow, d.FpsColor, u);
            SizeRow(sizeRow, size, sizeText, u);
            Row(rates, new Label { Text = "Clock", AutoSize = true, Font = new Font(font, FontStyle.Bold) }, u / 2);
            rates.Controls[rates.Controls.Count - 1].Margin = new Padding(0, u, 0, u / 2);
            clock.Text = "Show the time in the top left corner";
            Row(rates, clock, 0);
            seconds.Text = "Show seconds";
            Row(rates, seconds, u / 3);
            ColorRow(clockColorRow, d.ClockColor, u);
            SizeRow(clockRow, clockSize, clockText, u);
            Controls.Add(page);

            filling = true;
            use.Checked = d.Enabled; width.Value = d.Width; height.Value = d.Height; mode.SelectedIndex = d.Mode;
            black.Checked = d.BlackOut; fill.Checked = d.Fill; wide.Checked = d.Widescreen;
            limit.Checked = d.LimitFps; fps.Value = d.Limit; show.Checked = d.ShowFps; size.Value = d.FpsSize;
            clock.Checked = d.ShowClock; seconds.Checked = d.ClockSeconds; clockSize.Value = d.ClockSize;
            center.Checked = d.Center; posX.Value = d.X; posY.Value = d.Y; back.Checked = d.Background; playing.Checked = d.Top == 1; always.Checked = d.Top == 2;
            filling = false;
            // One or the other (or neither)
            playing.CheckedChanged += (o, e) => { if (playing.Checked) always.Checked = false; };
            always.CheckedChanged += (o, e) => { if (always.Checked) playing.Checked = false; };
            center.CheckedChanged += (o, e) => { if (!center.Checked && !d.HasPosition) StartFromCenter(); };
            EventHandler ch = (o, e) => Store();
            foreach (var c in new[] { use, black, fill, wide, limit, show, clock, seconds, center, back, playing, always }) { c.AutoSize = true; c.CheckedChanged += ch; }
            foreach (var n in new[] { width, height, fps, posX, posY }) { n.ValueChanged += ch; n.TextChanged += ch; }
            mode.SelectedIndexChanged += ch;
            size.ValueChanged += (o, e) => { d.FpsSize = size.Value; sizeText.Text = d.FpsSize + "%"; saveSoon.Stop(); saveSoon.Start(); };
            clockSize.ValueChanged += (o, e) => { d.ClockSize = clockSize.Value; clockText.Text = d.ClockSize + "%"; saveSoon.Stop(); saveSoon.Start(); };
            saveSoon.Tick += (o, e) => { saveSoon.Stop(); Store(); };
            Disposed += (o, e) => { if (saveSoon.Enabled) { saveSoon.Stop(); try { s.Save(); } catch (IOException) { } catch (UnauthorizedAccessException) { } } };
            Resize += (o, e) => Wrap();
            UpdateHints();
        }

        void SizeRow(FlowLayoutPanel row, TrackBar bar, Label text, int u)
        {
            row.AutoSize = true; row.WrapContents = false; row.Margin = Padding.Empty;
            bar.AutoSize = false; bar.Size = new Size(u * 11, u * 2); bar.Margin = Padding.Empty; bar.TickStyle = TickStyle.None;
            bar.Minimum = 0; bar.Maximum = 100; bar.SmallChange = 1; bar.LargeChange = 10;
            text.AutoSize = true; text.Margin = new Padding(0, 5, 0, 0);
            row.Controls.Add(new Label { Text = "Size", AutoSize = true, Margin = new Padding(0, 5, 0, 0) });
            row.Controls.Add(bar);
            row.Controls.Add(text);
            rates.Controls.Add(row);
        }

        void ColorRow(FlowLayoutPanel row, TextColor c, int u)
        {
            row.AutoSize = true; row.WrapContents = false; row.Margin = new Padding(0, 0, 0, u / 3);
            var pick = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = u * 11, Margin = new Padding(3, 2, u / 2, 4) };
            pick.Items.AddRange(TextColor.Names); pick.SelectedIndex = c.Pick;
            var choose = new Button { Text = "Choose...", Size = new Size(u * 6, u * 2 - 3), FlatStyle = FlatStyle.Flat, Margin = Padding.Empty, UseVisualStyleBackColor = false };
            choose.FlatAppearance.BorderColor = SystemColors.ControlDark;
            Action look = () => { choose.Visible = c.Pick == 2; choose.BackColor = c.Custom; choose.ForeColor = c.Custom.GetBrightness() > 0.5f ? Color.Black : Color.White; };
            look();
            pick.SelectedIndexChanged += (o, e) => { c.Pick = pick.SelectedIndex; look(); Store(); };
            choose.Click += (o, e) =>
            {
                using (var box = new ColorDialog { Color = c.Custom, FullOpen = true }) if (box.ShowDialog(FindForm()) != DialogResult.OK) return; else c.Custom = box.Color;
                look(); Store();
            };
            row.Controls.Add(new Label { Text = "Color", AutoSize = true, Margin = new Padding(0, 6, 0, 0) });
            row.Controls.Add(pick);
            row.Controls.Add(choose);
            rates.Controls.Add(row);
        }

        static void Row(TableLayoutPanel t, Control c, int below) { c.Margin = new Padding(0, 0, 0, below); t.Controls.Add(c); }

        void Wrap()
        {
            int w = Font.Height * 28;
            foreach (var l in new Label[] { shape, note }) l.MaximumSize = new Size(w, 0);
            fpsNote.MaximumSize = new Size(Font.Height * 18, 0);
        }

        // First time off center: fill in where the picture is now, so it can be nudged from there.
        void StartFromCenter()
        {
            double k = Math.Min((double)screen.Width / d.Width, (double)screen.Height / d.Height);
            if (k > 1 && !d.Fill) k = 1;
            bool was = filling; filling = true;
            posX.Value = (int)((screen.Width - d.Width * k) / 2); posY.Value = (int)((screen.Height - d.Height * k) / 2);
            filling = was;
            d.HasPosition = true;
        }

        void SetSize(Size z)
        {
            filling = true; width.Value = z.Width; height.Value = z.Height; filling = false;
            Store();
        }

        ContextMenuStrip PresetMenu()
        {
            var m = new ContextMenuStrip();
            var four = new[] { 480, 600, 768, 960, 1080, 1200, 1440, 2160 }.Select(h => new Size(h * 4 / 3, h)).ToList();
            var fit = new Size(Math.Min(screen.Height, screen.Width * 3 / 4) * 4 / 3, Math.Min(screen.Height, screen.Width * 3 / 4));
            if (!four.Contains(fit)) four.Add(fit);
            foreach (var z in four.Where(x => x.Height <= Math.Max(screen.Height, 1440)).OrderBy(x => x.Height)) Add(m, z, z == fit ? "  (largest for your screen)" : "");
            m.Items.Add(new ToolStripSeparator());
            var wides = new List<Size> { new Size(1280, 720), new Size(1920, 1080), new Size(2560, 1440) };
            if (!wides.Contains(screen) && !DisplaySettings.IsFourThree(screen.Width, screen.Height)) wides.Add(screen);
            foreach (var z in wides.OrderBy(x => x.Width)) Add(m, z, z == screen ? "  (your screen)" : "");
            return m;
        }

        void Add(ContextMenuStrip m, Size z, string extra)
        {
            m.Items.Add(z.Width + " x " + z.Height + "   " + DisplaySettings.Shape(z.Width, z.Height) + extra, null, (o, e) => SetSize(z));
        }

        // While typing, NumericUpDown.Value lags behind the text, so read the text.
        static int Typed(NumericUpDown n)
        {
            int v; if (!int.TryParse(n.Text, out v)) v = (int)n.Value;
            return Math.Max((int)n.Minimum, Math.Min((int)n.Maximum, v));
        }

        void Store()
        {
            if (filling) return;
            if (Typed(width) != d.Width || Typed(height) != d.Height) d.AutoSize = false;
            d.Enabled = use.Checked; d.Width = Typed(width); d.Height = Typed(height); d.Mode = mode.SelectedIndex;
            d.BlackOut = black.Checked; d.Fill = fill.Checked; d.Widescreen = wide.Checked;
            d.LimitFps = limit.Checked; d.Limit = Typed(fps); d.ShowFps = show.Checked; d.ShowClock = clock.Checked; d.ClockSeconds = seconds.Checked;
            d.Center = center.Checked; d.X = Typed(posX); d.Y = Typed(posY); d.Background = back.Checked; d.Top = always.Checked ? 2 : playing.Checked ? 1 : 0;
            try { s.Save(); } catch (Exception e) { MessageBox.Show(FindForm(), e.Message, App.Name, MessageBoxButtons.OK, MessageBoxIcon.Error); }
            UpdateHints();
        }

        public void UpdateHints()
        {
            body.Enabled = use.Checked;
            fps.Enabled = limit.Checked;
            sizeRow.Visible = colorRow.Visible = show.Checked; sizeText.Text = d.FpsSize + "%";
            seconds.Visible = clockRow.Visible = clockColorRow.Visible = clock.Checked; clockText.Text = d.ClockSize + "%";
            int most = limit.Checked ? d.Limit : int.MaxValue;
            fpsNote.Text = most < 60 ? "The game is most stable at 60. Lower is choppier and less smooth but still plays fine."
                : most == 60 ? "60 is the game's normal and most stable framerate."
                : most <= 100 ? "The game and physics are stable enough up until 100, and game loads are much faster."
                : "Not recommended higher than 100. Physics might break and the game could be unstable.";
            fpsNote.ForeColor = most == 60 ? Color.FromArgb(0, 128, 0) : SystemColors.GrayText;
            black.Enabled = fill.Enabled = center.Enabled = mode.SelectedIndex == 0;
            position.Enabled = center.Enabled && !center.Checked;
            playing.Enabled = always.Enabled = back.Enabled = mode.SelectedIndex != 2;
            bool four = DisplaySettings.IsFourThree(d.Width, d.Height);

            string text = "This is " + DisplaySettings.Shape(d.Width, d.Height) + (four ? ", the game's original shape." : ".");
            string link = null;
            if (!four && !wide.Checked)
            {
                link = "Use " + d.Height * 4 / 3 + " x " + d.Height;
                text += " Without the widescreen fix, the picture will look stretched. " + link;
            }
            shape.Links.Clear(); shape.Text = text;
            shape.LinkArea = link == null ? new LinkArea(0, 0) : new LinkArea(text.Length - link.Length, link.Length);

            var notes = new List<string>();
            if (mode.SelectedIndex == 2)
            {
                if (monitor.Count > 0 && !monitor.Contains(new Size(d.Width, d.Height)))
                    notes.Add("Your monitor doesn't offer " + d.Width + " x " + d.Height + " in fullscreen, so a borderless window will be used instead.");
            }
            else if (d.Width > screen.Width || d.Height > screen.Height)
                notes.Add("This is bigger than your " + screen.Width + " x " + screen.Height + " screen, so the picture will be shrunk to fit. It will still look sharper than a smaller resolution.");
            if (s.Engine.Game != null && File.Exists(Path.Combine(s.Engine.Game, "d3d9.dll")))
                notes.Add("There's a d3d9.dll in your game folder, probably Special K. It also changes the resolution, so the two may clash.");
            notes.Add("The resolution in the game's own options menu has no effect while this is on.");
            note.Text = string.Join("\r\n\r\n", notes);
            Wrap();
        }
    }
}
