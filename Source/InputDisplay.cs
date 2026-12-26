// Input displays: a drawing of the controller that shows what is being pressed, in the Controller tab and in a window
// of its own for OBS. The shapes are drawn here, there are no picture files.
using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace LswLauncher
{
    [StructLayout(LayoutKind.Sequential)]
    public struct PadView { public int Here, Kind; public float Lx, Ly, Rx, Ry, Lt, Rt; public uint Buttons; }   // the same as in Core\LSWDisplay.dll

    // Reads controllers through Core\LSWDisplay.dll. The Controller tab's test and the input displays share one reader.
    static class Pads
    {
        [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern IntPtr LoadLibraryW(string path);
        [DllImport("LSWDisplay.dll", CharSet = CharSet.Ansi)]
        static extern int PadPreview(IntPtr self, int on, int stick, int dead, StringBuilder name, int size, float[] v, out uint buttons);
        [DllImport("LSWDisplay.dll")] static extern int PadViews(IntPtr self, [Out] PadView[] two);
        static IntPtr dll;
        static bool test, display, failed;

        static bool Ready(string appDir)
        {
            if (failed) return false;
            if (dll == IntPtr.Zero) dll = LoadLibraryW(Path.Combine(appDir, "Core", "LSWDisplay.dll"));
            return dll != IntPtr.Zero;
        }
        static bool Missing(Exception e) { return failed = e is DllNotFoundException || e is EntryPointNotFoundException || e is BadImageFormatException; }

        // What the game would get. Returns -1 if the DLL can't be used.
        public static int Test(string appDir, ControllerSettings c, StringBuilder name, float[] v, out uint buttons)
        {
            buttons = 0;
            if (!Ready(appDir)) return -1;
            try { int r = PadPreview(dll, 1, c.Stick, c.Deadzone, name, name.Capacity, v, out buttons); test = true; return r; }
            catch (Exception e) { if (!Missing(e)) throw; return -1; }
        }

        // What both players are really doing. While the game runs, this comes from the game.
        public static bool Views(string appDir, PadView[] two)
        {
            if (!Ready(appDir)) return false;
            try { if (PadViews(dll, two) == 1) display = true; else DisplayDone(); return true; }
            catch (Exception e) { if (!Missing(e)) throw; return false; }
        }

        // The GameCube adapter can only be open in one program, so the game needs the launcher to drop it.
        public static void TestDone() { if (test) { test = false; LetGo(); } }
        public static void DisplayDone() { if (display) { display = false; LetGo(); } }
        static void LetGo() { uint b; if (!test && !display) PadPreview(dll, 0, 0, 0, null, 0, null, out b); }
    }

    public class InputDisplaySettings
    {
        public int Style, Players;          // Style: 0 same as the controller, 1 GameCube, 2 Xbox, 3 PlayStation. Players: 0 one, 1 two, 2 both
        public bool All, OnTop;
        public Color Back = Color.Black;
        public Rectangle Window;

        public static InputDisplaySettings Load(IniSection s)
        {
            var r = new InputDisplaySettings { All = s.Get("AllButtons") == "1", OnTop = s.Get("AlwaysOnTop") == "1" };
            int n;
            if (int.TryParse(s.Get("Style"), out n) && n >= 0 && n <= 3) r.Style = n;
            if (int.TryParse(s.Get("Players"), out n) && n >= 0 && n <= 2) r.Players = n;
            if (int.TryParse(s.Get("Background"), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out n)) r.Back = Color.FromArgb(255, Color.FromArgb(n));
            var w = s.Get("Window").Split(','); int a, b, c, d;
            if (w.Length == 4 && int.TryParse(w[0], out a) && int.TryParse(w[1], out b) && int.TryParse(w[2], out c) && int.TryParse(w[3], out d) && c > 0 && d > 0 && c < 10000 && d < 10000)
                r.Window = new Rectangle(a, b, c, d);
            return r;
        }

        public void Save(IniSection s)
        {
            s.Set("Style", Style.ToString()); s.Set("Players", Players.ToString()); s.Set("AllButtons", All ? "1" : "0"); s.Set("AlwaysOnTop", OnTop ? "1" : "0");
            s.Set("Background", (Back.ToArgb() & 0xFFFFFF).ToString("X6"));
            if (Window.Width > 0) s.Set("Window", Window.X + "," + Window.Y + "," + Window.Width + "," + Window.Height);
        }

        public int Count { get { return Players == 2 ? 2 : 1; } }
        public float Aspect { get { return PadDrawing.Size(All).Width * Count / PadDrawing.Size(All).Height; } }
    }

    static class PadDrawing
    {
        const uint A = 1, B = 2, X = 4, Y = 8, LB = 16, RB = 32, Select = 64, Start = 128, LS = 256, RS = 512, LT = 1024, RT = 2048, Up = 1 << 16, Down = 1 << 17, Left = 1 << 18, Right = 1 << 19;
        static readonly Color Green = Color.FromArgb(40, 200, 64), Red = Color.FromArgb(232, 48, 56), Blue = Color.FromArgb(64, 140, 255), Yellow = Color.FromArgb(255, 200, 30), Pink = Color.FromArgb(240, 120, 200);

        public static SizeF Size(bool all) { return all ? new SizeF(380, 190) : new SizeF(336, 116); }

        public static void Draw(Graphics g, RectangleF where, InputDisplaySettings c, PadView[] two)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            var size = Size(c.All);
            float k = Math.Min(where.Width / (size.Width * c.Count), where.Height / size.Height);
            if (k <= 0) return;
            float left = where.X + (where.Width - size.Width * c.Count * k) / 2, top = where.Y + (where.Height - size.Height * k) / 2;
            for (int i = 0; i < c.Count; i++)
            {
                var p = two[c.Players == 1 ? 1 : i];
                var old = g.Save();
                g.TranslateTransform(left + i * size.Width * k + 7 * k, top); g.ScaleTransform(k, k);
                new Pad(g, p, c.Back.GetBrightness() > 0.6f ? Color.FromArgb(50, 50, 50) : Color.FromArgb(214, 214, 214), c.Back).Draw(c.Style == 0 ? new[] { 2, 3, 1 }[Math.Max(0, Math.Min(2, p.Kind))] : c.Style, c.All);
                g.Restore(old);
            }
        }

        class Pad
        {
            readonly Graphics g; readonly PadView p; readonly Color line, back;
            public Pad(Graphics g, PadView p, Color line, Color back) { this.g = g; this.p = p; this.line = line; this.back = back; }
            bool On(uint b) { return (p.Buttons & b) != 0; }

            public void Draw(int style, bool all)
            {
                float y = all ? 130 : 58;                       // height of the middle of the main row
                if (style == 1) GameCube(y, all); else Modern(style == 2, y, all);
            }

            // ---- parts
            void Shape(GraphicsPath s, Color c, bool on)
            {
                if (on) using (var b = new SolidBrush(c)) g.FillPath(b, s);
                using (var n = new Pen(c, 5) { LineJoin = LineJoin.Round }) g.DrawPath(n, s);
                s.Dispose();
            }
            static GraphicsPath Circle(float x, float y, float r) { var s = new GraphicsPath(); s.AddEllipse(x - r, y - r, r * 2, r * 2); return s; }
            void Button(float x, float y, float r, Color c, uint b) { Shape(Circle(x, y, r), c, On(b)); }

            void Stick(float x, float y, float r, bool octagon, float dx, float dy, uint click)
            {
                var gate = new GraphicsPath();
                if (octagon) { var v = new PointF[8]; for (int i = 0; i < 8; i++) v[i] = new PointF(x + r * (float)Math.Cos(i * Math.PI / 4), y + r * (float)Math.Sin(i * Math.PI / 4)); gate.AddPolygon(v); }
                else gate.AddEllipse(x - r, y - r, r * 2, r * 2);
                Shape(gate, line, false);
                Knob(x, y, r * 0.55f, r * 0.45f, dx, dy, line, On(click));
            }

            // Moves by "reach" at most, so it always stays inside its gate.
            void Knob(float x, float y, float r, float reach, float dx, float dy, Color c, bool on)
            {
                float far = (float)Math.Sqrt(dx * dx + dy * dy);
                if (far > 1) { dx /= far; dy /= far; }
                Shape(Circle(x + dx * reach, y + dy * reach, r - 2), c, on || far > 0.15f);
            }

            // A curved bean around a point, from one angle to another.
            void Bean(float x, float y, float r, float half, float from, float sweep, uint b)
            {
                var s = new GraphicsPath();
                float o = r + half, i = r - half, end = from + sweep;
                Func<float, PointF> at = d => new PointF(x + r * (float)Math.Cos(d * Math.PI / 180), y + r * (float)Math.Sin(d * Math.PI / 180));
                s.AddArc(x - o, y - o, o * 2, o * 2, from, sweep);
                var e = at(end); s.AddArc(e.X - half, e.Y - half, half * 2, half * 2, end, 180);
                s.AddArc(x - i, y - i, i * 2, i * 2, end, -sweep);
                e = at(from); s.AddArc(e.X - half, e.Y - half, half * 2, half * 2, from + 180, 180);
                s.CloseFigure();
                Shape(s, line, On(b));
            }

            static GraphicsPath Pill(float x, float y, float w, float h)
            {
                var s = new GraphicsPath();
                s.AddArc(x, y, h, h, 90, 180); s.AddArc(x + w - h, y, h, h, 270, 180); s.CloseFigure();
                return s;
            }

            // Fills up as the trigger is pulled, from its outer end.
            void Trigger(float x, float y, float w, float h, float amount, bool full, bool fromRight)
            {
                if (full) amount = Math.Max(amount, 0.98f);
                if (amount > 0.02f) using (var s = Pill(x, y, w, h)) using (var b = new SolidBrush(line))
                {
                    var old = g.Save(); float f = w * Math.Min(1, amount);
                    g.SetClip(s, CombineMode.Intersect); g.FillRectangle(b, fromRight ? x + w - f : x, y - 1, f, h + 2);
                    g.Restore(old);
                }
                Shape(Pill(x, y, w, h), line, false);
            }

            void Dpad(float x, float y, float r)
            {
                float t = r * 0.36f;
                if (On(Up | Down | Left | Right)) using (var b = new SolidBrush(line)) g.FillRectangle(b, x - t, y - t, t * 2, t * 2);
                foreach (var d in new[] { new { b = Up, x = 0, y = -1 }, new { b = Down, x = 0, y = 1 }, new { b = Left, x = -1, y = 0 }, new { b = Right, x = 1, y = 0 } })
                    if (On(d.b)) using (var b = new SolidBrush(line))
                        g.FillRectangle(b, d.x == 0 ? x - t : d.x < 0 ? x - r : x + t * 0.5f, d.y == 0 ? y - t : d.y < 0 ? y - r : y + t * 0.5f, d.x == 0 ? t * 2 : r - t * 0.5f, d.y == 0 ? t * 2 : r - t * 0.5f);
                var s = new GraphicsPath();
                s.AddPolygon(new[] { new PointF(x - t, y - r), new PointF(x + t, y - r), new PointF(x + t, y - t), new PointF(x + r, y - t), new PointF(x + r, y + t), new PointF(x + t, y + t),
                    new PointF(x + t, y + r), new PointF(x - t, y + r), new PointF(x - t, y + t), new PointF(x - r, y + t), new PointF(x - r, y - t), new PointF(x - t, y - t) });
                Shape(s, line, false);
            }

            // ---- controllers
            void GameCube(float y, bool all)
            {
                float right = all ? 304 : 250;
                Stick(54, y, 48, true, p.Lx, p.Ly, 0);
                Knob(all ? 200 : 142, all ? y + 22 : y, 14, 14, p.Rx, p.Ry, all ? Yellow : line, false);
                Button(right, y + 4, 28, Green, A);
                Button(right - 54, y + 28, 15, Red, X);          // B is on the left, X on the right
                Bean(right, y + 4, 48, 10, -128, 62, Y);
                Bean(right, y + 4, 48, 10, -32, 58, B);
                if (!all) return;
                Trigger(10, 8, 88, 22, p.Lt, On(LT), false);
                Trigger(262, 8, 88, 22, p.Rt, On(RT), true);
                Shape(Pill(278, 40, 72, 14), Blue, On(RB));      // Z
                Dpad(136, y + 22, 24);
                Button(166, y - 36, 9, line, Start);
            }

            void Modern(bool xbox, float y, bool all)
            {
                float right = all ? 304 : 266;
                Stick(all ? 52 : 50, y, 44, false, p.Lx, p.Ly, LS);
                Stick(all ? 206 : 156, all ? y + 10 : y, all ? 36 : 44, false, p.Rx, p.Ry, RS);
                Face(right, y + 33, xbox ? Green : Blue, A, xbox ? "A" : "x");
                Face(right + 33, y, Red, B, xbox ? "B" : "o");
                Face(right - 33, y, xbox ? Blue : Pink, X, xbox ? "X" : "s");
                Face(right, y - 33, xbox ? Yellow : Green, Y, xbox ? "Y" : "t");
                if (!all) return;
                Trigger(8, 6, 88, 20, p.Lt, On(LT), false);
                Trigger(260, 6, 88, 20, p.Rt, On(RT), true);
                Shape(Pill(8, 36, 88, 14), line, On(LB));
                Shape(Pill(260, 36, 88, 14), line, On(RB));
                Dpad(132, y + 10, 25);
                Shape(Pill(140, y - 56, 24, 12), line, On(Select));
                Shape(Pill(186, y - 56, 24, 12), line, On(Start));
            }

            void Face(float x, float y, Color c, uint b, string mark)
            {
                Button(x, y, 17, c, b);
                var ink = On(b) ? (back.GetBrightness() > 0.6f ? Color.White : Color.Black) : c;
                float r = 6.5f;
                using (var n = new Pen(ink, 3) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    switch (mark)
                    {
                        case "x": g.DrawLine(n, x - r, y - r, x + r, y + r); g.DrawLine(n, x - r, y + r, x + r, y - r); break;
                        case "o": g.DrawEllipse(n, x - r - 1, y - r - 1, r * 2 + 2, r * 2 + 2); break;
                        case "s": g.DrawRectangle(n, x - r, y - r, r * 2, r * 2); break;
                        case "t": g.DrawPolygon(n, new[] { new PointF(x, y - r - 2), new PointF(x + r + 1.5f, y + r - 1.5f), new PointF(x - r - 1.5f, y + r - 1.5f) }); break;
                        default:
                            using (var letter = new GraphicsPath()) using (var fill = new SolidBrush(ink))
                            {
                                letter.AddString(mark, FontFamily.GenericSansSerif, (int)FontStyle.Bold, 21, PointF.Empty, StringFormat.GenericTypographic);
                                var box = letter.GetBounds();
                                using (var m = new Matrix()) { m.Translate(x - box.X - box.Width / 2, y - box.Y - box.Height / 2); letter.Transform(m); }
                                g.FillPath(fill, letter);
                            }
                            break;
                    }
            }
        }
    }

    // The picture itself, used in the tab and in the window.
    class InputView : Control
    {
        readonly InputDisplaySettings c;
        readonly PadView[] now = new PadView[2], next = new PadView[2];
        public InputView(InputDisplaySettings settings) { c = settings; DoubleBuffered = true; ResizeRedraw = true; }

        public void Update(string appDir)
        {
            if (!Pads.Views(appDir, next)) return;
            bool same = true;
            for (int i = 0; i < 2; i++)
            {
                if (next[i].Here == 0) next[i].Kind = now[i].Kind;   // keeps its look when unplugged
                same &= next[i].Equals(now[i]); now[i] = next[i];
            }
            if (!same) Invalidate();
        }

        protected override void OnPaintBackground(PaintEventArgs e) { e.Graphics.Clear(c.Back); }
        protected override void OnPaint(PaintEventArgs e)
        {
            float m = Math.Max(3, Math.Min(Width, Height) * 0.04f);
            PadDrawing.Draw(e.Graphics, new RectangleF(m, m, Width - m * 2, Height - m * 2), c, now);
        }

        // In the window, the mouse goes to the window, which is moved and resized by it.
        public bool PassMouse;
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x84 && PassMouse) { m.Result = (IntPtr)(-1); return; }   // WM_NCHITTEST: HTTRANSPARENT
            base.WndProc(ref m);
        }
    }

    // Nothing but the picture, so OBS can capture it as it is. Drag it anywhere, resize it at the edges, right-click for more.
    class InputWindow : Form
    {
        readonly Session s;
        readonly InputDisplaySettings c;
        readonly InputView view;
        readonly Timer timer = new Timer { Interval = 10 };
        public event Action Changed;                             // something was picked in the menu

        public InputWindow(Session session, Icon icon)
        {
            s = session; c = s.Input;
            Text = "Input Display"; Icon = icon;
            FormBorderStyle = FormBorderStyle.None; MaximizeBox = false;
            StartPosition = FormStartPosition.Manual;
            MinimumSize = new Size(80, 30);
            view = new InputView(c) { Dock = DockStyle.Fill, PassMouse = true };
            Controls.Add(view);
            if (c.Window.Width > 0) Bounds = c.Window;
            else { Size = new Size((int)(160 * c.Aspect), 160); var a = Screen.PrimaryScreen.WorkingArea; Location = new Point(a.X + (a.Width - Width) / 2, a.Y + a.Height / 6); }
            if (!Array.Exists(Screen.AllScreens, x => x.WorkingArea.IntersectsWith(Bounds))) Location = Screen.PrimaryScreen.WorkingArea.Location;   // that screen is gone
            Apply(false);

            var menu = new ContextMenuStrip();
            menu.Opening += (o, e) => { Fill(menu); e.Cancel = false; };
            menu.Items.Add("-");
            ContextMenuStrip = menu;
            MouseDown += (o, e) => { if (e.Button == MouseButtons.Left) { ReleaseCapture(); SendMessageW(Handle, 0xA1, (IntPtr)2, IntPtr.Zero); } };   // as if its title bar was grabbed
            timer.Tick += (o, e) => view.Update(s.AppDir);
            timer.Start();
            FormClosing += (o, e) => { if (WindowState == FormWindowState.Normal) c.Window = Bounds; };
            FormClosed += (o, e) => { timer.Dispose(); Pads.DisplayDone(); };
        }

        // Settings changed. When the number of players or buttons did, the window keeps its height and gets as wide as it needs.
        public void Apply(bool fit)
        {
            TopMost = c.OnTop; BackColor = c.Back;
            if (fit) Width = (int)(Height * c.Aspect);
            view.Invalidate();
        }

        void Fill(ContextMenuStrip menu)
        {
            menu.Items.Clear();
            Action<string, bool, Action> add = (text, on, pick) => { var i = new ToolStripMenuItem(text) { Checked = on }; i.Click += (o, e) => { pick(); if (Changed != null) Changed(); }; menu.Items.Add(i); };
            for (int n = 0; n < InputPanel.Styles.Length; n++) { int k = n; add(InputPanel.Styles[n], c.Style == n, () => { c.Style = k; Apply(false); }); }
            menu.Items.Add("-");
            for (int n = 0; n < InputPanel.PlayerNames.Length; n++) { int k = n; add(InputPanel.PlayerNames[n], c.Players == n, () => { c.Players = k; Apply(true); }); }
            menu.Items.Add("-");
            add("Show every button", c.All, () => { c.All = !c.All; Apply(true); });
            add("Always on top", c.OnTop, () => { c.OnTop = !c.OnTop; Apply(false); });
            add("Background color...", false, () => { InputPanel.PickColor(this, c); Apply(false); });
            menu.Items.Add("-");
            menu.Items.Add("Close", null, (o, e) => Close());
        }

        [DllImport("user32")] static extern bool ReleaseCapture();
        [DllImport("user32")] static extern IntPtr SendMessageW(IntPtr h, int m, IntPtr w, IntPtr l);

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg == 0x84)                                   // WM_NCHITTEST: the edges resize
            {
                int v = m.LParam.ToInt32(), edge = Math.Max(6, Font.Height / 2);
                var p = PointToClient(new Point((short)(v & 0xFFFF), (short)(v >> 16)));
                int x = p.X < edge ? 0 : p.X >= ClientSize.Width - edge ? 2 : 1, y = p.Y < edge ? 0 : p.Y >= ClientSize.Height - edge ? 2 : 1;
                m.Result = (IntPtr)new[] { 13, 12, 14, 10, 1, 11, 16, 15, 17 }[y * 3 + x];
            }
        }
    }

    // The part of the Controller tab about input displays.
    class InputPanel : TableLayoutPanel
    {
        public static readonly string[] Styles = { "Same as your controller", "GameCube", "Xbox", "PlayStation" }, PlayerNames = { "Player 1", "Player 2", "Both players" };
        readonly Session s;
        readonly InputDisplaySettings c;
        readonly InputView view;
        readonly ComboBox style = new ComboBox(), players = new ComboBox();
        readonly CheckBox all = new CheckBox { Text = "Show every button", AutoSize = true }, top = new CheckBox { Text = "Always on top", AutoSize = true };
        readonly Button color = new Button { Text = "Background color..." }, pop = new Button { Text = "Pop out" };
        InputWindow window;
        bool filling;

        public bool IsOut { get { return window != null; } }

        public InputPanel(Session session, Font font)
        {
            s = session; c = s.Input; Font = font;
            int u = font.Height, w = u * 22;
            AutoSize = true; ColumnCount = 1; Margin = Padding.Empty;
            view = new InputView(c) { Size = new Size(w, u * 13 / 2), Margin = new Padding(0, 0, 0, u / 2) };
            Controls.Add(view);
            foreach (var b in new[] { style, players }) { b.DropDownStyle = ComboBoxStyle.DropDownList; b.Margin = new Padding(0, 0, u / 2, 0); }
            style.Width = u * 13; players.Width = w - style.Width - u / 2; players.Margin = Padding.Empty;
            style.Items.AddRange(Styles); players.Items.AddRange(PlayerNames);
            foreach (var b in new[] { color, pop }) { b.AutoSize = false; b.Size = new Size((w - u / 2) / 2, u * 2); b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderColor = SystemColors.ControlDark; b.BackColor = SystemColors.Window; b.Margin = Padding.Empty; }
            pop.Margin = new Padding(0, 0, u / 2, 0); pop.Font = new Font(font, FontStyle.Bold);
            all.Margin = new Padding(0, 0, u, 0); top.Margin = Padding.Empty;
            Line(u / 2, style, players); Line(u / 2, all, top); Line(u / 3, pop, color);
            Controls.Add(new Label { Text = "In OBS, add it with Window Capture. A Color Key filter there removes the background.",
                AutoSize = true, MaximumSize = new Size(w, 0), ForeColor = SystemColors.GrayText, UseMnemonic = false, Margin = Padding.Empty });

            Fill();
            style.SelectedIndexChanged += (o, e) => Store(false); players.SelectedIndexChanged += (o, e) => Store(true);
            all.CheckedChanged += (o, e) => Store(true); top.CheckedChanged += (o, e) => Store(false);
            color.Click += (o, e) => { PickColor(FindForm(), c); Saved(false); };
            pop.Click += (o, e) => { if (IsOut) window.Close(); else PopOut(); };
        }

        void Line(int below, params Control[] parts)
        {
            var f = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, below) };
            f.Controls.AddRange(parts); Controls.Add(f);
        }

        void Fill() { filling = true; style.SelectedIndex = c.Style; players.SelectedIndex = c.Players; all.Checked = c.All; top.Checked = c.OnTop; filling = false; }

        void Store(bool fit)
        {
            if (filling) return;
            c.Style = style.SelectedIndex; c.Players = players.SelectedIndex; c.All = all.Checked; c.OnTop = top.Checked;
            Saved(fit);
        }

        void Saved(bool fit) { Save(); view.Invalidate(); if (IsOut) window.Apply(fit); }
        void Save() { try { s.Save(); } catch (Exception e) { MessageBox.Show(FindForm(), e.Message, App.Name, MessageBoxButtons.OK, MessageBoxIcon.Error); } }

        void PopOut()
        {
            window = new InputWindow(s, FindForm().Icon);
            window.Changed += () => { Fill(); Save(); view.Invalidate(); };
            window.FormClosed += (o, e) => { window = null; if (!IsDisposed) pop.Text = "Pop out"; Save(); };
            window.Show();                                       // on its own, so it stays when the launcher is minimized
            pop.Text = "Close window";
        }

        public void CloseWindow() { if (IsOut) window.Close(); }
        public void Look() { view.Update(s.AppDir); }

        public static void PickColor(IWin32Window owner, InputDisplaySettings c)
        {
            using (var d = new ColorDialog { Color = c.Back, FullOpen = true, CustomColors = new[] { 0x000000, 0x00FF00, 0xFF00FF, 0xFFFFFF } })
                if (d.ShowDialog(owner) == DialogResult.OK) c.Back = d.Color;
        }
    }
}
