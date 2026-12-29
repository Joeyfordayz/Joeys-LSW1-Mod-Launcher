// The Progress Tracker's overlay for viewers: only the numbers that matter for the run, in a window OBS can capture.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LswLauncher
{
    public enum Stat { Minikits, SuperKit, Levels, Characters, Extras, Hints, Studs, NoShop, All, LevelKits, Level, Run, AllKits, Episode1, Episode2, Episode3 }   // Run: how far the picked category is

    static class Tracking
    {
        public static readonly Color Green = Color.FromArgb(70, 210, 90);
        public const int CustomRun = 4;
        public static readonly string[] Runs = { "All Minikits", "100% NSR", "100%", "Any%", "Custom" };
        static readonly Stat[][] shown = {
            new[] { Stat.Minikits, Stat.LevelKits, Stat.Run, Stat.Episode1, Stat.Episode2, Stat.Episode3 },
            new[] { Stat.Minikits, Stat.SuperKit, Stat.LevelKits, Stat.Run },
            new[] { Stat.Minikits, Stat.SuperKit, Stat.Characters, Stat.Extras, Stat.Hints, Stat.Studs, Stat.Run },
            new[] { Stat.Levels, Stat.Level, Stat.Run } };
        public static readonly Stat[] Choices = { Stat.Minikits, Stat.LevelKits, Stat.Episode1, Stat.Episode2, Stat.Episode3, Stat.SuperKit, Stat.Levels, Stat.Level, Stat.Characters, Stat.Extras, Stat.Hints, Stat.Studs, Stat.AllKits, Stat.NoShop, Stat.All };
        public static readonly string[] ChoiceNames = { "Minikits", "Minikits in this level", "Episode 1 minikits", "Episode 2 minikits", "Episode 3 minikits", "Super-kits", "Levels", "Current level", "Characters", "Extras", "Hints", "Studs", "All Minikits progress", "100% NSR progress", "100% progress" };

        public static Stat[] Of(OverlaySettings c) { return c.Run == CustomRun ? Choices.Where(x => c.Shown[(int)x]).ToArray() : shown[c.Run]; }

        public struct Value { public string Label, Text; public long Now, Of; public bool Done { get { return Of > 0 && Now >= Of; } } public double Part { get { return Of > 0 ? (double)Now / Of : 0; } } }

        static Value Count(string label, int now, int of) { return new Value { Label = label, Text = now + "/" + of, Now = now, Of = of }; }
        static Value Percent(string label, int now, int of) { return new Value { Label = label, Text = (Math.Floor(now * 1000.0 / of) / 10).ToString("0.0", CultureInfo.InvariantCulture) + "%", Now = now, Of = of }; }   // never says 100 too early

        public static Value Get(Stat s, int run, Progress p)
        {
            int story = p.LevelsDone - (p.Done(Progress.Bonus) ? 1 : 0);
            bool bonus = run == 1 || run == 2 || run == CustomRun;   // A New Hope is part of 100% only
            bool level = p.Level >= 0 && p.Level < Progress.Levels.Length && Progress.Levels[p.Level].Length > 0;
            switch (s)
            {
                case Stat.Minikits: return Count("Minikits", p.AllMinikits, 170);
                case Stat.SuperKit: return Count("Super-kits", p.Pieces, 17);
                case Stat.Levels: return bonus ? Count("Levels", p.LevelsDone, 18) : Count("Levels", story, 17);
                case Stat.Characters: return Count("Characters", p.CharactersBought, Progress.Characters.Length);
                case Stat.Extras: return Count("Extras", p.ExtrasBought, Progress.Extras.Length);
                case Stat.Hints: return Count("Hints", p.HintsBought, Progress.Hints - Progress.FreeHints);
                case Stat.Studs: return new Value { Label = "Studs", Text = p.Studs.ToString("N0", CultureInfo.InvariantCulture), Now = p.Studs };
                case Stat.Episode1: case Stat.Episode2: case Stat.Episode3: { int e = s - Stat.Episode1; var of = Progress.Episodes[e].Value; return Count("Episode " + (e + 1) + " kits", of.Sum(l => p.Minikits(l)), of.Length * 10); }
                case Stat.AllKits: return Percent(Runs[0], p.AllMinikits, 170);
                case Stat.NoShop: return Percent("100% NSR", p.NoShop, Progress.NoShopOf);
                case Stat.All: return Percent("100%", p.All, Progress.AllOf);
                case Stat.LevelKits: return level && p.Level != Progress.Bonus ? Count(Progress.Levels[p.Level], p.Minikits(p.Level), 10) : new Value { Label = "Current level", Text = "-" };
                case Stat.Level: return new Value { Label = "Current level", Text = level ? Progress.Levels[p.Level] : p.Level == 21 ? "Diner" : "-" };
                default: return run == 0 ? Percent(Runs[0], p.AllMinikits, 170) : run == 1 ? Percent(Runs[1], p.NoShop, Progress.NoShopOf) : run == 2 ? Percent(Runs[2], p.All, Progress.AllOf) : Percent(Runs[3], story, 17);
            }
        }
    }

    public class OverlaySettings
    {
        public int Run;                                          // of Tracking.Runs
        public readonly bool[] Shown = new bool[16];             // for Custom
        public static readonly string[] Layouts = { "One line", "Block", "One column" };
        public int Layout = 1, Spacing = 30;                     // spacing in percent
        public bool Arrange = true;                              // find a place for everything
        public readonly Dictionary<Stat, PointF>[] Places = new Dictionary<Stat, PointF>[Tracking.Runs.Length];   // if not, for each category
        public bool Pictures = true, Names = true, Animate = true, Bars = true, OnTop, Open, TrackerOpen = true;
        public TextColor Text = new TextColor();
        public Color Back = Color.Black;
        public Rectangle Window;

        public static OverlaySettings Load(IniSection s)
        {
            var c = new OverlaySettings { Pictures = s.Get("Pictures", "1") == "1", Animate = s.Get("Animate", "1") == "1", Bars = s.Get("Bars", "1") == "1", OnTop = s.Get("AlwaysOnTop") == "1",
                Open = s.Get("Open") == "1", TrackerOpen = s.Get("TrackerOpen", "1") == "1", Text = TextColor.Load(s, "Color") };
            int n; Stat t; float x0, y0;
            c.Names = s.Get("Names", "1") == "1"; c.Arrange = s.Get("Arrange", "1") == "1";
            if (int.TryParse(s.Get("Layout"), out n) && n >= 0 && n < Layouts.Length) c.Layout = n;
            if (int.TryParse(s.Get("Spacing"), out n)) c.Spacing = Math.Max(0, Math.Min(100, n));
            for (int i = 0; i < c.Places.Length; i++)
            {
                c.Places[i] = new Dictionary<Stat, PointF>();
                foreach (var p in s.Get("Places" + i).Split(' '))
                {
                    var v = p.Split(',');
                    if (v.Length == 3 && Enum.TryParse(v[0], out t) && float.TryParse(v[1], NumberStyles.Float, CultureInfo.InvariantCulture, out x0) && float.TryParse(v[2], NumberStyles.Float, CultureInfo.InvariantCulture, out y0) && Math.Abs(x0) < 5000 && Math.Abs(y0) < 5000) c.Places[i][t] = new PointF(x0, y0);
                }
            }
            if (int.TryParse(s.Get("Category"), out n) && n >= 0 && n < Tracking.Runs.Length) c.Run = n;
            foreach (var x in s.Get("Custom", "Minikits,SuperKit,Levels").Split(',')) if (Enum.TryParse(x, out t) && Tracking.Choices.Contains(t)) c.Shown[(int)t] = true;
            if (int.TryParse(s.Get("Background"), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out n)) c.Back = Color.FromArgb(255, Color.FromArgb(n));
            var w = s.Get("Window").Split(',').Select(x => { int v; return int.TryParse(x, out v) ? v : -1; }).ToArray();
            if (w.Length == 4 && w[2] > 0 && w[3] > 0 && w[2] < 10000 && w[3] < 10000) c.Window = new Rectangle(w[0], w[1], w[2], w[3]);
            return c;
        }

        public void Save(IniSection s)
        {
            Action<string, bool> flag = (k, v) => s.Set(k, v ? "1" : "0");
            s.Set("Category", Run.ToString());
            var on = Tracking.Choices.Where(x => Shown[(int)x]).Select(x => x.ToString()).ToArray();
            s.Set("Custom", on.Length > 0 ? string.Join(",", on) : "None");
            flag("Pictures", Pictures); flag("Names", Names); flag("Arrange", Arrange); s.Set("Layout", Layout.ToString()); s.Set("Spacing", Spacing.ToString());
            for (int i = 0; i < Places.Length; i++) s.Set("Places" + i, string.Join(" ", Places[i].Select(p => p.Key + "," + p.Value.X.ToString(CultureInfo.InvariantCulture) + "," + p.Value.Y.ToString(CultureInfo.InvariantCulture)).ToArray()));
            flag("Animate", Animate); flag("Bars", Bars); flag("AlwaysOnTop", OnTop); flag("Open", Open); flag("TrackerOpen", TrackerOpen);
            Text.Save(s, "Color");
            s.Set("Background", (Back.ToArgb() & 0xFFFFFF).ToString("X6"));
            if (Window.Width > 0) s.Set("Window", Window.X + "," + Window.Y + "," + Window.Width + "," + Window.Height);
        }

    }

    // Where everything in the overlay goes. Sizes are for pictures 48 high, the window then scales it all.
    static class OverlayLayout
    {
        const float Picture = 48;
        static readonly string[] widest = { "170/170", "17/17", "18/18", "31/31", "10/10", "8/8", "9,999,999", "100.0%", "100.0%", "10/10", "Escape from Naboo", "100.0%", "100.0%", "60/60", "50/50", "60/60" };   // as in Stat
        static readonly string[] name = { "Minikits", "Super-kits", "Levels", "Characters", "Extras", "Hints", "Studs", "100% NSR", "100%", "Escape from Naboo", "Current level", "All Minikits", "All Minikits", "Episode 1 kits", "Episode 2 kits", "Episode 3 kits" };
        const float LongText = 118;                              // level names get smaller instead of wider
        static readonly float[] textWidth = new float[16], nameWidth = new float[16];

        static OverlayLayout()
        {
            using (var b = new Bitmap(1, 1)) using (var g = Graphics.FromImage(b))
            using (var big = new Font("Segoe UI", 24, FontStyle.Bold, GraphicsUnit.Pixel)) using (var small = new Font("Segoe UI", 14, FontStyle.Regular, GraphicsUnit.Pixel))
                for (int i = 0; i < 16; i++)
                {
                    textWidth[i] = Math.Min(LongText, g.MeasureString(widest[i], big, 10000, StringFormat.GenericTypographic).Width + 2);
                    nameWidth[i] = Math.Min(LongText, g.MeasureString(name[i], small, 10000, StringFormat.GenericTypographic).Width + 2);
                }
        }

        static float Gap(OverlaySettings c) { return c.Pictures ? 2 + c.Spacing * 0.12f : 0; }   // between a picture and its text
        public static float TextLeft(OverlaySettings c) { return c.Pictures ? Picture + Gap(c) : 0; }

        public static SizeF Size(OverlaySettings c, Stat s)
        {
            float w = textWidth[(int)s], h = 26 + (c.Names ? 17 : 0) + (c.Bars ? 6 : 0);
            if (c.Names) w = Math.Max(w, nameWidth[(int)s]);
            return new SizeF(TextLeft(c) + w, c.Pictures ? Math.Max(Picture, h) : h);
        }

        public static int Columns(int layout, int n)
        {
            if (layout == 0) return Math.Max(1, n);
            if (layout == 2) return 1;
            int rows = Math.Max(1, n == 3 ? 2 : (int)Math.Sqrt(n)); return Math.Max(1, (n + rows - 1) / rows);   // 4 are 2x2, 6 are 3x2, 8 are 4x2
        }

        public static Dictionary<Stat, RectangleF> Places(OverlaySettings c)
        {
            var at = new Dictionary<Stat, RectangleF>(); var stats = Tracking.Of(c);
            int cols = Columns(c.Layout, stats.Length); float gx = 6 + c.Spacing * 0.5f, gy = 2 + c.Spacing * 0.3f, x = 0;
            for (int i = 0; i < cols; i++)                       // each column is as wide as it needs
            {
                float w = 0, y = 0;
                for (int k = i; k < stats.Length; k += cols) w = Math.Max(w, Size(c, stats[k]).Width);
                for (int k = i; k < stats.Length; k += cols) { var z = Size(c, stats[k]); at[stats[k]] = new RectangleF(x, y, w, z.Height); y += z.Height + gy; }
                x += w + gx;
            }
            if (!c.Arrange) foreach (var p in c.Places[c.Run]) if (at.ContainsKey(p.Key)) at[p.Key] = new RectangleF(p.Value, Size(c, p.Key));
            return at;
        }

        // Everything together, with a bit of room around it.
        public static RectangleF Bounds(Dictionary<Stat, RectangleF> at)
        {
            var all = RectangleF.Empty;
            foreach (var r in at.Values) all = all.Width > 0 ? RectangleF.Union(all, r) : r;
            return all.Width > 0 ? RectangleF.Inflate(all, 5, 4) : new RectangleF(0, 0, 160, 50);
        }

        // From here on everything stays where it is now.
        public static void Keep(OverlaySettings c)
        {
            var all = Places(c); c.Places[c.Run].Clear();
            foreach (var p in all) c.Places[c.Run][p.Key] = p.Value.Location;
            c.Arrange = false;
        }
    }

    // The overlay's picture, in its window and in the settings. In the settings, things can be dragged around.
    class OverlayView : Control
    {
        readonly OverlaySettings c;
        readonly Dictionary<Stat, long> last = new Dictionary<Stat, long>();
        readonly Dictionary<Stat, int> grew = new Dictionary<Stat, int>();   // when a number last went up
        Progress now;
        RectangleF shown; float k = 1, ox, oy;                   // what part of the layout is where
        Stat? over, held; PointF from; Point grab;
        public bool PassMouse;                                   // the window is moved and resized through it
        public bool Editing;                                     // shows made up numbers while the game isn't running, and can be arranged
        public event Action Moved;
        public bool Dragging { get { return held != null; } }

        public OverlayView(OverlaySettings settings) { c = settings; DoubleBuffered = true; ResizeRedraw = true; }

        public void Look()
        {
            var p = Progress.Read() ?? (Editing ? Progress.Sample : Progress.Nothing);
            bool same = p.Same(now);
            if (!same)
            {
                foreach (Stat s in Enum.GetValues(typeof(Stat)))
                {
                    long v = Tracking.Get(s, c.Run, p).Now, was;
                    if (now != null && now.Live && last.TryGetValue(s, out was) && v > was && s != Stat.LevelKits) grew[s] = Environment.TickCount;
                    last[s] = v;
                }
                now = p;
            }
            if (!same || c.Animate && now != null && (c.Pictures || grew.Values.Any(t => Environment.TickCount - t < 1000))) Invalidate();
        }

        protected override void OnPaintBackground(PaintEventArgs e) { e.Graphics.Clear(c.Back); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; var at = OverlayLayout.Places(c);
            g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            bool light = c.Back.GetBrightness() > 0.6f; var dim = light ? Color.FromArgb(70, 70, 78) : Color.FromArgb(190, 190, 198);
            if (now == null) return;
            if (at.Count == 0)
            {
                using (var b = new SolidBrush(dim)) using (var f = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center }) g.DrawString("Nothing picked", Font, b, ClientRectangle, f);
                return;
            }
            if (held == null)                                    // stays put while something is dragged
            {
                shown = OverlayLayout.Bounds(at); float m = Editing ? 0.9f : 1;
                k = Math.Min(Width * m / shown.Width, Height * m / shown.Height); if (Editing) k = Math.Min(k, Font.Height / 11f);
                ox = (Width - shown.Width * k) / 2 - shown.X * k; oy = (Height - shown.Height * k) / 2 - shown.Y * k;
            }
            int time = c.Animate ? Environment.TickCount & 0x3FFFFFFF | 1 : 0; float left = OverlayLayout.TextLeft(c);
            g.TranslateTransform(ox, oy); g.ScaleTransform(k, k);
            foreach (var one in at)
            {
                var s = one.Key; var r = one.Value; var v = Tracking.Get(s, c.Run, now);
                float room = OverlayLayout.Size(c, s).Width - left, x = r.X + left, high = 26 + (c.Names ? 17 : 0) + (c.Bars ? 6 : 0), y = r.Y + (r.Height - high) / 2;
                float pop = 0; int since;
                if (c.Animate && grew.TryGetValue(s, out since) && (since = Environment.TickCount - since) >= 0 && since < 900) pop = 1 - since / 900f;
                if (Editing && s == (held ?? over)) using (var n = new Pen(Color.FromArgb(150, 150, 160), 1 / k) { DashStyle = DashStyle.Dash }) g.DrawRectangle(n, r.X - 3, r.Y - 2, left + room + 6, r.Height + 4);
                if (c.Pictures)
                {
                    float size = 48 + 6 * pop, mid = r.Y + r.Height / 2;
                    Pictures.Draw(g, s, new RectangleF(r.X + 24 - size / 2, mid - size / 2, size, size), time, v.Part);
                    if (v.Done && s != Stat.Run && s != Stat.AllKits && s != Stat.NoShop && s != Stat.All) Tick(g, r.X + 31, mid + 7);
                }
                var color = v.Done ? Tracking.Green : c.Text.Shown;
                if (c.Names) { Put(g, v.Label, 14, FontStyle.Regular, dim, x, y, room, 17); y += 17; }
                Put(g, v.Text, 24, FontStyle.Bold, Mix(color, light ? Color.Black : Color.White, pop), x, y - 1, room, 27); y += 28;
                if (c.Bars && v.Of > 0)
                {
                    using (var b = new SolidBrush(light ? Color.FromArgb(200, 200, 206) : Color.FromArgb(52, 52, 60))) g.FillRectangle(b, x, y, room, 4);
                    using (var b = new SolidBrush(color)) g.FillRectangle(b, x, y, room * (float)Math.Min(1, v.Part), 4);
                }
            }
        }

        static Color Mix(Color a, Color b, float t) { return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t)); }

        // One line, made smaller if it doesn't fit.
        static void Put(Graphics g, string t, float size, FontStyle style, Color c, float x, float y, float room, float h)
        {
            float w;
            using (var f = new Font("Segoe UI", size, style, GraphicsUnit.Pixel)) w = g.MeasureString(t, f, 10000, StringFormat.GenericTypographic).Width;
            if (w > room) size = Math.Max(8, size * room / w * 0.99f);
            using (var f = new Font("Segoe UI", size, style, GraphicsUnit.Pixel)) using (var b = new SolidBrush(c)) g.DrawString(t, f, b, x, y + (h - f.GetHeight(g)) / 2, StringFormat.GenericTypographic);
        }

        static void Tick(Graphics g, float x, float y)
        {
            using (var b = new SolidBrush(Tracking.Green)) g.FillEllipse(b, x, y, 18, 18);
            using (var n = new Pen(Color.White, 2.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) g.DrawLines(n, new[] { new PointF(x + 4.8f, y + 9.4f), new PointF(x + 7.9f, y + 12.4f), new PointF(x + 13.2f, y + 6) });
        }

        Stat? Hit(Point p)
        {
            if (!Editing || now == null) return null;
            foreach (var one in OverlayLayout.Places(c).Reverse()) if (new RectangleF(one.Value.Location, OverlayLayout.Size(c, one.Key)).Contains((p.X - ox) / k, (p.Y - oy) / k)) return one.Key;
            return null;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            var hit = e.Button == MouseButtons.Left ? Hit(e.Location) : null;
            if (hit == null) return;
            held = hit; grab = e.Location; from = OverlayLayout.Places(c)[hit.Value].Location;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (held == null)
            {
                var hit = Hit(e.Location);
                if (hit != over) { over = hit; Cursor = hit == null ? Cursors.Default : Cursors.SizeAll; Invalidate(); }
                return;
            }
            if (c.Arrange && Math.Abs(e.X - grab.X) + Math.Abs(e.Y - grab.Y) < 4) return;   // a click isn't a drag
            if (c.Arrange || c.Places[c.Run].Count == 0) OverlayLayout.Keep(c);
            float x = from.X + (Math.Max(0, Math.Min(Width, e.X)) - grab.X) / k, y = from.Y + (Math.Max(0, Math.Min(Height, e.Y)) - grab.Y) / k, near = 5 / k;
            foreach (var o in OverlayLayout.Places(c))           // lines up with the others when it's close
                if (o.Key != held) { if (Math.Abs(o.Value.X - x) < near) x = o.Value.X; if (Math.Abs(o.Value.Y - y) < near) y = o.Value.Y; }
            c.Places[c.Run][held.Value] = new PointF((float)Math.Round(x, 1), (float)Math.Round(y, 1));
            Invalidate();
            if (Moved != null) Moved();
        }

        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (held == null) return; held = null; Invalidate(); if (Moved != null) Moved(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (over != null) { over = null; Invalidate(); } }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x84 && PassMouse) { m.Result = (IntPtr)(-1); return; }   // WM_NCHITTEST: HTTRANSPARENT
            base.WndProc(ref m);
        }
    }

    // Nothing but the picture. Drag it anywhere, resize it at the edges, right-click for more.
    class OverlayWindow : Form
    {
        readonly OverlaySettings c;
        readonly OverlayView view;
        readonly Timer timer = new Timer { Interval = 40 };
        SizeF was;                                               // the layout's size that the window was made for
        protected override bool ShowWithoutActivation { get { return true; } }

        public OverlayWindow(TrackerWindows owner, Icon icon)
        {
            c = owner.Settings;
            Text = "Progress Overlay"; Icon = icon; FormBorderStyle = FormBorderStyle.None; MaximizeBox = false; StartPosition = FormStartPosition.Manual; MinimumSize = new Size(40, 20);
            view = new OverlayView(c) { Dock = DockStyle.Fill, PassMouse = true };
            Controls.Add(view);
            var area = Screen.PrimaryScreen.WorkingArea; was = OverlayLayout.Bounds(OverlayLayout.Places(c)).Size;
            if (c.Window.Width > 0) Bounds = c.Window;
            else { float k = Math.Min(1.2f, Math.Min(area.Width * 0.9f / was.Width, area.Height * 0.8f / was.Height)); Size = new Size((int)(was.Width * k), (int)(was.Height * k)); Location = new Point(area.X + (area.Width - Width) / 2, area.Y + area.Height / 8); }
            if (!Screen.AllScreens.Any(x => x.WorkingArea.IntersectsWith(Bounds))) Location = area.Location;   // that screen is gone
            Apply();

            var menu = new ContextMenuStrip();
            menu.Items.Add("-");
            menu.Opening += (o, e) =>
            {
                menu.Items.Clear();
                for (int i = 0; i < Tracking.Runs.Length; i++) { int k = i; menu.Items.Add(new ToolStripMenuItem(Tracking.Runs[i], null, (a, b) => { c.Run = k; owner.Changed(); }) { Checked = c.Run == i }); }
                menu.Items.Add("-");
                for (int i = 0; i < OverlaySettings.Layouts.Length; i++) { int k = i; menu.Items.Add(new ToolStripMenuItem(OverlaySettings.Layouts[i], null, (a, b) => { c.Layout = k; c.Arrange = true; owner.Changed(); }) { Checked = c.Arrange && c.Layout == i }); }
                menu.Items.Add("-");
                menu.Items.Add("Overlay settings...", null, (a, b) => owner.OpenSettings());
                menu.Items.Add("Close", null, (a, b) => Close());
                e.Cancel = false;
            };
            ContextMenuStrip = menu;
            MouseDown += (o, e) => { if (e.Button == MouseButtons.Left) { ReleaseCapture(); SendMessageW(Handle, 0xA1, (IntPtr)2, IntPtr.Zero); } };   // as if its title bar was grabbed
            timer.Tick += (o, e) => view.Look();
            timer.Start(); view.Look();
            FormClosing += (o, e) => { if (WindowState == FormWindowState.Normal) c.Window = Bounds; };
            FormClosed += (o, e) => timer.Dispose();
        }

        // When the layout changes, everything keeps its size and the window changes.
        public void Apply()
        {
            TopMost = c.OnTop; BackColor = c.Back;
            var z = OverlayLayout.Bounds(OverlayLayout.Places(c)).Size;
            if (Math.Abs(z.Width - was.Width) + Math.Abs(z.Height - was.Height) > 0.5f)
            {
                float k = Math.Min(ClientSize.Width / was.Width, ClientSize.Height / was.Height);
                was = z;                                         // Size can be limited by Windows, so it isn't read back
                Size = new Size((int)Math.Round(z.Width * k), (int)Math.Round(z.Height * k));
            }
            view.Invalidate();
        }

        [DllImport("user32")] static extern bool ReleaseCapture();
        [DllImport("user32")] static extern IntPtr SendMessageW(IntPtr h, int m, IntPtr w, IntPtr l);

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg != 0x84) return;                           // WM_NCHITTEST: the edges resize
            int v = m.LParam.ToInt32(), edge = Math.Min(Math.Max(6, Font.Height / 2), ClientSize.Height / 4);
            var p = PointToClient(new Point((short)(v & 0xFFFF), (short)(v >> 16)));
            int x = p.X < edge ? 0 : p.X >= ClientSize.Width - edge ? 2 : 1, y = p.Y < edge ? 0 : p.Y >= ClientSize.Height - edge ? 2 : 1;
            m.Result = (IntPtr)new[] { 13, 12, 14, 10, 1, 11, 16, 15, 17 }[y * 3 + x];
        }
    }

    // What the overlay shows and how it looks.
    class OverlayOptions : Form
    {
        readonly TrackerWindows owner; readonly OverlaySettings c;
        readonly OverlayView view;
        readonly ComboBox run = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }, color = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }, layout = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        readonly CheckBox arrange = new CheckBox { Text = "Arrange automatically", AutoSize = true };
        readonly TrackBar spacing = new TrackBar { Minimum = 0, Maximum = 100, TickStyle = TickStyle.None, AutoSize = false, LargeChange = 10 };
        readonly Label spacingText = new Label { Text = "Spacing", AutoSize = true };
        readonly CheckBox[] boxes = new CheckBox[Tracking.Choices.Length];
        readonly CheckBox pictures = new CheckBox { Text = "Show pictures", AutoSize = true }, names = new CheckBox { Text = "Show names", AutoSize = true }, animate = new CheckBox { Text = "Animations", AutoSize = true }, bars = new CheckBox { Text = "Progress bars", AutoSize = true }, top = new CheckBox { Text = "Always on top", AutoSize = true };
        readonly Button custom, back;
        readonly Timer timer = new Timer { Interval = 40 }, saveSoon = new Timer { Interval = 300 };
        bool filling;

        public OverlayOptions(TrackerWindows o, Icon icon, Font font)
        {
            owner = o; c = o.Settings; Font = font; Icon = icon; int u = font.Height;
            Text = "Overlay Settings"; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false; BackColor = SystemColors.Window; ForeColor = SystemColors.WindowText;
            StartPosition = FormStartPosition.Manual;
            var bold = new Font(font, FontStyle.Bold);
            Func<string, Label> head = t => new Label { Text = t, AutoSize = true, Font = bold, Margin = new Padding(0, 0, 0, u / 3) };
            Func<string, int, Button> button = (t, w) => { var b = new Button { Text = t, Size = new Size(u * w, u * 2 - 3), FlatStyle = FlatStyle.Flat, BackColor = SystemColors.Window, Margin = Padding.Empty }; b.FlatAppearance.BorderColor = SystemColors.ControlDark; return b; };

            view = new OverlayView(c) { Size = new Size(u * 46, u * 15), Margin = new Padding(0, 0, 0, u / 2), Editing = true };
            run.Width = u * 14; run.Items.AddRange(Tracking.Runs); run.Margin = new Padding(0, 0, 0, u / 2);
            var left = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Margin = new Padding(0, 0, u * 2, 0) };
            left.Controls.Add(head("Run category"), 0, 0); left.SetColumnSpan(left.Controls[0], 2);
            left.Controls.Add(run, 0, 1); left.SetColumnSpan(run, 2);
            for (int i = 0; i < boxes.Length; i++)
            {
                int k = i;
                boxes[i] = new CheckBox { Text = Tracking.ChoiceNames[i], AutoSize = true, Margin = new Padding(0, 0, u, 2) };
                boxes[i].CheckedChanged += (a, b) => { if (filling) return; c.Shown[(int)Tracking.Choices[k]] = boxes[k].Checked; owner.Changed(); };
                left.Controls.Add(boxes[i], i / 8, 2 + i % 8);
            }
            var right = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Margin = Padding.Empty };
            right.Controls.Add(head("Look"));
            var colors = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, u / 2) };
            color.Width = u * 11; color.Items.AddRange(TextColor.Names); color.Margin = new Padding(0, 2, u / 2, 4);
            custom = button("Choose...", 6); custom.UseVisualStyleBackColor = false;
            colors.Controls.Add(color); colors.Controls.Add(custom); right.Controls.Add(colors);
            foreach (var b in new[] { pictures, names, bars, animate, top }) { b.Margin = new Padding(0, 0, 0, 2); right.Controls.Add(b); }
            back = button("Background color...", 12); back.Margin = new Padding(0, u / 2, 0, 0); right.Controls.Add(back);

            var middle = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Margin = Padding.Empty };
            middle.Controls.Add(left, 0, 0); middle.Controls.Add(right, 1, 0);
            var done = button("Done", 7); done.Font = bold; done.Anchor = AnchorStyles.Right; done.Margin = new Padding(0, u, 0, 0);
            var page = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Location = new Point(u, u) };
            var line = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, u / 4) };
            arrange.Margin = new Padding(0, 4, u, 0); layout.Width = u * 8; layout.Items.AddRange(OverlaySettings.Layouts); layout.Margin = new Padding(0, 2, u * 2, 0);
            spacingText.Margin = new Padding(0, 5, 0, 0); spacing.Size = new Size(u * 11, u * 2); spacing.Margin = Padding.Empty;
            line.Controls.AddRange(new Control[] { arrange, layout, spacingText, spacing });
            page.Controls.Add(view); page.Controls.Add(line);
            page.Controls.Add(new Label { Text = "Drag anything in the picture to put it where you want.", AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(0, 0, 0, u) });
            page.Controls.Add(middle);
            page.Controls.Add(new Label { Text = "In OBS, add it with Window Capture.\nFor a see-through background, pick a color like green here and add a Color Key filter there.", AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(0, u, 0, 0) });
            page.Controls.Add(done);
            Controls.Add(page);
            Refill();
            ClientSize = new Size(page.PreferredSize.Width + u * 2, page.PreferredSize.Height + u * 2);

            run.SelectedIndexChanged += (a, b) => { if (filling) return; c.Run = run.SelectedIndex; owner.Changed(); };
            color.SelectedIndexChanged += (a, b) => { if (filling) return; c.Text.Pick = color.SelectedIndex; owner.Changed(); };
            custom.Click += (a, b) => { var n = Pick(c.Text.Custom); if (n != null) { c.Text.Custom = n.Value; owner.Changed(); } };
            back.Click += (a, b) => { var n = Pick(c.Back); if (n != null) { c.Back = n.Value; owner.Changed(); } };
            EventHandler look = (a, b) => { if (filling) return; c.Pictures = pictures.Checked; c.Names = names.Checked; c.Animate = animate.Checked; c.Bars = bars.Checked; c.OnTop = top.Checked; owner.Changed(); };
            foreach (var b in new[] { pictures, names, bars, animate, top }) b.CheckedChanged += look;
            arrange.CheckedChanged += (a, b) =>
            {
                if (filling) return;
                if (!arrange.Checked && c.Places[c.Run].Count == 0) OverlayLayout.Keep(c);
                c.Arrange = arrange.Checked; owner.Changed();
            };
            layout.SelectedIndexChanged += (a, b) => { if (filling) return; c.Layout = layout.SelectedIndex; owner.Changed(); };
            spacing.ValueChanged += (a, b) => { if (filling) return; c.Spacing = spacing.Value; view.Invalidate(); Later(); };
            view.Moved += () => { if (arrange.Checked != c.Arrange) Refill(); Later(); };
            saveSoon.Tick += (a, b) => { if (view.Dragging) return; saveSoon.Stop(); owner.Changed(); };
            done.Click += (a, b) => Close();
            timer.Tick += (a, b) => view.Look();
            timer.Start(); view.Look();
            FormClosed += (a, b) => { timer.Dispose(); if (saveSoon.Enabled) owner.Changed(); saveSoon.Dispose(); };
        }

        void Later() { saveSoon.Stop(); saveSoon.Start(); }

        Color? Pick(Color from) { using (var d = new ColorDialog { Color = from, FullOpen = true }) return d.ShowDialog(this) == DialogResult.OK ? d.Color : (Color?)null; }

        public void Refill()
        {
            filling = true;
            run.SelectedIndex = c.Run;
            var on = Tracking.Of(c);
            for (int i = 0; i < boxes.Length; i++) { boxes[i].Enabled = c.Run == Tracking.CustomRun; boxes[i].Checked = on.Contains(Tracking.Choices[i]) || c.Run == 0 && Tracking.Choices[i] == Stat.AllKits || c.Run == 1 && Tracking.Choices[i] == Stat.NoShop || c.Run == 2 && Tracking.Choices[i] == Stat.All; }
            color.SelectedIndex = c.Text.Pick;
            custom.Visible = c.Text.Pick == 2; custom.BackColor = c.Text.Custom; custom.ForeColor = c.Text.Custom.GetBrightness() > 0.5f ? Color.Black : Color.White;
            pictures.Checked = c.Pictures; names.Checked = c.Names; arrange.Checked = c.Arrange; layout.SelectedIndex = c.Layout; spacing.Value = c.Spacing; layout.Enabled = spacing.Enabled = spacingText.Enabled = c.Arrange; animate.Checked = c.Animate; bars.Checked = c.Bars; top.Checked = c.OnTop;
            filling = false;
            view.Invalidate();
        }
    }

    // Keeps track of the tracker's windows.
    class TrackerWindows
    {
        readonly Session s; readonly Form main;
        TrackerWindow tracker; OverlayWindow overlay; OverlayOptions options;
        bool closing;
        public TrackerWindows(Session session, Form launcher) { s = session; main = launcher; }
        public OverlaySettings Settings { get { return s.Overlay; } }
        public bool AnyOpen { get { return tracker != null || overlay != null; } }
        public bool OverlayOpen { get { return overlay != null; } }

        // The game was launched: opens what was open last time.
        public void Launched() { if (Settings.TrackerOpen || !Settings.Open) Open(false); if (Settings.Open) OpenOverlay(); }

        public void Open(bool front)
        {
            Settings.TrackerOpen = true;
            if (tracker == null)
            {
                Pictures.Load(s.Engine.Game);
                tracker = new TrackerWindow(s, this, main.Icon, main.Font);
                tracker.FormClosed += (o, e) => { tracker = null; if (!closing) Settings.TrackerOpen = false; Save(); };
                tracker.Show();                                  // on its own, so it stays when the launcher is minimized
            }
            else if (tracker.WindowState == FormWindowState.Minimized) tracker.WindowState = FormWindowState.Normal;
            if (front) tracker.Activate();
        }

        public void OpenOverlay()
        {
            if (overlay != null) return;
            Settings.Open = true;
            Pictures.Load(s.Engine.Game);
            overlay = new OverlayWindow(this, main.Icon);
            overlay.FormClosed += (o, e) => { overlay = null; if (!closing) Settings.Open = false; Save(); if (tracker != null) tracker.Refill(); };
            overlay.Show();
            Save(); if (tracker != null) tracker.Refill();
        }
        public void CloseOverlay() { if (overlay != null) overlay.Close(); }

        public void OpenSettings()
        {
            if (options != null) { options.Activate(); return; }
            options = new OverlayOptions(this, main.Icon, main.Font);
            options.FormClosed += (o, e) => options = null;
            var by = tracker != null ? (Form)tracker : overlay; var r = by.Bounds; var a = Screen.FromControl(by).WorkingArea;
            options.Location = new Point(Math.Max(a.X, Math.Min(a.Right - options.Width, r.X + (r.Width - options.Width) / 2)), Math.Max(a.Y, Math.Min(a.Bottom - options.Height, r.Y + (r.Height - options.Height) / 2)));
            options.TopMost = Settings.OnTop;                    // or it could end up behind the overlay
            options.Show();
        }

        // A setting was changed somewhere: everything open follows.
        public void Changed()
        {
            if (overlay != null) overlay.Apply();
            if (options != null) { options.TopMost = Settings.OnTop; options.Refill(); }
            if (tracker != null) tracker.Refill();
            Save();
        }

        void Save() { try { s.Save(); } catch (System.IO.IOException) { } catch (UnauthorizedAccessException) { } }
        public void CloseAll() { closing = true; if (options != null) options.Close(); if (overlay != null) overlay.Close(); if (tracker != null) tracker.Close(); }
    }
}
