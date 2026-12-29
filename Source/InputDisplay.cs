// Input displays: a drawing of the controller that shows what is being pressed, in the Controller tab and in a window
// of its own for OBS. The shapes are drawn here, there are no picture files.
using System;
using System.Collections.Generic;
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
        static extern int PadPreview(IntPtr self, int on, int player, int stick, int dead, StringBuilder name, int size, float[] v, out uint buttons);
        [DllImport("LSWDisplay.dll")] static extern int PadViews(IntPtr self, [Out] PadView[] two);
        [DllImport("LSWDisplay.dll", CharSet = CharSet.Ansi)] static extern int PadRaw(int player, StringBuilder key, int size, float[] xy);
        [DllImport("LSWDisplay.dll", CharSet = CharSet.Ansi)] static extern void PadCalibrations(IntPtr self, string text);
        static IntPtr dll;
        static bool test, display, failed;
        static string calibrated;                                // what the DLL was last told

        static bool Ready(string appDir)
        {
            if (failed) return false;
            if (dll == IntPtr.Zero) dll = LoadLibraryW(Path.Combine(appDir, "Core", "LSWDisplay.dll"));
            return dll != IntPtr.Zero;
        }
        static bool Missing(Exception e) { return failed = e is DllNotFoundException || e is EntryPointNotFoundException || e is BadImageFormatException; }

        // What the game would get. Returns -1 if the DLL can't be used.
        public static int Test(string appDir, ControllerSettings c, int player, StringBuilder name, float[] v, out uint buttons)
        {
            buttons = 0;
            if (!Ready(appDir)) return -1;
            try { if (calibrated != c.Calibrations) PadCalibrations(dll, calibrated = c.Calibrations); int r = PadPreview(dll, 1, player, c.Stick, c.Deadzone, name, name.Capacity, v, out buttons); test = true; return r; }
            catch (Exception e) { if (!Missing(e)) throw; return -1; }
        }

        // The stick exactly as the controller reports it, and what its calibration is kept under. After Test.
        public static bool Raw(int player, out string key, out PointF at)
        {
            var k = new StringBuilder(24); var v = new float[2]; key = ""; at = PointF.Empty;
            if (dll == IntPtr.Zero || failed) return false;
            try { if (PadRaw(player, k, k.Capacity, v) == 0) return false; }
            catch (Exception e) { if (!Missing(e)) throw; return false; }
            key = k.ToString(); at = new PointF(v[0], v[1]); return true;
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
        static void LetGo() { uint b; if (!test && !display) PadPreview(dll, 0, 0, 0, 0, null, 0, null, out b); }
    }

    public enum Part { Stick, RightStick, Dpad, Select, Start, LeftTrigger, LeftBumper, RightTrigger, RightBumper, Left, Top, Right, Bottom }   // the last four by where the button is

    public class InputDisplaySettings
    {
        public const int Compact = 0, Full = 1, Custom = 2, Parts = 13;
        public int Style, Players;          // Style: 0 same as the controller, 1 GameCube, 2 Xbox, 3 PlayStation. Players: 0 one, 1 two, 2 both
        public int Show;                    // Compact, Full or Custom
        public bool OnTop;
        public Color Back = Color.Black;
        public Rectangle Window;
        // for Custom
        public readonly bool[] Shown = new bool[Parts];
        public int Spacing = 30;            // percent
        public bool Arrange = true;         // find a place for everything
        public readonly Dictionary<Part, PointF>[] Places = { null, new Dictionary<Part, PointF>(), new Dictionary<Part, PointF>(), new Dictionary<Part, PointF>() };   // by style, once dragged
        public readonly int[] Kinds = new int[2];   // what each player has, not saved

        public InputDisplaySettings() { ResetShown(); }
        public void ResetShown() { for (int i = 0; i < Parts; i++) Shown[i] = i == (int)Part.Stick || i == (int)Part.Start || i >= (int)Part.Left; }

        public static InputDisplaySettings Load(IniSection s)
        {
            var r = new InputDisplaySettings { OnTop = s.Get("AlwaysOnTop") == "1", Arrange = s.Get("Arrange", "1") == "1" };
            int n;
            if (int.TryParse(s.Get("Style"), out n) && n >= 0 && n <= 3) r.Style = n;
            if (int.TryParse(s.Get("Players"), out n) && n >= 0 && n <= 2) r.Players = n;
            if (int.TryParse(s.Get("Show", s.Get("AllButtons")), out n) && n >= 0 && n <= 2) r.Show = n;   // AllButtons is from 1.1
            if (int.TryParse(s.Get("Spacing"), out n)) r.Spacing = Math.Max(0, Math.Min(100, n));
            if (int.TryParse(s.Get("Background"), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out n)) r.Back = Color.FromArgb(255, Color.FromArgb(n));
            var w = s.Get("Window").Split(','); int a, b, c, d;
            if (w.Length == 4 && int.TryParse(w[0], out a) && int.TryParse(w[1], out b) && int.TryParse(w[2], out c) && int.TryParse(w[3], out d) && c > 0 && d > 0 && c < 10000 && d < 10000)
                r.Window = new Rectangle(a, b, c, d);
            Part p;
            if (s.Get("Parts").Length > 0)
            {
                Array.Clear(r.Shown, 0, Parts);
                foreach (var t in s.Get("Parts").Split(',')) if (Named(t, out p)) r.Shown[(int)p] = true;
            }
            for (int i = 1; i <= 3; i++)                         // Places1=Stick 54 58,Start 142 58
                foreach (var t in s.Get("Places" + i).Split(','))
                {
                    var f = t.Split(' ');
                    if (f.Length == 3 && Named(f[0], out p) && int.TryParse(f[1], out a) && int.TryParse(f[2], out b) && Math.Abs(a) < 2000 && Math.Abs(b) < 2000) r.Places[i][p] = new PointF(a, b);
                }
            return r;
        }

        static bool Named(string t, out Part p) { return Enum.TryParse(t, out p) && Enum.IsDefined(typeof(Part), p); }

        public void Save(IniSection s)
        {
            s.Set("Style", Style.ToString()); s.Set("Players", Players.ToString()); s.Set("Show", Show.ToString()); s.Set("AlwaysOnTop", OnTop ? "1" : "0");
            s.Set("Background", (Back.ToArgb() & 0xFFFFFF).ToString("X6"));
            if (Window.Width > 0) s.Set("Window", Window.X + "," + Window.Y + "," + Window.Width + "," + Window.Height);
            var on = new List<string>(); for (int i = 0; i < Parts; i++) if (Shown[i]) on.Add(((Part)i).ToString());
            s.Set("Parts", on.Count > 0 ? string.Join(",", on) : "None"); s.Set("Spacing", Spacing.ToString()); s.Set("Arrange", Arrange ? "1" : "0");
            for (int i = 1; i <= 3; i++)
            {
                var at = new List<string>(); foreach (var p in Places[i]) at.Add(p.Key + " " + (int)Math.Round(p.Value.X) + " " + (int)Math.Round(p.Value.Y));
                s.Set("Places" + i, string.Join(",", at));
            }
        }

        // The style really drawn for a player: 1 GameCube, 2 Xbox, 3 PlayStation.
        public int StyleOf(int player) { return Style != 0 ? Style : Kinds[player] == 2 ? 1 : Kinds[player] == 1 ? 3 : 2; }
        public int[] Who { get { return Players == 2 ? new[] { 0, 1 } : new[] { Players }; } }
        public float Aspect { get { var z = PadDrawing.Size(this); return z.Width / z.Height; } }
    }

    static class PadDrawing
    {
        const uint A = 1, B = 2, X = 4, Y = 8, LB = 16, RB = 32, Select = 64, Start = 128, LS = 256, RS = 512, LT = 1024, RT = 2048, Up = 1 << 16, Down = 1 << 17, Left = 1 << 18, Right = 1 << 19;
        static readonly Color Green = Color.FromArgb(40, 200, 64), Red = Color.FromArgb(232, 48, 56), Blue = Color.FromArgb(64, 140, 255), Yellow = Color.FromArgb(255, 200, 30), Pink = Color.FromArgb(240, 120, 200);

        const float Between = 18;                                // two players
        static readonly RectangleF YBean = BeanBox(-128, 62), XBean = BeanBox(-32, 58);   // around the middle of the big A button

        static GraphicsPath BeanPath(float x, float y, float from, float sweep)   // a curved bean around a point, from one angle to another
        {
            const float r = 48, half = 10, o = r + half, i = r - half;
            var s = new GraphicsPath(); float end = from + sweep;
            Func<float, PointF> at = d => new PointF(x + r * (float)Math.Cos(d * Math.PI / 180), y + r * (float)Math.Sin(d * Math.PI / 180));
            s.AddArc(x - o, y - o, o * 2, o * 2, from, sweep);
            var e = at(end); s.AddArc(e.X - half, e.Y - half, half * 2, half * 2, end, 180);
            s.AddArc(x - i, y - i, i * 2, i * 2, end, -sweep);
            e = at(from); s.AddArc(e.X - half, e.Y - half, half * 2, half * 2, from + 180, 180);
            s.CloseFigure();
            return s;
        }
        static RectangleF BeanBox(float from, float sweep) { using (var s = BeanPath(0, 0, from, sweep)) { s.Flatten(); return s.GetBounds(); } }
        static PointF Mid(RectangleF r) { return new PointF(r.X + r.Width / 2, r.Y + r.Height / 2); }

        public static bool Has(int style, Part p) { return style != 1 || p != Part.Select && p != Part.LeftBumper; }

        // How much room a part takes, line included.
        static SizeF Room(int style, Part p, bool full)
        {
            bool gc = style == 1; const float line = 5;
            switch (p)
            {
                case Part.Stick: { float d = gc ? 96 : 88; return new SizeF(d + line, d + line); }
                case Part.RightStick: { float d = gc ? 52 : full ? 72 : 76; return new SizeF(d + line, d + line); }
                case Part.Dpad: { float d = gc ? 48 : 50; return new SizeF(d + line, d + line); }
                case Part.Select: return new SizeF((full ? 24 : 32) + line, (full ? 12 : 16) + line);
                case Part.Start: return gc ? new SizeF((full ? 18 : 24) + line, (full ? 18 : 24) + line) : Room(style, Part.Select, full);
                case Part.LeftTrigger: case Part.RightTrigger: return new SizeF(88 + line, (gc ? 22 : 20) + line);
                case Part.LeftBumper: return new SizeF(88 + line, 14 + line);
                case Part.RightBumper: return new SizeF((gc ? 72 : 88) + line, 14 + line);
                case Part.Bottom: { float d = gc ? 56 : 34; return new SizeF(d + line, d + line); }
                case Part.Left: { float d = gc ? 30 : 34; return new SizeF(d + line, d + line); }
                case Part.Top: return gc ? new SizeF(YBean.Width + line, YBean.Height + line) : new SizeF(34 + line, 34 + line);
                default: return gc ? new SizeF(XBean.Width + line, XBean.Height + line) : new SizeF(34 + line, 34 + line);
            }
        }
        static RectangleF Box(int style, Part p, PointF at, bool full) { var z = Room(style, p, full); return new RectangleF(at.X - z.Width / 2, at.Y - z.Height / 2, z.Width, z.Height); }

        // The four main buttons keep their places around each other.
        static PointF FacePlace(int style, Part p)
        {
            if (style == 1) return p == Part.Bottom ? PointF.Empty : p == Part.Left ? new PointF(-54, 24) : Mid(p == Part.Top ? YBean : XBean);   // B is on the left, X on the right
            return p == Part.Bottom ? new PointF(0, 33) : p == Part.Right ? new PointF(33, 0) : p == Part.Left ? new PointF(-33, 0) : new PointF(0, -33);
        }

        // Where everything goes: the middle of each part.
        public static Dictionary<Part, PointF> Places(InputDisplaySettings c, int style)
        {
            var at = new Dictionary<Part, PointF>(); bool gc = style == 1;
            Action<float, float> face = (x, y) => { for (var p = Part.Left; p <= Part.Bottom; p++) { var o = FacePlace(style, p); at[p] = new PointF(x + o.X, y + o.Y); } };
            if (c.Show == InputDisplaySettings.Full)
            {
                at[Part.Stick] = new PointF(gc ? 54 : 52, 130); at[Part.RightStick] = gc ? new PointF(200, 152) : new PointF(206, 140);
                at[Part.Dpad] = gc ? new PointF(136, 152) : new PointF(132, 140); at[Part.Start] = gc ? new PointF(166, 94) : new PointF(198, 80);
                at[Part.LeftTrigger] = gc ? new PointF(54, 19) : new PointF(52, 16); at[Part.RightTrigger] = gc ? new PointF(306, 19) : new PointF(304, 16);
                at[Part.RightBumper] = gc ? new PointF(314, 47) : new PointF(304, 43);
                if (!gc) { at[Part.Select] = new PointF(152, 80); at[Part.LeftBumper] = new PointF(52, 43); }
                face(304, gc ? 134 : 130);
            }
            else if (c.Show == InputDisplaySettings.Compact)
            {
                at[Part.Stick] = new PointF(gc ? 54 : 50, 58); at[Part.Start] = new PointF(gc ? 142 : 128, 58);
                face(gc ? 250 : 212, gc ? 62 : 58);
            }
            else
            {
                Arrange(c, style, at);
                if (!c.Arrange) foreach (var p in c.Places[style]) if (at.ContainsKey(p.Key)) at[p.Key] = p.Value;
            }
            return at;
        }

        // Custom: packs whatever is shown as close as the spacing allows. Stick, then the small things, then the main
        // buttons, with the shoulder buttons above.
        static void Arrange(InputDisplaySettings c, int style, Dictionary<Part, PointF> at)
        {
            float gap = 2 + c.Spacing * 0.4f;
            Func<Part, bool> on = p => c.Shown[(int)p] && Has(style, p);
            // Puts parts next to or under each other around 0,0 and returns what they cover.
            Func<bool, Part[], RectangleF> group = (across, parts) =>
            {
                float length = -gap, other = 0;
                foreach (var p in parts) if (on(p)) { var z = Room(style, p, false); length += gap + (across ? z.Width : z.Height); other = Math.Max(other, across ? z.Height : z.Width); }
                if (length <= 0) return RectangleF.Empty;
                float x = -length / 2;
                foreach (var p in parts) if (on(p)) { var z = Room(style, p, false); float d = across ? z.Width : z.Height; at[p] = across ? new PointF(x + d / 2, 0) : new PointF(0, x + d / 2); x += d + gap; }
                return across ? new RectangleF(-length / 2, -other / 2, length, other) : new RectangleF(-other / 2, -length / 2, other, length);
            };
            Action<Part[], float, float> move = (parts, x, y) => { foreach (var p in parts) if (at.ContainsKey(p)) at[p] = new PointF(at[p].X + x, at[p].Y + y); };

            Part[] stick = { Part.Stick }, small = { Part.Select, Part.Start }, big = { Part.Dpad, Part.RightStick }, middle = { Part.Select, Part.Start, Part.Dpad, Part.RightStick },
                face = { Part.Left, Part.Top, Part.Right, Part.Bottom }, left = { Part.LeftTrigger, Part.LeftBumper }, right = { Part.RightTrigger, Part.RightBumper };
            var blocks = new List<KeyValuePair<Part[], RectangleF>>();
            Action<Part[], RectangleF> block = (parts, r) => { if (r.Width > 0) blocks.Add(new KeyValuePair<Part[], RectangleF>(parts, r)); };
            block(stick, group(true, stick));
            RectangleF top = group(true, small), low = group(true, big);
            if (top.Width > 0 && low.Width > 0)
            {
                move(small, 0, top.Height / 2); move(big, 0, top.Height + gap + low.Height / 2);
                float w = Math.Max(top.Width, low.Width);
                block(middle, new RectangleF(-w / 2, 0, w, top.Height + gap + low.Height));
            }
            else block(middle, top.Width > 0 ? top : low);
            var r1 = RectangleF.Empty;
            foreach (var p in face) if (on(p)) { at[p] = FacePlace(style, p); var b = Box(style, p, at[p], false); r1 = r1.Width > 0 ? RectangleF.Union(r1, b) : b; }
            block(face, r1);

            float x0 = 0, h = 0;
            foreach (var b in blocks) h = Math.Max(h, b.Value.Height);
            foreach (var b in blocks) { move(b.Key, x0 - b.Value.X, h / 2 - Mid(b.Value).Y); x0 += b.Value.Width + gap; }
            float width = Math.Max(0, x0 - gap);

            RectangleF l = group(false, left), q = group(false, right);
            float shoulders = l.Width + q.Width + (l.Width > 0 && q.Width > 0 ? gap : 0), extra = Math.Max(0, shoulders - width);
            foreach (var b in blocks) move(b.Key, extra / 2, 0);
            width += extra;
            float bottom = h > 0 ? -gap : 0;
            move(left, l.Width / 2, bottom - Math.Max(l.Height, q.Height) + l.Height / 2); move(right, width - q.Width / 2, bottom - Math.Max(l.Height, q.Height) + q.Height / 2);
        }

        static RectangleF Bounds(int style, Dictionary<Part, PointF> at, bool full)
        {
            var all = RectangleF.Empty;
            foreach (var p in at) { var b = Box(style, p.Key, p.Value, full); all = all.Width > 0 ? RectangleF.Union(all, b) : b; }
            return all.Width > 0 ? all : new RectangleF(0, 0, 100, 40);
        }

        public static SizeF Size(InputDisplaySettings c)
        {
            float w = 0, h = 0;
            foreach (int i in c.Who) { int style = c.StyleOf(i); var b = Bounds(style, Places(c, style), c.Show == 1); w += b.Width + (w > 0 ? Between : 0); h = Math.Max(h, b.Height); }
            return new SizeF(w, h);
        }

        public static void Draw(Graphics g, RectangleF where, InputDisplaySettings c, PadView[] two)
        {
            var size = Size(c);
            float k = Math.Min(where.Width / size.Width, where.Height / size.Height);
            if (k <= 0) return;
            float x = where.X + (where.Width - size.Width * k) / 2, y = where.Y + where.Height / 2;
            foreach (int i in c.Who)
            {
                int style = c.StyleOf(i); var at = Places(c, style); var b = Bounds(style, at, c.Show == 1);
                One(g, c, two[i], style, at, k, x - b.X * k, y - Mid(b).Y * k);
                x += (b.Width + Between) * k;
            }
        }

        static void One(Graphics g, InputDisplaySettings c, PadView p, int style, Dictionary<Part, PointF> at, float k, float x, float y)
        {
            var old = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TranslateTransform(x, y); g.ScaleTransform(k, k);
            var pad = new Pad(g, p, c.Back.GetBrightness() > 0.6f ? Color.FromArgb(50, 50, 50) : Color.FromArgb(214, 214, 214), c.Back);
            for (var n = Part.Stick; n <= Part.Bottom; n++) if (at.ContainsKey(n)) pad.Draw(style, n, at[n], c.Show == 1);
            g.Restore(old);
        }

        // ---- for the page where Custom is set up: one player, and which part is where
        public struct View { public float K, X, Y; }
        public static View Fit(InputDisplaySettings c, int style, RectangleF where)
        {
            var b = Bounds(style, Places(c, style), false);
            float k = Math.Min(2, Math.Min(where.Width / b.Width, where.Height / b.Height));
            return new View { K = k, X = where.X + where.Width / 2 - Mid(b).X * k, Y = where.Y + where.Height / 2 - Mid(b).Y * k };
        }
        public static void Draw(Graphics g, View v, InputDisplaySettings c, PadView p, int style, Part? marked)
        {
            var at = Places(c, style);
            One(g, c, p, style, at, v.K, v.X, v.Y);
            if (marked == null || !at.ContainsKey(marked.Value)) return;
            var b = Box(style, marked.Value, at[marked.Value], false);
            using (var n = new Pen(Color.FromArgb(120, 160, 255)) { DashStyle = DashStyle.Dash }) g.DrawRectangle(n, v.X + b.X * v.K - 3, v.Y + b.Y * v.K - 3, b.Width * v.K + 6, b.Height * v.K + 6);
        }
        public static Part? Hit(View v, InputDisplaySettings c, int style, Point p)
        {
            var at = Places(c, style); var q = new PointF((p.X - v.X) / v.K, (p.Y - v.Y) / v.K);
            for (var n = Part.Bottom; n >= Part.Stick; n--) if (at.ContainsKey(n) && Box(style, n, at[n], false).Contains(q)) return n;
            return null;
        }

        class Pad
        {
            readonly Graphics g; readonly PadView p; readonly Color line, back;
            public Pad(Graphics g, PadView p, Color line, Color back) { this.g = g; this.p = p; this.line = line; this.back = back; }
            bool On(uint b) { return (p.Buttons & b) != 0; }

            public void Draw(int style, Part part, PointF at, bool full)
            {
                float x = at.X, y = at.Y; bool gc = style == 1, xbox = style == 2;
                var room = Room(style, part, full); float w = room.Width - 5, h = room.Height - 5, l = x - w / 2, t = y - h / 2;
                switch (part)
                {
                    case Part.Stick: Stick(x, y, w / 2, gc, p.Lx, p.Ly, LS); break;
                    case Part.RightStick: if (gc) Knob(x, y, 14, 14, p.Rx, p.Ry, Yellow, false); else Stick(x, y, w / 2, false, p.Rx, p.Ry, RS); break;
                    case Part.Dpad: Dpad(x, y, w / 2); break;
                    case Part.Select: Shape(Pill(l, t, w, h), line, On(Select)); break;
                    case Part.Start: if (gc) Button(x, y, w / 2, line, Start); else Shape(Pill(l, t, w, h), line, On(Start)); break;
                    case Part.LeftTrigger: Trigger(l, t, w, h, p.Lt, On(LT), false); break;
                    case Part.RightTrigger: Trigger(l, t, w, h, p.Rt, On(RT), true); break;
                    case Part.LeftBumper: Shape(Pill(l, t, w, h), line, On(LB)); break;
                    case Part.RightBumper: Shape(Pill(l, t, w, h), gc ? Blue : line, On(RB)); break;
                    case Part.Bottom: if (gc) Button(x, y, w / 2, Green, A); else Face(x, y, xbox ? Green : Blue, A, xbox ? "A" : "x"); break;
                    case Part.Right: if (gc) Shape(BeanPath(x - Mid(XBean).X, y - Mid(XBean).Y, -32, 58), line, On(B)); else Face(x, y, Red, B, xbox ? "B" : "o"); break;
                    case Part.Left: if (gc) Button(x, y, w / 2, Red, X); else Face(x, y, xbox ? Blue : Pink, X, xbox ? "X" : "s"); break;
                    case Part.Top: if (gc) Shape(BeanPath(x - Mid(YBean).X, y - Mid(YBean).Y, -128, 62), line, On(Y)); else Face(x, y, xbox ? Yellow : Green, Y, xbox ? "Y" : "t"); break;
                }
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
        protected readonly InputDisplaySettings c;
        protected readonly PadView[] now = new PadView[2], next = new PadView[2];
        public InputView(InputDisplaySettings settings) { c = settings; DoubleBuffered = true; ResizeRedraw = true; }

        public void Update(string appDir)
        {
            if (!Pads.Views(appDir, next)) return;
            bool same = true;
            for (int i = 0; i < 2; i++)
            {
                if (next[i].Here == 0) next[i].Kind = now[i].Kind;   // keeps its look when unplugged
                same &= next[i].Equals(now[i]); now[i] = next[i]; c.Kinds[i] = now[i].Kind;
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
        public event Action Changed, Customize;                  // something was picked in the menu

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
            for (int n = 0; n < InputPanel.Styles.Length; n++) { int k = n; add(InputPanel.Styles[n], c.Style == n, () => { c.Style = k; Apply(true); }); }
            menu.Items.Add("-");
            for (int n = 0; n < InputPanel.PlayerNames.Length; n++) { int k = n; add(InputPanel.PlayerNames[n], c.Players == n, () => { c.Players = k; Apply(true); }); }
            menu.Items.Add("-");
            for (int n = 0; n < InputPanel.ShowNames.Length; n++) { int k = n; add(InputPanel.ShowNames[n], c.Show == n, () => { c.Show = k; Apply(true); }); }
            if (c.Show == InputDisplaySettings.Custom) add("Customize...", false, () => { if (Customize != null) Customize(); });
            menu.Items.Add("-");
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

    // Where the parts of a custom display are dragged around.
    class CustomView : InputView
    {
        PadDrawing.View fit; Part? over, held; PointF from; Point grab;
        public event Action Moved;
        public CustomView(InputDisplaySettings settings) : base(settings) { Cursor = Cursors.Default; }

        public int Player { get { return c.Players == 1 ? 1 : 0; } }
        public int DrawnStyle { get { return c.StyleOf(Player); } }
        RectangleF Inside { get { return new RectangleF(Width * 0.08f, Height * 0.1f, Width * 0.84f, Height * 0.8f); } }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (held == null) fit = PadDrawing.Fit(c, DrawnStyle, Inside);   // stays put while something is dragged
            PadDrawing.Draw(e.Graphics, fit, c, now[Player], DrawnStyle, held ?? over);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            var hit = e.Button == MouseButtons.Left ? PadDrawing.Hit(fit, c, DrawnStyle, e.Location) : null;
            if (hit == null) return;
            held = hit; grab = e.Location; from = PadDrawing.Places(c, DrawnStyle)[hit.Value];
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (held == null)
            {
                var hit = PadDrawing.Hit(fit, c, DrawnStyle, e.Location);
                if (hit != over) { over = hit; Cursor = hit == null ? Cursors.Default : Cursors.SizeAll; Invalidate(); }
                return;
            }
            if (c.Arrange && Math.Abs(e.X - grab.X) + Math.Abs(e.Y - grab.Y) < 4) return;   // a click isn't a drag
            if (c.Arrange)                                       // from here on everything stays where it is now
            {
                var all = PadDrawing.Places(c, DrawnStyle); c.Places[DrawnStyle].Clear();
                foreach (var p in all) c.Places[DrawnStyle][p.Key] = p.Value;
                c.Arrange = false;
            }
            int x = Math.Max(0, Math.Min(Width, e.X)), y = Math.Max(0, Math.Min(Height, e.Y));
            c.Places[DrawnStyle][held.Value] = new PointF((float)Math.Round(from.X + (x - grab.X) / fit.K), (float)Math.Round(from.Y + (y - grab.Y) / fit.K));
            Invalidate();
            if (Moved != null) Moved();
        }

        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (held == null) return; held = null; Invalidate(); if (Moved != null) Moved(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (over != null) { over = null; Invalidate(); } }
        public bool Dragging { get { return held != null; } }
    }

    // Picks what a custom input display shows and where.
    class CustomWindow : Form
    {
        static readonly string[,] names = {                      // GameCube, Xbox, PlayStation
            { "Stick", "Left stick", "Left stick" }, { "C-stick", "Right stick", "Right stick" }, { "D-pad", "D-pad", "D-pad" }, { "", "Back", "Select" }, { "Start", "Start", "Start" },
            { "L", "LT", "L2" }, { "", "LB", "L1" }, { "R", "RT", "R2" }, { "Z", "RB", "R1" },
            { "B", "X", "Square" }, { "Y", "Y", "Triangle" }, { "X", "B", "Circle" }, { "A", "A", "X (Cross)" } };
        static readonly Part[] order = { Part.Stick, Part.RightStick, Part.Dpad, Part.Bottom, Part.Left, Part.Right, Part.Top, Part.Start, Part.Select, Part.LeftTrigger, Part.RightTrigger, Part.LeftBumper, Part.RightBumper };

        readonly Session s;
        readonly InputDisplaySettings c;
        readonly CustomView view;
        readonly CheckBox[] boxes = new CheckBox[InputDisplaySettings.Parts];
        readonly CheckBox arrange = new CheckBox { Text = "Arrange automatically", AutoSize = true };
        readonly TrackBar spacing = new TrackBar { Minimum = 0, Maximum = 100, TickStyle = TickStyle.None, AutoSize = false, LargeChange = 10 };
        readonly Label spacingText = new Label { Text = "Spacing", AutoSize = true };
        readonly Timer timer = new Timer { Interval = 15 }, saveSoon = new Timer { Interval = 300 };
        int style; bool filling;
        public event Action Changed;

        public CustomWindow(Session session, Icon icon, Font font)
        {
            s = session; c = s.Input; Font = font; Icon = icon;
            int u = font.Height;
            Text = "Custom Input Display"; StartPosition = FormStartPosition.Manual; ShowInTaskbar = false; MaximizeBox = MinimizeBox = false;
            BackColor = SystemColors.Window; ForeColor = SystemColors.WindowText;
            FormBorderStyle = FormBorderStyle.FixedDialog;

            var page = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Location = new Point(u, u) };
            var list = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, MinimumSize = new Size(u * 8, u * 22), Margin = new Padding(0, 0, u, 0) };
            var side = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Margin = Padding.Empty };
            page.Controls.Add(list, 0, 0); page.Controls.Add(side, 1, 0);
            Controls.Add(page);

            list.Controls.Add(new Label { Text = "Show", AutoSize = true, Font = new Font(font, FontStyle.Bold), Margin = new Padding(0, 0, 0, u / 3) });
            foreach (var p in order)
            {
                var part = p; var b = boxes[(int)p] = new CheckBox { AutoSize = true, Margin = new Padding(0, 0, 0, 1), UseMnemonic = false };
                b.CheckedChanged += (o, e) => { if (filling) return; c.Shown[(int)part] = b.Checked; Done(); };
                list.Controls.Add(b);
            }

            view = new CustomView(c) { Size = new Size(u * 34, u * 17), Margin = new Padding(0, 0, 0, u / 2) };
            side.Controls.Add(view);
            var line = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, u / 3) };
            arrange.Margin = new Padding(0, 4, u * 2, 0); spacingText.Margin = new Padding(0, 5, 0, 0);
            spacing.Size = new Size(u * 10, u * 2); spacing.Margin = Padding.Empty;
            line.Controls.AddRange(new Control[] { arrange, spacingText, spacing });
            side.Controls.Add(line);
            side.Controls.Add(new Label { Text = "Drag anything in the picture to put it where you want.", AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(0, 0, 0, u) });
            var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Anchor = AnchorStyles.Right, Margin = Padding.Empty };
            var reset = new Button { Text = "Reset" }; var close = new Button { Text = "Done" };
            foreach (var b in new[] { reset, close })
            {
                b.Size = new Size(u * 7, u * 2); b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderColor = SystemColors.ControlDark; b.BackColor = SystemColors.Window; b.Margin = new Padding(u / 2, 0, 0, 0);
                buttons.Controls.Add(b);
            }
            close.Font = new Font(font, FontStyle.Bold);
            side.Controls.Add(buttons);
            Refill();
            ClientSize = new Size(page.PreferredSize.Width + u * 2, page.PreferredSize.Height + u * 2);
            arrange.CheckedChanged += (o, e) =>
            {
                if (filling) return;
                if (!arrange.Checked && c.Places[view.DrawnStyle].Count == 0) foreach (var p in PadDrawing.Places(c, view.DrawnStyle)) c.Places[view.DrawnStyle][p.Key] = p.Value;
                c.Arrange = arrange.Checked; Done();
            };
            spacing.ValueChanged += (o, e) => { if (filling) return; c.Spacing = spacing.Value; view.Invalidate(); Later(); };
            view.Moved += () => { if (arrange.Checked != c.Arrange) Refill(); Later(); };
            reset.Click += (o, e) => { c.ResetShown(); c.Spacing = 30; c.Arrange = true; foreach (var p in c.Places) if (p != null) p.Clear(); Done(); };
            close.Click += (o, e) => Close();
            timer.Tick += (o, e) => { view.Update(s.AppDir); if (view.DrawnStyle != style && !view.Dragging) Refill(); };
            timer.Start();
            saveSoon.Tick += (o, e) => { if (view.Dragging) return; saveSoon.Stop(); Tell(); };
            FormClosed += (o, e) => { timer.Dispose(); if (saveSoon.Enabled) Tell(); saveSoon.Dispose(); };
        }

        void Later() { saveSoon.Stop(); saveSoon.Start(); }
        void Tell() { if (Changed != null) Changed(); }
        void Done() { Refill(); Tell(); }

        public void Refill()
        {
            filling = true;
            style = view.DrawnStyle;
            foreach (var p in order) { var b = boxes[(int)p]; b.Text = names[(int)p, style - 1]; b.Visible = PadDrawing.Has(style, p); b.Checked = c.Shown[(int)p]; }
            arrange.Checked = c.Arrange; spacing.Value = c.Spacing; spacing.Enabled = spacingText.Enabled = c.Arrange;
            filling = false;
            view.Invalidate();
        }
    }

    // The part of the Controller tab about input displays.
    class InputPanel : TableLayoutPanel
    {
        public static readonly string[] Styles = { "Same as your controller", "GameCube", "Xbox", "PlayStation" }, PlayerNames = { "Player 1", "Player 2", "Both players" }, ShowNames = { "Compact", "Full Controller", "Custom" };
        readonly Session s;
        readonly InputDisplaySettings c;
        readonly InputView view;
        readonly ComboBox style = new ComboBox(), players = new ComboBox(), show = new ComboBox();
        readonly CheckBox top = new CheckBox { Text = "Always on top", AutoSize = true };
        readonly Button color = new Button { Text = "Background color..." }, pop = new Button { Text = "Pop out" }, custom = new Button { Text = "Customize..." };
        InputWindow window;
        CustomWindow editor;
        readonly KeyDisplay keys;
        public readonly TableLayoutPanel KeysPanel;              // shown on the other side of the tab
        bool filling;

        public bool AnyOut { get { return IsOut || keys.IsOut; } }
        public bool IsOut { get { return window != null; } }
        public bool InUse { get { return window != null || editor != null; } }   // needs the controllers even when the launcher isn't in front

        public InputPanel(Session session, Font font)
        {
            s = session; c = s.Input; Font = font;
            int u = font.Height, w = u * 22;
            AutoSize = true; ColumnCount = 1; Margin = Padding.Empty;
            view = new InputView(c) { Size = new Size(w, u * 13 / 2), Margin = new Padding(0, 0, 0, u / 2) };
            Controls.Add(view);
            foreach (var b in new[] { style, players, show }) { b.DropDownStyle = ComboBoxStyle.DropDownList; b.Margin = new Padding(0, 0, u / 2, 0); }
            style.Width = u * 13; players.Width = w - style.Width - u / 2; players.Margin = Padding.Empty;
            style.Items.AddRange(Styles); players.Items.AddRange(PlayerNames); show.Width = style.Width; show.Items.AddRange(ShowNames);
            foreach (var b in new[] { color, pop, custom }) { b.AutoSize = false; b.Size = new Size((w - u / 2) / 2, u * 2); b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderColor = SystemColors.ControlDark; b.BackColor = SystemColors.Window; b.Margin = Padding.Empty; }
            pop.Margin = new Padding(0, 0, u / 2, 0); pop.Font = new Font(font, FontStyle.Bold);
            custom.Size = new Size(players.Width, u * 2 - 3); show.Anchor = AnchorStyles.None; top.Margin = Padding.Empty;
            Line(u / 2, style, players); Line(u / 2, show, custom); Line(u / 2, top); Line(u / 3, pop, color);
            Controls.Add(new Label { Text = "In OBS, add it with Window Capture. A Color Key filter there removes the background.",
                AutoSize = true, MaximumSize = new Size(w, 0), ForeColor = SystemColors.GrayText, UseMnemonic = false, Margin = Padding.Empty });

            Fill();
            style.SelectedIndexChanged += (o, e) => Store(true); show.SelectedIndexChanged += (o, e) => Store(true); custom.Click += (o, e) => OpenEditor(); players.SelectedIndexChanged += (o, e) => Store(true);
            top.CheckedChanged += (o, e) => Store(false);
            color.Click += (o, e) => { PickColor(FindForm(), c); Saved(false); };
            keys = new KeyDisplay(s, FindForm, font);
            var keyPop = new Button { Text = "Pop out", Font = pop.Font }; var keySet = new Button { Text = "Settings..." };
            foreach (var b in new[] { keyPop, keySet }) { b.Size = pop.Size; b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderColor = SystemColors.ControlDark; b.BackColor = SystemColors.Window; b.Margin = Padding.Empty; }
            keyPop.Margin = pop.Margin;
            KeysPanel = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Margin = new Padding(0, u, 0, 0) };
            var head = new Label { Text = "Keyboard display", AutoSize = true, Font = pop.Font, Margin = new Padding(0, 0, 0, 2) };
            var note = new Label { Text = "Shows the keys you've set in the game, for player 1, 2 or both.", AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(0, 0, 0, u / 3) };
            KeysPanel.Controls.Add(head, 0, 0); KeysPanel.SetColumnSpan(head, 2); KeysPanel.Controls.Add(note, 0, 1); KeysPanel.SetColumnSpan(note, 2); KeysPanel.Controls.Add(keyPop, 0, 2); KeysPanel.Controls.Add(keySet, 1, 2);
            keyPop.Click += (o, e) => keys.Toggle(); keySet.Click += (o, e) => keys.OpenSettings();
            keys.Toggled += () => { if (!IsDisposed) keyPop.Text = keys.IsOut ? "Close window" : "Pop out"; };
            pop.Click += (o, e) => { if (IsOut) window.Close(); else PopOut(); };
        }

        void Line(int below, params Control[] parts)
        {
            var f = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, below) };
            f.Controls.AddRange(parts); Controls.Add(f);
        }

        void Fill() { filling = true; style.SelectedIndex = c.Style; players.SelectedIndex = c.Players; show.SelectedIndex = c.Show; top.Checked = c.OnTop; custom.Visible = c.Show == InputDisplaySettings.Custom; filling = false; }

        void Store(bool fit)
        {
            if (filling) return;
            c.Style = style.SelectedIndex; c.Players = players.SelectedIndex; c.Show = show.SelectedIndex; c.OnTop = top.Checked;
            custom.Visible = c.Show == InputDisplaySettings.Custom;
            Saved(fit);
        }

        void Saved(bool fit)
        {
            Save(); view.Invalidate(); if (IsOut) window.Apply(fit);
            if (editor != null) { if (c.Show == InputDisplaySettings.Custom) editor.Refill(); else editor.Close(); }
        }
        void Save() { try { s.Save(); } catch (Exception e) { MessageBox.Show(FindForm(), e.Message, App.Name, MessageBoxButtons.OK, MessageBoxIcon.Error); } }

        void PopOut()
        {
            window = new InputWindow(s, FindForm().Icon);
            window.Changed += () => { Fill(); Saved(false); };
            window.Customize += OpenEditor;
            window.FormClosed += (o, e) => { window = null; if (!IsDisposed) pop.Text = "Pop out"; Save(); };
            window.Show();                                       // on its own, so it stays when the launcher is minimized
            pop.Text = "Close window";
        }

        void OpenEditor()
        {
            if (editor != null) { editor.Activate(); return; }
            editor = new CustomWindow(s, FindForm().Icon, Font);
            editor.Changed += () => { Save(); view.Invalidate(); if (IsOut) window.Apply(true); };
            editor.FormClosed += (o, e) => editor = null;
            var f = FindForm(); var r = f.WindowState == FormWindowState.Minimized ? Screen.PrimaryScreen.WorkingArea : f.Bounds;
            editor.Location = new Point(r.X + (r.Width - editor.Width) / 2, r.Y + (r.Height - editor.Height) / 2);
            if (f.WindowState == FormWindowState.Minimized) editor.Show(); else editor.Show(f);
        }

        public void CloseWindow() { keys.Close(); if (editor != null) editor.Close(); if (IsOut) window.Close(); }
        public void Look() { view.Update(s.AppDir); }

        public static void PickColor(IWin32Window owner, InputDisplaySettings c)
        {
            using (var d = new ColorDialog { Color = c.Back, FullOpen = true, CustomColors = new[] { 0x000000, 0x00FF00, 0xFF00FF, 0xFFFFFF } })
                if (d.ShowDialog(owner) == DialogResult.OK) c.Back = d.Color;
        }
    }
}
