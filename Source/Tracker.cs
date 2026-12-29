// The Progress Tracker's window. Core\LSWDisplay.dll shares the game's current save (see progress.cpp), this shows it.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Text;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace LswLauncher
{
    // The game's current save.
    class Progress
    {
        public const string Variable = "LSW_PROGRESS";           // what the mod's Meta.ini turns on
        public const int Bonus = 20;                             // A New Hope
        const int Size = 12 + 0x210;

        public static readonly KeyValuePair<string, int[]>[] Episodes = {
            new KeyValuePair<string, int[]>("Episode I", new[] { 0, 1, 2, 3, 4, 5 }), new KeyValuePair<string, int[]>("Episode II", new[] { 7, 8, 9, 10, 11 }),
            new KeyValuePair<string, int[]>("Episode III", new[] { 13, 14, 15, 16, 17, 18 }), new KeyValuePair<string, int[]>("Bonus", new[] { Bonus }) };
        public static readonly string[] Levels = { "Negotiations", "Invasion of Naboo", "Escape from Naboo", "Mos Espa Podrace", "Retake Theed Palace", "Darth Maul", "", "Discovery on Kamino", "Droid Factory",
            "Jedi Battle", "Gunship Cavalry", "Count Dooku", "", "Battle over Coruscant", "Chancellor in Peril", "General Grievous", "Defense of Kashyyyk", "Ruin of the Jedi", "Darth Vader", "", "A New Hope", "" };
        // in the order of the game's own list, which is also the order of the bits
        public static readonly string[] Characters = { "Gonk Droid", "PK Droid", "Battle Droid (Security)", "Battle Droid", "Battle Droid (Commander)", "Droideka", "Royal Guard", "Padmé", "Darth Maul", "Clone",
            "Geonosian", "Battle Droid (Geonosis)", "Super Battle Droid", "Jango Fett", "Boba Fett", "Luminara", "Ki-Adi Mundi", "Kit Fisto", "Shaak Ti", "Count Dooku", "Grievous' Bodyguard", "General Grievous",
            "Clone (Episode III)", "Clone (Episode III, Pilot)", "Clone (Episode III, Swamp)", "Clone (Episode III, Walker)", "Mace Windu (Episode III)", "Disguised Clone", "Darth Sidious", "Rebel Trooper", "Princess Leia" };
        public static readonly string[] Extras = { "Invincibility", "Silhouettes", "Purple", "Moustaches", "Minikit Detector", "Tea Cups", "Brushes", "Big Blasters", "Classic Blasters", "Silly Blasters" };
        public const int FreeHints = 5, Hints = 13;              // the first five cost nothing

        readonly byte[] raw = new byte[Size];
        public int Level { get { return BitConverter.ToInt32(raw, 4); } }
        public int PiecesInGame { get { return BitConverter.ToInt32(raw, 8); } }
        byte Save(int at) { return raw[12 + at]; }
        ulong Bits(int at) { return BitConverter.ToUInt64(raw, 12 + at); }

        public bool Done(int level) { return Save(0x110 + level * 8 + 1) != 0; }
        public bool Piece(int level) { return Save(0x110 + level * 8 + 2) != 0; }
        public int Minikits(int level) { return Save(0x110 + level * 8 + 4); }
        public bool HasHint(int n) { return (Bits(0x1C0) >> n & 1) != 0; }
        public bool HasCharacter(int n) { return (Bits(0x1C8) >> n & 1) != 0; }
        public bool HasExtra(int n) { return (Bits(0x1D0) >> n & 1) != 0; }
        public uint Studs { get { return BitConverter.ToUInt32(raw, 12 + 0x204); } }

        static IEnumerable<int> Played { get { return Episodes.SelectMany(e => e.Value); } }
        public int LevelsDone { get { return Played.Count(Done); } }
        public int Pieces { get { return Played.Count(Piece); } }
        public int AllMinikits { get { return Played.Sum(l => Minikits(l)); } }
        public int CharactersBought { get { return Enumerable.Range(0, Characters.Length).Count(HasCharacter); } }
        public int ExtrasBought { get { return Enumerable.Range(0, Extras.Length).Count(HasExtra); } }
        public int HintsBought { get { return Enumerable.Range(FreeHints, Hints - FreeHints).Count(HasHint); } }
        public int NoShop { get { return LevelsDone + Pieces + AllMinikits; } }
        public const int NoShopOf = 18 + 17 + 170;
        public int All { get { return NoShop + CharactersBought + ExtrasBought + HintsBought; } }
        public static int AllOf { get { return NoShopOf + Characters.Length + Extras.Length + Hints - FreeHints; } }

        [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern IntPtr OpenFileMappingW(int access, bool inherit, string name);
        [DllImport("kernel32")] static extern IntPtr MapViewOfFile(IntPtr map, int access, int high, int low, IntPtr size);
        [DllImport("kernel32")] static extern bool UnmapViewOfFile(IntPtr view);
        [DllImport("kernel32")] static extern bool CloseHandle(IntPtr h);

        // null: the game isn't running with the tracker on, or hasn't got that far yet
        public static Progress Read()
        {
            const int read = 4;                                  // FILE_MAP_READ, all the game allows
            var map = OpenFileMappingW(read, false, @"Local\JoeysLSW1Launcher.Progress");
            if (map == IntPtr.Zero) return null;
            var view = MapViewOfFile(map, read, 0, 0, (IntPtr)Size);
            CloseHandle(map);
            if (view == IntPtr.Zero) return null;
            var p = new Progress();
            Marshal.Copy(view, p.raw, 0, Size);
            UnmapViewOfFile(view);
            return p.raw[0] != 0 ? p : null;
        }

        // Shown while there's no game to look at.
        public static readonly Progress Nothing = MakeNothing();
        static Progress MakeNothing() { var p = new Progress(); BitConverter.GetBytes(-1).CopyTo(p.raw, 4); return p; }
        public bool Live { get { return raw[0] != 0; } }         // read from the game

        // Made up, for the overlay's settings while the game isn't running.
        public static readonly Progress Sample = MakeSample();
        static Progress MakeSample()
        {
            var p = new Progress(); p.raw[4] = 9; p.raw[8] = 17;
            foreach (int l in Played) if (l < 9) { int at = 12 + 0x110 + l * 8; p.raw[at] = p.raw[at + 1] = 1; p.raw[at + 2] = (byte)(l % 3 == 1 ? 0 : 1); p.raw[at + 4] = 10; }
            p.raw[12 + 0x110 + 9 * 8 + 4] = 6;
            p.raw[12 + 0x1C0] = 0xE0; p.raw[12 + 0x1C8] = 0xFF; p.raw[12 + 0x1C9] = 0x0F; p.raw[12 + 0x1D0] = 0x0F;
            BitConverter.GetBytes(1254300).CopyTo(p.raw, 12 + 0x204);
            return p;
        }

        public bool Same(Progress o) { return o != null && raw.SequenceEqual(o.raw); }

        public string Text()
        {
            var t = new StringBuilder();
            t.AppendLine("level " + Level + ", super-kit pieces in game " + PiecesInGame);
            for (int i = 0; i < raw.Length - 12; i += 16) t.AppendLine(i.ToString("X3") + "  " + string.Join(" ", raw.Skip(12 + i).Take(16).Select(b => b.ToString("X2"))));
            return t.ToString();
        }
    }

    // The runner's screen: everything, down to each level and shop item.
    class TrackerWindow : Form
    {
        static readonly Color back = Color.FromArgb(18, 18, 22), bright = Color.FromArgb(235, 235, 235), dim = Color.FromArgb(120, 120, 128), orange = Color.FromArgb(0xFE, 0xBE, 0x00), green = Tracking.Green;
        const float W = 1200, H = 716;                           // what it's drawn for, then scaled to the window
        readonly Session s; readonly TrackerWindows all;
        readonly Timer timer = new Timer { Interval = 66 };
        readonly ComboBox run = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        readonly Button pop;
        readonly FlowLayoutPanel strip;
        Progress now = Progress.Nothing; bool filling;

        protected override bool ShowWithoutActivation { get { return true; } }   // the game is starting, leave it in front

        public TrackerWindow(Session session, TrackerWindows windows, Icon icon, Font font)
        {
            s = session; all = windows; Font = font; int u = font.Height;
            Text = "Progress Tracker"; Icon = icon; BackColor = back; DoubleBuffered = true; ResizeRedraw = true;
            StartPosition = FormStartPosition.Manual; MinimumSize = new Size(u * 34, u * 22);

            strip = new FlowLayoutPanel { Dock = DockStyle.Top, WrapContents = false, Height = u * 2 + 11, Padding = new Padding(8, 6, 0, 0), BackColor = SystemColors.Control, ForeColor = SystemColors.ControlText };
            Func<string, int, Button> button = (t, w) => { var b = new Button { Text = t, Size = new Size(u * w, u * 2 - 1), FlatStyle = FlatStyle.Flat, BackColor = SystemColors.Window, Margin = new Padding(0, 0, 6, 0) }; b.FlatAppearance.BorderColor = SystemColors.ControlDark; return b; };
            run.Width = u * 9; run.Items.AddRange(Tracking.Runs); run.Margin = new Padding(3, 3, 8, 0);
            pop = button("", 11); var settings = button("Overlay settings...", 11);
            strip.Controls.Add(new Label { Text = "Overlay", AutoSize = true, Margin = new Padding(0, u / 2, 0, 0) });
            strip.Controls.Add(run); strip.Controls.Add(pop); strip.Controls.Add(settings);
            Controls.Add(strip);
            Refill();
            run.SelectedIndexChanged += (o, e) => { if (filling) return; all.Settings.Run = run.SelectedIndex; all.Changed(); };
            pop.Click += (o, e) => { if (all.OverlayOpen) all.CloseOverlay(); else all.OpenOverlay(); };
            settings.Click += (o, e) => all.OpenSettings();

            var area = Screen.PrimaryScreen.WorkingArea;
            var r = s.TrackerWindow;
            if (r.Width > 0 && Screen.AllScreens.Any(x => x.WorkingArea.IntersectsWith(r))) Bounds = r;
            else
            {
                float k = Math.Min(1, Math.Min(area.Width * 0.95f / W, (area.Height * 0.92f - strip.Height) / H));
                ClientSize = new Size((int)(W * k), (int)(H * k) + strip.Height); Location = new Point(area.X + Math.Max(0, (area.Width - Width) / 2), area.Y + Math.Max(0, (area.Height - Height) / 2));
            }

            var menu = new ContextMenuStrip();
            menu.Items.Add("Copy raw numbers", null, (o, e) => { if (now.Live) try { Clipboard.SetText(now.Text()); } catch (ExternalException) { } });
            ContextMenuStrip = menu;
            timer.Tick += (o, e) => Look();
            timer.Start();
            FormClosing += (o, e) => { if (WindowState == FormWindowState.Normal) s.TrackerWindow = Bounds; };
            FormClosed += (o, e) => timer.Dispose();
            Look();
        }

        public void Refill() { filling = true; run.SelectedIndex = all.Settings.Run; pop.Text = all.OverlayOpen ? "Close overlay" : "Pop out overlay"; filling = false; Invalidate(); }

        void Look()
        {
            var p = Progress.Read() ?? Progress.Nothing;
            if (!p.Same(now)) { now = p; Invalidate(); }
            else if (all.Settings.Pictures && all.Settings.Animate) Invalidate(new Rectangle(0, strip.Height, ClientSize.Width, (int)(70 * Scaled) + 2));   // only the row with moving pictures
        }

        float Scaled { get { return Math.Min(ClientSize.Width / W, (ClientSize.Height - strip.Height) / H); } }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            float k = Scaled;
            if (k <= 0) return;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.TranslateTransform((ClientSize.Width - W * k) / 2, strip.Height); g.ScaleTransform(k, k);
            bool pictures = all.Settings.Pictures; int time = all.Settings.Animate ? Environment.TickCount & 0x3FFFFFFF | 1 : 0;
            using (var big = new Font("Segoe UI", 21, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var bold = new Font("Segoe UI", 14, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var plain = new Font("Segoe UI", 14, FontStyle.Regular, GraphicsUnit.Pixel))
            {
                Action<string, Font, Color, float, float> put = (t, f, c, left, top) => { using (var b = new SolidBrush(c)) g.DrawString(t, f, b, left, top, StringFormat.GenericTypographic); };

                float at = 20;
                foreach (var x in new[] { new { s = Stat.Minikits, w = 140 }, new { s = Stat.SuperKit, w = 122 }, new { s = Stat.Levels, w = 122 }, new { s = Stat.Characters, w = 130 }, new { s = Stat.Extras, w = 122 }, new { s = Stat.Hints, w = 108 },
                    new { s = Stat.Studs, w = 168 }, new { s = Stat.NoShop, w = 136 }, new { s = Stat.All, w = 100 } })
                {
                    var v = Tracking.Get(x.s, Tracking.CustomRun, now);
                    if (pictures) Pictures.Draw(g, x.s, new RectangleF(at, 14, 42, 42), time, v.Part);
                    put(v.Label, plain, dim, at + (pictures ? 48 : 4), 14); put(v.Text, big, v.Done ? green : orange, at + (pictures ? 48 : 4), 32);
                    at += x.w;
                }

                if (e.ClipRectangle.Bottom <= strip.Height + 72 * k) return;   // only the moving pictures are due
                float y = 82;
                put("Done", bold, dim, 220, y); put("Super-kits", bold, dim, 280, y); put("Minikits", bold, dim, 372, y);
                foreach (var ep in Progress.Episodes)
                {
                    put(ep.Key, bold, orange, 24, y); y += 24;
                    foreach (int l in ep.Value)
                    {
                        bool kit = l != Progress.Bonus, done = now.Done(l) && (!kit || now.Piece(l) && now.Minikits(l) >= 10);
                        if (l == now.Level) using (var b = new SolidBrush(Color.FromArgb(44, 44, 54))) g.FillRectangle(b, 18, y - 2, 440, 22);
                        put(Progress.Levels[l], plain, done ? green : bright, 24, y);
                        Tick(g, 230, y, now.Done(l));
                        if (kit) { Tick(g, 304, y, now.Piece(l)); put(now.Minikits(l) + "/10", plain, now.Minikits(l) >= 10 ? green : now.Minikits(l) > 0 ? bright : dim, 384, y); }
                        y += 22;
                    }
                    y += 10;
                }

                if (!now.Live) { put("Waiting for the game. Tick Progress Tracker in the", plain, dim, 24, 668); put("Mods tab, then click Launch.", plain, dim, 24, 687); }
                put("Characters", bold, orange, 500, 82);
                for (int i = 0; i < Progress.Characters.Length; i++)
                {
                    bool have = now.HasCharacter(i); float x = i < 16 ? 500 : 742; y = 106 + i % 16 * 37.5f;
                    Tick(g, x + 2, y + 7, have);
                    bool face = pictures && Pictures.Face(g, i, new RectangleF(x + 22, y, 34, 34), have ? 1 : 0.35f);
                    put(Progress.Characters[i], plain, have ? bright : dim, x + (face ? 62 : 24), y + 7);
                }
                y = 82; put("Extras", bold, orange, 1000, y); y += 24;
                for (int i = 0; i < Progress.Extras.Length; i++, y += 26) { bool have = now.HasExtra(i); Tick(g, 1002, y, have); bool pic = pictures && Pictures.Extra(g, i, new RectangleF(1021, y - 2, 24, 24), have ? 1 : 0.5f); put(Progress.Extras[i], plain, have ? bright : dim, pic ? 1052 : 1024, y); }
                y += 14; put("Hints", bold, orange, 1000, y); y += 24;
                for (int i = Progress.FreeHints; i < Progress.Hints; i++, y += 26) { bool have = now.HasHint(i); Tick(g, 1002, y, have); bool pic = pictures && Pictures.Hint(g, new RectangleF(1022, y - 1, 21, 21), have ? 1 : 0.5f); put("Hint for " + (i - Progress.FreeHints + 1) * 10 + " studs", plain, have ? bright : dim, pic ? 1052 : 1024, y); }
            }
        }

        static void Tick(Graphics g, float x, float y, bool on)
        {
            using (var box = new Pen(on ? green : Color.FromArgb(70, 70, 78), 1.5f)) g.DrawRectangle(box, x, y + 3, 12, 12);
            if (on) using (var n = new Pen(green, 2.2f)) g.DrawLines(n, new[] { new PointF(x + 2.5f, y + 9), new PointF(x + 5, y + 12), new PointF(x + 10, y + 5.5f) });
        }
    }
}
