// Calibrates one controller's left stick. GameCube sticks: where it rests, and where it ends up in each of the eight notches.
// Round sticks: where it rests, and how far it goes in each direction. The result is used by Core\LSWDisplay.dll (pads.cpp).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace LswLauncher
{
    class CalibrateWindow : Form
    {
        static readonly string[] ways = { "up", "up and right", "right", "down and right", "down", "down and left", "left", "up and left" };
        readonly Session s; readonly int player;
        readonly Label text = new Label { AutoSize = false }, step = new Label { AutoSize = true };
        readonly Button again, save;
        readonly Picture view;
        readonly Timer timer = new Timer { Interval = 15 };
        readonly List<PointF> got = new List<PointF>();          // the middle first, then the notches from up, clockwise
        readonly Queue<KeyValuePair<int, PointF>> recent = new Queue<KeyValuePair<int, PointF>>();
        readonly ComboBox kind = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        readonly float[] far = new float[8];                     // round: the furthest in each direction
        readonly bool[] seen = new bool[24]; double turned, last = double.NaN;
        bool filling;
        bool Rounded { get { return kind.SelectedIndex == 1; } }
        int Steps { get { return Rounded ? 2 : 9; } }
        string key;
        public string Key { get { return key; } }
        public string Result { get { return Rounded ? Mil(got[0].X) + "," + Mil(got[0].Y) + "," + string.Join(",", far.Select(Mil).ToArray()) : string.Join(",", got.Select(p => Mil(p.X) + "," + Mil(p.Y)).ToArray()); } }
        static string Mil(float v) { return ((int)Math.Round(v * 1000)).ToString(); }

        public CalibrateWindow(Session session, int p, bool calibrated, Icon icon, Font font)
        {
            s = session; player = p; Font = font; Icon = icon; int u = font.Height;
            Text = "Calibrate Player " + (p + 1); FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent; BackColor = SystemColors.Window; ForeColor = SystemColors.WindowText;
            Func<string, int, int, Button> button = (t, x, w) => { var b = new Button { Text = t, Bounds = new Rectangle(x, u * 27, w, u * 2), FlatStyle = FlatStyle.Flat, BackColor = SystemColors.Window }; b.FlatAppearance.BorderColor = SystemColors.ControlDark; return b; };
            var ask = new Label { Text = "Stick", AutoSize = true, Location = new Point(u, u + 4) };
            kind.Items.AddRange(new[] { "GameCube (8 notches)", "Round (Xbox, PlayStation and others)" }); kind.Bounds = new Rectangle(u * 4, u, u * 21, u * 2); kind.SelectedIndex = 0;
            text.Font = new Font(font.FontFamily, font.Size * 1.2f, FontStyle.Bold); text.Bounds = new Rectangle(u, u * 3 + u / 2, u * 24, u * 3); text.TextAlign = ContentAlignment.MiddleCenter;
            view = new Picture(this) { Bounds = new Rectangle(u * 4, u * 7, u * 18, u * 18) };
            step.Location = new Point(u, u * 25 + u / 4); step.ForeColor = SystemColors.GrayText;
            var remove = button("Remove calibration", u, u * 10); remove.DialogResult = DialogResult.No; remove.Visible = calibrated;
            again = button("Start over", u * 12 + u / 2, u * 6); save = button("Save", u * 19, u * 6); save.Font = new Font(font, FontStyle.Bold); save.DialogResult = DialogResult.OK;
            Controls.AddRange(new Control[] { ask, kind, text, view, step, remove, again, save });
            ClientSize = new Size(u * 26, u * 30);
            kind.SelectedIndexChanged += (o, e) => { if (!filling) Restart(); };
            again.Click += (o, e) => Restart();
            timer.Tick += (o, e) => Look();
            timer.Start(); Tell();
            FormClosed += (o, e) => timer.Dispose();
        }

        void Restart() { got.Clear(); recent.Clear(); Array.Clear(far, 0, 8); Array.Clear(seen, 0, 24); turned = 0; last = double.NaN; Tell(); }

        void Tell()
        {
            int n = got.Count;
            text.Text = n == 0 ? "Let go of the stick." : n == Steps ? "Done. Try it out, then save." : Rounded ? "Push the stick all the way to the edge\r\nand slowly roll it around twice." : "Push the stick all the way " + ways[n - 1] + ",\r\ninto the notch, and hold it.";
            step.Text = n < Steps ? "Step " + (n + 1) + " of " + Steps : "";
            save.Enabled = n == Steps; view.Invalidate();
        }

        void Look()
        {
            var name = new StringBuilder(64); var v = new float[4]; uint b; string k; PointF at;
            Pads.Test(s.AppDir, s.Controller, player, name, v, out b);   // keeps the controllers being read
            if (!Pads.Raw(player, out k, out at)) { view.Now = null; view.Invalidate(); recent.Clear(); return; }
            if (key != k)                                        // the first time, or it's in another slot now
            {
                bool first = key == null; key = k; string t0 = name.ToString();
                if (first) { filling = true; kind.SelectedIndex = k.StartsWith("GC") || t0.Contains("GameCube") || t0.StartsWith("GC ") ? 0 : 1; filling = false; }
                Restart();
            }
            view.Now = at; view.Invalidate();
            int n = got.Count, t = Environment.TickCount; if (n == Steps) return;
            if (Rounded && n == 1) { Roll(at); return; }
            recent.Enqueue(new KeyValuePair<int, PointF>(t, at));
            while (t - recent.Peek().Key > 500) recent.Dequeue();
            if (recent.Count < 10 || t - recent.Peek().Key < 420) return;
            // Held still for half a second, and in the right place
            float x = recent.Average(p => p.Value.X), y = recent.Average(p => p.Value.Y);
            if (recent.Any(p => Math.Abs(p.Value.X - x) > 0.03f || Math.Abs(p.Value.Y - y) > 0.03f)) return;
            if (n == 0) { if (Math.Sqrt(x * x + y * y) > 0.3) return; }
            else
            {
                double dx = x - got[0].X, dy = y - got[0].Y, off = Math.Atan2(dx, -dy) * 180 / Math.PI - (n - 1) * 45;
                off -= Math.Round(off / 360) * 360;
                if (Math.Sqrt(dx * dx + dy * dy) < 0.45 || Math.Abs(off) > 16) return;
            }
            got.Add(new PointF(x, y)); recent.Clear(); Tell();
        }

        // The stick is going around the edge.
        void Roll(PointF at)
        {
            double x = at.X - got[0].X, y = at.Y - got[0].Y, r = Math.Sqrt(x * x + y * y), a = Math.Atan2(x, -y) * 180 / Math.PI;
            if (r < 0.5) { last = double.NaN; return; }
            if (a < 0) a += 360;
            int way = (int)Math.Round(a / 45) % 8; double off = a - Math.Round(a / 45) * 45;
            if (Math.Abs(off) < 14) far[way] = Math.Max(far[way], (float)r);
            seen[(int)(a / 15) % 24] = true;
            if (!double.IsNaN(last)) { double d = a - last; d -= Math.Round(d / 360) * 360; turned += d; }
            last = a;
            if (Math.Abs(turned) >= 710 && far.All(f => f > 0) && seen.All(q => q)) { got.Add(at); Tell(); }
        }

        class Picture : Control
        {
            readonly CalibrateWindow w; public PointF? Now;
            public Picture(CalibrateWindow window) { w = window; DoubleBuffered = true; }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
                float mid = Width / 2f, r = mid * 0.86f, d = Font.Height * 0.4f; int n = w.got.Count;
                Func<int, PointF> notch = i => new PointF(mid + r * (float)Math.Sin(i * Math.PI / 4), mid - r * (float)Math.Cos(i * Math.PI / 4));
                if (w.Rounded)
                {
                    using (var line = new Pen(SystemColors.ControlDark, 2)) g.DrawEllipse(line, mid - r, mid - r, r * 2, r * 2);
                    using (var line = new Pen(Tracking.Green, 6)) for (int i = 0; i < 24; i++) if (w.seen[i]) g.DrawArc(line, mid - r, mid - r, r * 2, r * 2, i * 15 - 90, 15);
                }
                else
                {
                    using (var line = new Pen(SystemColors.ControlDark, 2)) g.DrawPolygon(line, Enumerable.Range(0, 8).Select(notch).ToArray());
                    for (int i = 0; i < 8; i++)
                    {
                        var p = notch(i); bool done = i + 1 < n, next = i + 1 == n;
                        if (next) using (var line = new Pen(SystemColors.Highlight, 4) { EndCap = LineCap.ArrowAnchor }) g.DrawLine(line, mid, mid, mid + (p.X - mid) * 0.8f, mid + (p.Y - mid) * 0.8f);
                        using (var b = new SolidBrush(done ? Tracking.Green : next ? SystemColors.Highlight : SystemColors.ControlLight)) g.FillEllipse(b, p.X - d, p.Y - d, d * 2, d * 2);
                    }
                }
                if (Now == null) { TextRenderer.DrawText(g, "Press a button on player " + (w.player + 1) + "'s controller.", Font, ClientRectangle, SystemColors.GrayText); return; }
                float x = Now.Value.X, y = Now.Value.Y;
                if (n == w.Steps) { if (w.Rounded) FixRound(ref x, ref y); else Fix(ref x, ref y); }
                else if (!w.Rounded) { x *= 1.35f; y *= 1.35f; }   // a GameCube stick only goes about 70% of the way
                float far = (float)Math.Sqrt(x * x + y * y); if (far > 1) { x /= far; y /= far; }
                g.FillEllipse(SystemBrushes.ControlText, mid + x * r - d, mid + y * r - d, d * 2, d * 2);
            }

            // The same as PadWarpRound and PadWarp in pads.cpp
            void FixRound(ref float x, ref float y)
            {
                x -= w.got[0].X; y -= w.got[0].Y; double r = Math.Sqrt(x * x + y * y), at = Math.Atan2(x, -y) * 4 / Math.PI; if (r == 0) return;
                if (at < 0) at += 8;
                int i = (int)at % 8; r = Math.Max(r, w.far[i] + (w.far[(i + 1) % 8] - w.far[i]) * (at - Math.Floor(at)));
                x /= (float)r; y /= (float)r;
            }

            void Fix(ref float x, ref float y)
            {
                var v = w.got; x -= v[0].X; y -= v[0].Y; float most = -1e9f, ba = 0, bb = 0; int best = 0;
                for (int i = 0; i < 8; i++)
                {
                    float px = v[i + 1].X - v[0].X, py = v[i + 1].Y - v[0].Y, qx = v[(i + 1) % 8 + 1].X - v[0].X, qy = v[(i + 1) % 8 + 1].Y - v[0].Y, d = px * qy - py * qx, a = (x * qy - y * qx) / d, b = (px * y - py * x) / d;
                    if (Math.Min(a, b) > most) { most = Math.Min(a, b); best = i; ba = a; bb = b; }
                }
                x = ba * (float)Math.Sin(best * Math.PI / 4) + bb * (float)Math.Sin((best + 1) * Math.PI / 4); y = -ba * (float)Math.Cos(best * Math.PI / 4) - bb * (float)Math.Cos((best + 1) * Math.PI / 4);
            }
        }
    }
}
