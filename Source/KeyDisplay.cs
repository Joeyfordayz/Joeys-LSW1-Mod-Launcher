// Keyboard display: the keys a player uses, in a window of its own for OBS. Which keys those are comes from the game itself
// (keys.cpp in Core\LSWDisplay.dll) while it's running, and is remembered for when it isn't.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace LswLauncher
{
    public class KeyDisplaySettings
    {
        public const int Count = 10;                             // the same order as in keys.cpp
        public static readonly string[] Actions = { "Left", "Right", "Up", "Down", "Tag", "Special", "Jump", "Attack", "L1", "R1" };
        public static readonly string[] Shows = { "Compact", "All keys", "Custom" }, Labels = { "Key", "Action", "Key and action" };
        public int Players = 1, Show, Label = 1, Spacing = 30;       // Players: 0 one, 1 two, 2 both
        public bool Arrange = true, OnTop;
        public readonly bool[] Shown = new bool[Count];          // for Custom
        public readonly Dictionary<int, PointF>[] Places = { new Dictionary<int, PointF>(), new Dictionary<int, PointF>(), new Dictionary<int, PointF>() };   // by Players, once dragged. player * Count + action
        public readonly int[][] Keys = { new[] { 30, 32, 17, 31, 34, 22, 36, 37, 2, 4 }, new[] { 203, 205, 200, 208, 73, 71, 79, 80, 8, 10 } };   // the game's own to begin with
        public TextColor Pressed = new TextColor();
        public Color Back = Color.Black;
        public Rectangle Window;

        public static KeyDisplaySettings Load(IniSection s)
        {
            var c = new KeyDisplaySettings { Arrange = s.Get("Arrange", "1") == "1", OnTop = s.Get("AlwaysOnTop") == "1", Pressed = TextColor.Load(s, "Color") };
            Func<string, int, int, int> num = (k, most, other) => { int v; return int.TryParse(s.Get(k), out v) && v >= 0 && v <= most ? v : other; };
            c.Players = num("Players", 2, 1); c.Show = num("Show", 2, 0); c.Label = num("Text", 2, 1); c.Spacing = num("Spacing", 100, 30);
            int n; float x, y;
            foreach (var t in s.Get("Custom", "0,1,2,3,4,5,6,7").Split(',')) if (int.TryParse(t, out n) && n >= 0 && n < Count) c.Shown[n] = true;
            if (int.TryParse(s.Get("Background"), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out n)) c.Back = Color.FromArgb(255, Color.FromArgb(n));
            for (int i = 0; i < 3; i++) foreach (var t in s.Get("Spots" + i).Split(' '))
            {
                var v = t.Split(',');
                if (v.Length == 3 && int.TryParse(v[0], out n) && n >= 0 && n < Count * 2 && float.TryParse(v[1], NumberStyles.Float, CultureInfo.InvariantCulture, out x) && float.TryParse(v[2], NumberStyles.Float, CultureInfo.InvariantCulture, out y) && Math.Abs(x) < 5000 && Math.Abs(y) < 5000) c.Places[i][n] = new PointF(x, y);
            }
            for (int p = 0; p < 2; p++)
            {
                var k = s.Get("Keys" + (p + 1)).Split(',').Select(t => { int v; return int.TryParse(t, out v) && v >= 0 && v < 0xEE ? v : -1; }).ToArray();
                if (k.Length == Count && k.All(v => v >= 0)) c.Keys[p] = k;
            }
            var w = s.Get("Window").Split(',').Select(t => { int v; return int.TryParse(t, out v) ? v : -1; }).ToArray();
            if (w.Length == 4 && w[2] > 0 && w[3] > 0 && w[2] < 10000 && w[3] < 10000) c.Window = new Rectangle(w[0], w[1], w[2], w[3]);
            return c;
        }

        public void Save(IniSection s)
        {
            s.Set("Players", Players.ToString()); s.Set("Show", Show.ToString()); s.Set("Text", Label.ToString()); s.Set("Spacing", Spacing.ToString());
            s.Set("Arrange", Arrange ? "1" : "0"); s.Set("AlwaysOnTop", OnTop ? "1" : "0"); Pressed.Save(s, "Color");
            var on = Enumerable.Range(0, Count).Where(i => Shown[i]).Select(i => i.ToString()).ToArray();
            s.Set("Custom", on.Length > 0 ? string.Join(",", on) : "None");
            s.Set("Background", (Back.ToArgb() & 0xFFFFFF).ToString("X6"));
            for (int i = 0; i < 3; i++) s.Set("Spots" + i, string.Join(" ", Places[i].Select(p => p.Key + "," + p.Value.X.ToString(CultureInfo.InvariantCulture) + "," + p.Value.Y.ToString(CultureInfo.InvariantCulture)).ToArray()));
            for (int p = 0; p < 2; p++) s.Set("Keys" + (p + 1), string.Join(",", Keys[p].Select(k => k.ToString()).ToArray()));
            if (Window.Width > 0) s.Set("Window", Window.X + "," + Window.Y + "," + Window.Width + "," + Window.Height);
        }

        public bool Has(int action) { return Show == 1 || (Show == 0 ? action < 8 : Shown[action]); }
    }

    // Names and state of keys. They are numbered like DirectInput does: the keyboard's own number, plus 128 for the extended ones.
    static class Keyboard
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Shared { public int Found; [MarshalAs(UnmanagedType.ByValArray, SizeConst = 10)] public int[] Keys1; public uint Down1; [MarshalAs(UnmanagedType.ByValArray, SizeConst = 10)] public int[] Keys2; public uint Down2; }

        [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern IntPtr OpenFileMappingW(int access, bool inherit, string name);
        [DllImport("kernel32")] static extern IntPtr MapViewOfFile(IntPtr map, int access, int high, int low, IntPtr size);
        [DllImport("kernel32")] static extern bool UnmapViewOfFile(IntPtr view);
        [DllImport("kernel32")] static extern bool CloseHandle(IntPtr h);
        [DllImport("user32")] static extern short GetAsyncKeyState(int key);
        [DllImport("user32")] static extern uint MapVirtualKeyW(uint code, uint type);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetKeyNameTextW(int code, StringBuilder name, int size);
        [DllImport("user32")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32")] static extern int GetWindowThreadProcessId(IntPtr window, out int process);

        static readonly int self = System.Diagnostics.Process.GetCurrentProcess().Id;

        // Which keys are down for each player. True if the game has other keys than before.
        public static bool Read(KeyDisplaySettings c, uint[] down)
        {
            var map = OpenFileMappingW(4, false, @"Local\JoeysLSW1Launcher.Keys");   // FILE_MAP_READ
            if (map != IntPtr.Zero)
            {
                var view = MapViewOfFile(map, 4, 0, 0, (IntPtr)Marshal.SizeOf(typeof(Shared)));
                CloseHandle(map);
                if (view != IntPtr.Zero)
                {
                    var g = (Shared)Marshal.PtrToStructure(view, typeof(Shared));
                    UnmapViewOfFile(view);
                    if (g.Found != 0)
                    {
                        down[0] = g.Down1; down[1] = g.Down2; bool other = false;
                        for (int p = 0; p < 2; p++)
                        {
                            var k = p == 0 ? g.Keys1 : g.Keys2;
                            if (k.All(x => x == 0) || k.SequenceEqual(c.Keys[p])) continue;   // a player with only a controller keeps what's there
                            c.Keys[p] = k; other = true;
                        }
                        return other;
                    }
                }
            }
            // Without the game, the launcher looks itself, but only while it's in front.
            int front; GetWindowThreadProcessId(GetForegroundWindow(), out front);
            for (int p = 0; p < 2; p++)
            {
                down[p] = 0;
                if (front == self) for (int i = 0; i < KeyDisplaySettings.Count; i++) if (c.Has(i) && IsDown(c.Keys[p][i])) down[p] |= 1u << i;
            }
            return false;
        }

        static readonly int[] numpad = { 0x67, 0x68, 0x69, 0x6D, 0x64, 0x65, 0x66, 0x6B, 0x61, 0x62, 0x63, 0x60, 0x6E };   // from 7 to the dot
        static uint Code(int key) { return (uint)(key & 127) | (key > 127 ? 0xE000u : 0); }
        static bool IsDown(int key)
        {
            if (key == 0) return false;
            int v = key >= 71 && key <= 83 ? numpad[key - 71] : (int)MapVirtualKeyW(Code(key), 3);
            return v != 0 && GetAsyncKeyState(v) < 0;
        }

        static readonly Dictionary<int, string> names = new Dictionary<int, string> {
            { 200, "\u2191" }, { 208, "\u2193" }, { 203, "\u2190" }, { 205, "\u2192" }, { 57, "Space" }, { 42, "Shift" }, { 54, "Right Shift" }, { 29, "Ctrl" }, { 157, "Right Ctrl" }, { 56, "Alt" }, { 184, "Right Alt" },
            { 28, "Enter" }, { 156, "Num Enter" }, { 14, "Back" }, { 15, "Tab" }, { 1, "Esc" }, { 58, "Caps" }, { 55, "Num *" }, { 181, "Num /" }, { 74, "Num -" }, { 78, "Num +" }, { 83, "Num ." }, { 82, "Num 0" },
            { 71, "Num 7" }, { 72, "Num 8" }, { 73, "Num 9" }, { 75, "Num 4" }, { 76, "Num 5" }, { 77, "Num 6" }, { 79, "Num 1" }, { 80, "Num 2" }, { 81, "Num 3" },
            { 210, "Ins" }, { 211, "Del" }, { 199, "Home" }, { 207, "End" }, { 201, "PgUp" }, { 209, "PgDn" } };

        // What's printed on it, on this person's keyboard
        public static string Name(int key)
        {
            string n; if (names.TryGetValue(key, out n)) return n;
            uint c = MapVirtualKeyW(MapVirtualKeyW(Code(key), 3), 2) & 0xFFFF;
            if (c > 32) n = ((char)c).ToString().ToUpper();
            else { var b = new StringBuilder(32); n = GetKeyNameTextW((key & 127) << 16 | (key > 127 ? 1 << 24 : 0), b, b.Capacity) > 0 ? b.ToString() : "?"; }
            return names[key] = n;
        }
    }

    static class KeyLayout
    {
        public const float Cap = 46;

        // The four directions go together like arrow keys, with the buttons in a square next to them.
        public static Dictionary<int, RectangleF> Of(KeyDisplaySettings c)
        {
            var all = new Dictionary<int, RectangleF>(); float left = 0, step = Cap + 3 + c.Spacing * 0.2f, apart = 8 + c.Spacing * 0.5f;
            for (int p = 0; p < 2; p++)
            {
                if (c.Players != 2 && c.Players != p) continue;
                var keys = c.Keys[p]; var on = new List<int>();
                for (int i = 0; i < KeyDisplaySettings.Count; i++) if (c.Has(i) && keys[i] != 0 && !on.Any(o => keys[o] == keys[i])) on.Add(i);
                var groups = new List<Dictionary<int, PointF>> {
                    on.Where(i => i < 4).ToDictionary(i => i, i => Cross(i)), on.Where(i => i >= 4).ToDictionary(i => i, i => Square(i)) };
                int rows = groups.Where(g => g.Count > 0).Select(g => (int)Math.Round(g.Values.Max(v => v.Y) - g.Values.Min(v => v.Y))).DefaultIfEmpty(0).Max();
                foreach (var g in groups.Where(x => x.Count > 0))
                {
                    float x0 = g.Values.Min(v => v.X), y0 = g.Values.Max(v => v.Y);
                    foreach (var k in g) all[p * KeyDisplaySettings.Count + k.Key] = new RectangleF(left + (k.Value.X - x0) * step, (rows + k.Value.Y - y0) * step, Cap, Cap);
                    left += (g.Values.Max(v => v.X) - x0) * step + Cap + apart;
                }
                left += apart;
            }
            if (!c.Arrange) foreach (var k in c.Places[c.Players]) if (all.ContainsKey(k.Key)) all[k.Key] = new RectangleF(k.Value.X, k.Value.Y, Cap, Cap);
            return all;
        }

        static PointF Cross(int i) { return i == 0 ? new PointF(0, 1) : i == 1 ? new PointF(2, 1) : i == 2 ? new PointF(1, 0) : new PointF(1, 1); }

        // Tag and special above attack and jump, and L1 and R1 above those
        static PointF Square(int i) { return i == 4 ? new PointF(0, 1) : i == 5 ? new PointF(1, 1) : i == 7 ? new PointF(0, 2) : i == 6 ? new PointF(1, 2) : new PointF(i - 8, 0); }

        public static RectangleF Bounds(Dictionary<int, RectangleF> at)
        {
            var all = RectangleF.Empty;
            foreach (var r in at.Values) all = all.Width > 0 ? RectangleF.Union(all, r) : r;
            return all.Width > 0 ? RectangleF.Inflate(all, 5, 5) : new RectangleF(0, 0, 160, 56);
        }

        // From here on everything stays where it is now.
        public static void Keep(KeyDisplaySettings c)
        {
            var all = Of(c); c.Places[c.Players].Clear();
            foreach (var k in all) c.Places[c.Players][k.Key] = k.Value.Location;
            c.Arrange = false;
        }
    }

    // The picture, in the window and in the settings, where keys can be dragged around.
    class KeyView : Control
    {
        readonly KeyDisplaySettings c; readonly bool editing;
        readonly uint[] now = new uint[2], next = new uint[2];
        float k = 1, ox, oy; int over = -1, held = -1; PointF from; Point grab;
        public event Action Moved;
        public bool Dragging { get { return held >= 0; } }

        public KeyView(KeyDisplaySettings settings, bool edit) { c = settings; editing = edit; DoubleBuffered = true; ResizeRedraw = true; }

        // True if the game has other keys than before.
        public bool Look()
        {
            bool other = Keyboard.Read(c, next);
            if (other || now[0] != next[0] || now[1] != next[1]) { now[0] = next[0]; now[1] = next[1]; Invalidate(); }
            return other;
        }

        protected override void OnPaintBackground(PaintEventArgs e) { e.Graphics.Clear(c.Back); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; var at = KeyLayout.Of(c);
            bool light = c.Back.GetBrightness() > 0.6f; Color line = light ? Color.FromArgb(50, 50, 50) : Color.FromArgb(214, 214, 214), lit = c.Pressed.Shown;
            g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            if (at.Count == 0) { TextRenderer.DrawText(g, "Nothing picked", Font, ClientRectangle, line); return; }
            if (held < 0)                                        // stays put while something is dragged
            {
                var b = KeyLayout.Bounds(at); float m = editing ? 0.9f : 1;
                k = Math.Min(Width * m / b.Width, Height * m / b.Height); if (editing) k = Math.Min(k, Font.Height / 11f);
                ox = (Width - b.Width * k) / 2 - b.X * k; oy = (Height - b.Height * k) / 2 - b.Y * k;
            }
            g.TranslateTransform(ox, oy); g.ScaleTransform(k, k);
            foreach (var one in at)
            {
                int p = one.Key / KeyDisplaySettings.Count, i = one.Key % KeyDisplaySettings.Count; bool on = (now[p] >> i & 1) != 0; var r = one.Value;
                using (var s = Round(RectangleF.Inflate(r, -1.5f, -1.5f), 8))
                {
                    if (on) using (var b = new SolidBrush(lit)) g.FillPath(b, s);
                    using (var n = new Pen(on ? lit : line, 3)) g.DrawPath(n, s);
                }
                var ink = on ? (lit.GetBrightness() > 0.45f ? Color.Black : Color.White) : line;
                string key = Keyboard.Name(c.Keys[p][i]), act = KeyDisplaySettings.Actions[i];
                var inside = RectangleF.Inflate(r, -5, -5);
                if (c.Label == 2) { Put(g, key, ink, new RectangleF(inside.X, inside.Y - 1, inside.Width, 22), 19); Put(g, act, ink, new RectangleF(inside.X, inside.Bottom - 14, inside.Width, 14), 11); }
                else Put(g, c.Label == 0 ? key : act, ink, inside, c.Label == 0 ? 22 : 12);   // the actions all at one size
                if (editing && one.Key == (held >= 0 ? held : over)) using (var n = new Pen(Color.FromArgb(120, 160, 255), 1 / k) { DashStyle = DashStyle.Dash }) g.DrawRectangle(n, r.X - 3, r.Y - 3, r.Width + 6, r.Height + 6);
            }
        }

        static GraphicsPath Round(RectangleF r, float c)
        {
            var s = new GraphicsPath(); c *= 2;
            s.AddArc(r.X, r.Y, c, c, 180, 90); s.AddArc(r.Right - c, r.Y, c, c, 270, 90); s.AddArc(r.Right - c, r.Bottom - c, c, c, 0, 90); s.AddArc(r.X, r.Bottom - c, c, c, 90, 90); s.CloseFigure();
            return s;
        }

        // In the middle, made smaller if it doesn't fit. Two words go under each other when there's room.
        static void Put(Graphics g, string t, Color c, RectangleF r, float size)
        {
            if (r.Height > 30) t = t.Replace(' ', '\n');
            using (var f = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoClip | StringFormatFlags.NoWrap })
            {
                SizeF z; using (var n = new Font("Segoe UI", size, FontStyle.Bold, GraphicsUnit.Pixel)) z = g.MeasureString(t, n, new PointF(0, 0), f);
                size *= Math.Min(1, Math.Min(r.Width / z.Width, (r.Height + 4) / z.Height));
                using (var n = new Font("Segoe UI", Math.Max(5, size), FontStyle.Bold, GraphicsUnit.Pixel)) using (var b = new SolidBrush(c)) g.DrawString(t, n, b, new RectangleF(r.X - 20, r.Y - 10, r.Width + 40, r.Height + 20), f);
            }
        }

        int Hit(Point p)
        {
            if (editing) foreach (var one in KeyLayout.Of(c).Reverse()) if (one.Value.Contains((p.X - ox) / k, (p.Y - oy) / k)) return one.Key;
            return -1;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            int hit = e.Button == MouseButtons.Left ? Hit(e.Location) : -1;
            if (hit < 0) return;
            held = hit; grab = e.Location; from = KeyLayout.Of(c)[hit].Location;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (held < 0)
            {
                int hit = Hit(e.Location);
                if (hit != over) { over = hit; Cursor = hit < 0 ? Cursors.Default : Cursors.SizeAll; Invalidate(); }
                return;
            }
            if (c.Arrange && Math.Abs(e.X - grab.X) + Math.Abs(e.Y - grab.Y) < 4) return;   // a click isn't a drag
            if (c.Arrange) KeyLayout.Keep(c);
            float x = from.X + (Math.Max(0, Math.Min(Width, e.X)) - grab.X) / k, y = from.Y + (Math.Max(0, Math.Min(Height, e.Y)) - grab.Y) / k, near = 5 / k;
            foreach (var o in KeyLayout.Of(c))                   // lines up with the others when it's close
                if (o.Key != held) { if (Math.Abs(o.Value.X - x) < near) x = o.Value.X; if (Math.Abs(o.Value.Y - y) < near) y = o.Value.Y; }
            c.Places[c.Players][held] = new PointF((float)Math.Round(x, 1), (float)Math.Round(y, 1));
            Invalidate();
            if (Moved != null) Moved();
        }

        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (held < 0) return; held = -1; Invalidate(); if (Moved != null) Moved(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (over >= 0) { over = -1; Invalidate(); } }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x84 && !editing) { m.Result = (IntPtr)(-1); return; }   // WM_NCHITTEST: HTTRANSPARENT, the window is moved and resized through it
            base.WndProc(ref m);
        }
    }

    // Nothing but the picture. Drag it anywhere, resize it at the edges, right-click for more.
    class KeyWindow : Form
    {
        readonly KeyDisplaySettings c; readonly KeyView view;
        readonly Timer timer = new Timer { Interval = 10 };
        SizeF was;
        protected override bool ShowWithoutActivation { get { return true; } }

        public KeyWindow(KeyDisplay owner, Icon icon)
        {
            c = owner.Settings;
            Text = "Keyboard Display"; Icon = icon; FormBorderStyle = FormBorderStyle.None; MaximizeBox = false; StartPosition = FormStartPosition.Manual; MinimumSize = new Size(40, 20);
            view = new KeyView(c, false) { Dock = DockStyle.Fill }; Controls.Add(view);
            var a = Screen.PrimaryScreen.WorkingArea; was = KeyLayout.Bounds(KeyLayout.Of(c)).Size;
            if (c.Window.Width > 0) Bounds = c.Window;
            else { Size = new Size((int)(was.Width * 1.4f), (int)(was.Height * 1.4f)); Location = new Point(a.X + (a.Width - Width) / 2, a.Y + a.Height / 5); }
            if (!Screen.AllScreens.Any(x => x.WorkingArea.IntersectsWith(Bounds))) Location = a.Location;   // that screen is gone
            Apply();

            var menu = new ContextMenuStrip(); menu.Items.Add("-");
            menu.Opening += (o, e) =>
            {
                menu.Items.Clear();
                Action<string, bool, Action> add = (t, on, pick) => menu.Items.Add(new ToolStripMenuItem(t, null, (x, y) => { pick(); owner.Changed(); }) { Checked = on });
                for (int i = 0; i < 3; i++) { int n = i; add(InputPanel.PlayerNames[i], c.Players == i, () => c.Players = n); }
                menu.Items.Add("-");
                for (int i = 0; i < 3; i++) { int n = i; add(KeyDisplaySettings.Shows[i], c.Show == i, () => c.Show = n); }
                menu.Items.Add("-");
                menu.Items.Add("Keyboard display settings...", null, (x, y) => owner.OpenSettings());
                menu.Items.Add("Close", null, (x, y) => Close());
                e.Cancel = false;
            };
            ContextMenuStrip = menu;
            MouseDown += (o, e) => { if (e.Button == MouseButtons.Left) { ReleaseCapture(); SendMessageW(Handle, 0xA1, (IntPtr)2, IntPtr.Zero); } };   // as if its title bar was grabbed
            timer.Tick += (o, e) => { if (view.Look()) owner.Changed(); };
            timer.Start();
            FormClosing += (o, e) => { if (WindowState == FormWindowState.Normal) c.Window = Bounds; };
            FormClosed += (o, e) => timer.Dispose();
        }

        // When the layout changes, the keys keep their size and the window changes.
        public void Apply()
        {
            TopMost = c.OnTop; BackColor = c.Back;
            var z = KeyLayout.Bounds(KeyLayout.Of(c)).Size;
            if (Math.Abs(z.Width - was.Width) + Math.Abs(z.Height - was.Height) > 0.5f)
            {
                float k = Math.Min(ClientSize.Width / was.Width, ClientSize.Height / was.Height);
                was = z; Size = new Size((int)Math.Round(z.Width * k), (int)Math.Round(z.Height * k));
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

    class KeyOptions : Form
    {
        readonly KeyDisplaySettings c; readonly KeyView view;
        readonly ComboBox players = Drop(InputPanel.PlayerNames), show = Drop(KeyDisplaySettings.Shows), label = Drop(KeyDisplaySettings.Labels), color = Drop(TextColor.Names);
        readonly CheckBox[] boxes = new CheckBox[KeyDisplaySettings.Count];
        readonly CheckBox arrange = new CheckBox { Text = "Arrange automatically", AutoSize = true }, top = new CheckBox { Text = "Always on top", AutoSize = true };
        readonly TrackBar spacing = new TrackBar { Minimum = 0, Maximum = 100, TickStyle = TickStyle.None, AutoSize = false, LargeChange = 10 };
        readonly Label spacingText = new Label { Text = "Spacing", AutoSize = true };
        readonly Button custom, back;
        readonly Timer timer = new Timer { Interval = 15 }, saveSoon = new Timer { Interval = 300 };
        bool filling;

        static ComboBox Drop(string[] items) { var b = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }; b.Items.AddRange(items); return b; }

        public KeyOptions(KeyDisplay owner, Icon icon, Font font)
        {
            c = owner.Settings; Font = font; Icon = icon; int u = font.Height;
            Text = "Keyboard Display Settings"; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false; BackColor = SystemColors.Window; ForeColor = SystemColors.WindowText; StartPosition = FormStartPosition.Manual;
            var bold = new Font(font, FontStyle.Bold);
            Func<string, int, Button> button = (t, w) => { var b = new Button { Text = t, Size = new Size(u * w, u * 2 - 3), FlatStyle = FlatStyle.Flat, BackColor = SystemColors.Window, Margin = Padding.Empty }; b.FlatAppearance.BorderColor = SystemColors.ControlDark; return b; };
            Func<int, Control[], FlowLayoutPanel> line = (below, all) => { var f = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, below) }; f.Controls.AddRange(all); return f; };

            view = new KeyView(c, true) { Size = new Size(u * 40, u * 12), Margin = new Padding(0, 0, 0, u / 2) };
            arrange.Margin = new Padding(0, 4, u, 0); spacingText.Margin = new Padding(0, 5, 0, 0); spacing.Size = new Size(u * 11, u * 2); spacing.Margin = Padding.Empty;
            var page = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Location = new Point(u, u) };
            page.Controls.Add(view); page.Controls.Add(line(u / 4, new Control[] { arrange, spacingText, spacing }));
            page.Controls.Add(new Label { Text = "Drag any key in the picture to put it where you want.", AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(0, 0, 0, u) });

            var left = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Margin = new Padding(0, 0, u * 2, 0) };
            Action<Control> wide = x => { left.Controls.Add(x); left.SetColumnSpan(x, 2); };
            players.Width = show.Width = u * 10; players.Margin = new Padding(0, 0, u / 2, 0); show.Margin = Padding.Empty;
            wide(new Label { Text = "Show", AutoSize = true, Font = bold, Margin = new Padding(0, 0, 0, u / 3) });
            wide(line(u / 2, new Control[] { players, show }));
            for (int i = 0; i < boxes.Length; i++)
            {
                int n = i; boxes[i] = new CheckBox { Text = KeyDisplaySettings.Actions[i], AutoSize = true, Margin = new Padding(0, 0, u, 2) };
                boxes[i].CheckedChanged += (a, b) => { if (filling) return; c.Shown[n] = boxes[n].Checked; owner.Changed(); };
                left.Controls.Add(boxes[i], i / 5, 2 + i % 5);
            }
            var right = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Margin = Padding.Empty };
            right.Controls.Add(new Label { Text = "Look", AutoSize = true, Font = bold, Margin = new Padding(0, 0, 0, u / 3) });
            label.Width = u * 9; label.Margin = new Padding(0, 0, 0, 4); color.Width = u * 11; color.Margin = new Padding(0, 2, u / 2, 4); custom = button("Choose...", 6); custom.UseVisualStyleBackColor = false; back = button("Background color...", 12);
            right.Controls.Add(line(u / 2, new Control[] { new Label { Text = "Text", AutoSize = true, Margin = new Padding(0, 4, u / 2, 0) }, label }));
            right.Controls.Add(new Label { Text = "Pressed keys", AutoSize = true, Margin = new Padding(0, 0, 0, 1) });
            right.Controls.Add(line(u / 2, new Control[] { color, custom }));
            top.Margin = new Padding(0, 0, 0, u / 2); right.Controls.Add(top); right.Controls.Add(back);
            var middle = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Margin = Padding.Empty };
            middle.Controls.Add(left, 0, 0); middle.Controls.Add(right, 1, 0); page.Controls.Add(middle);
            page.Controls.Add(new Label { Text = "The keys are the ones set in the game's Controller Options, and are picked up when the game runs.", AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(0, u, 0, 0) });
            var done = button("Done", 7); done.Font = bold; done.Anchor = AnchorStyles.Right; done.Margin = new Padding(0, u, 0, 0); page.Controls.Add(done);
            Controls.Add(page);
            Refill();
            ClientSize = new Size(page.PreferredSize.Width + u * 2, page.PreferredSize.Height + u * 2);

            EventHandler ch = (a, b) => { if (filling) return; c.Players = players.SelectedIndex; c.Show = show.SelectedIndex; c.Label = label.SelectedIndex; c.Pressed.Pick = color.SelectedIndex; c.OnTop = top.Checked; owner.Changed(); };
            foreach (var b in new[] { players, show, label, color }) b.SelectedIndexChanged += ch;
            top.CheckedChanged += ch;
            custom.Click += (a, b) => { var n = Pick(c.Pressed.Custom); if (n != null) { c.Pressed.Custom = n.Value; owner.Changed(); } };
            back.Click += (a, b) => { var n = Pick(c.Back); if (n != null) { c.Back = n.Value; owner.Changed(); } };
            arrange.CheckedChanged += (a, b) => { if (filling) return; if (!arrange.Checked && c.Places[c.Players].Count == 0) KeyLayout.Keep(c); c.Arrange = arrange.Checked; owner.Changed(); };
            spacing.ValueChanged += (a, b) => { if (filling) return; c.Spacing = spacing.Value; view.Invalidate(); Later(); };
            view.Moved += () => { if (arrange.Checked != c.Arrange) Refill(); Later(); };
            saveSoon.Tick += (a, b) => { if (view.Dragging) return; saveSoon.Stop(); owner.Changed(); };
            done.Click += (a, b) => Close();
            timer.Tick += (a, b) => { if (view.Look()) owner.Changed(); };
            timer.Start();
            FormClosed += (a, b) => { timer.Dispose(); if (saveSoon.Enabled) owner.Changed(); saveSoon.Dispose(); };
        }

        void Later() { saveSoon.Stop(); saveSoon.Start(); }
        Color? Pick(Color from) { using (var d = new ColorDialog { Color = from, FullOpen = true }) return d.ShowDialog(this) == DialogResult.OK ? d.Color : (Color?)null; }

        // Pressing keys is how it's tried out, so they don't change anything in here.
        protected override bool ProcessCmdKey(ref Message m, Keys k) { return k != Keys.Escape && !(ActiveControl is ComboBox && (k == Keys.Enter || k == Keys.Return)) ? true : base.ProcessCmdKey(ref m, k); }

        public void Refill()
        {
            filling = true;
            players.SelectedIndex = c.Players; show.SelectedIndex = c.Show; label.SelectedIndex = c.Label; color.SelectedIndex = c.Pressed.Pick; top.Checked = c.OnTop;
            custom.Visible = c.Pressed.Pick == 2; custom.BackColor = c.Pressed.Custom; custom.ForeColor = c.Pressed.Custom.GetBrightness() > 0.5f ? Color.Black : Color.White;
            for (int i = 0; i < boxes.Length; i++) { boxes[i].Enabled = c.Show == 2; boxes[i].Checked = c.Has(i); }
            arrange.Checked = c.Arrange; spacing.Value = c.Spacing; spacing.Enabled = spacingText.Enabled = c.Arrange;
            filling = false;
            view.Invalidate();
        }
    }

    // Keeps track of those two windows.
    class KeyDisplay
    {
        readonly Session s; readonly Func<Form> main; readonly Font font;
        KeyWindow window; KeyOptions options;
        public event Action Toggled;
        public KeyDisplay(Session session, Func<Form> launcher, Font f) { s = session; main = launcher; font = f; }
        public KeyDisplaySettings Settings { get { return s.Keys; } }
        public bool IsOut { get { return window != null; } }

        public void Toggle()
        {
            if (window != null) { window.Close(); return; }
            window = new KeyWindow(this, main().Icon);
            window.FormClosed += (o, e) => { window = null; Save(); if (Toggled != null) Toggled(); };
            window.Show();                                       // on its own, so it stays when the launcher is minimized
            if (Toggled != null) Toggled();
        }

        public void OpenSettings()
        {
            if (options != null) { options.Activate(); return; }
            options = new KeyOptions(this, main().Icon, font);
            options.FormClosed += (o, e) => options = null;
            var by = main(); if (by.WindowState == FormWindowState.Minimized && window != null) by = window;
            var r = by.Bounds; var a = Screen.FromControl(by).WorkingArea;
            options.Location = new Point(Math.Max(a.X, Math.Min(a.Right - options.Width, r.X + (r.Width - options.Width) / 2)), Math.Max(a.Y, Math.Min(a.Bottom - options.Height, r.Y + (r.Height - options.Height) / 2)));
            options.TopMost = Settings.OnTop;
            options.Show();
        }

        public void Changed()
        {
            if (window != null) window.Apply();
            if (options != null) { options.TopMost = Settings.OnTop; options.Refill(); }
            Save();
        }

        void Save() { try { s.Save(); } catch (System.IO.IOException) { } catch (UnauthorizedAccessException) { } }
        public void Close() { if (options != null) options.Close(); if (window != null) window.Close(); }
    }
}
