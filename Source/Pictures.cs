// The pictures in the Progress Tracker. Nearly all of them come from the player's own copy of the game, nothing of the game
// is included here. The rest, and whatever can't be found there, is drawn.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace LswLauncher
{
    static class Pictures
    {
        // where the flat pictures are in things.nup, which has 192
        const int Count = 192, GoldStud = 71, StudFrames = 32, Ring = 135, MeterStud = 175, MeterSteps = 10;
        static readonly int[] faces = { 142, 143, 139, 136, 137, 141, 158, 155, 148, 128, 151, 138, 140, 153, 145, 149, 170, 171, 173, 150, 169, 146, 144, 165, 166, 167, 152, 185, 147, 172, 174 };   // as in Progress.Characters
        static readonly int[] shop = { 1, 10, 9, 6, 2, 8, 4, 5, 3, 7 };   // "shop_tool" in the diner, as in Progress.Extras

        static NupFile things;                                   // null: can't be used
        static readonly Bitmap[] all = new Bitmap[Count], extras = new Bitmap[10];
        static bool loaded;

        // A model that turns. Each side is drawn once, when it's first needed.
        class Spinning
        {
            const int Size = 144, Sides = 72;
            Model model; readonly double start, above, sway; readonly Bitmap[] sides = new Bitmap[Sides];
            public Spinning(Model m, double from, double seenFrom, double swayed) { model = m; start = from; above = seenFrom; sway = swayed; }
            public Bitmap At(int time, int period)
            {
                int n = time == 0 ? 0 : (int)((long)(time % period) * Sides / period);
                if (sides[n] == null) { double a = 2 * Math.PI * n / Sides; sides[n] = model.Draw(Size, start + (sway > 0 ? sway * Math.Sin(a) : a), above); }
                return sides[n];
            }
        }
        static Spinning minikit, hint, crate;

        public static void Load(string gameDir)
        {
            if (loaded) return;
            loaded = true;
            string data = Path.Combine(gameDir ?? "", "lego_data");
            Try(() =>
            {
                var f = new NupFile(Path.Combine(data, "Stuff", "things.nup"));
                Try(() => minikit = Spin(f, "mini_kit_pickup", 0.5, 0.3, 0)); Try(() => hint = Spin(f, "info", 0, 0.12, 0));
                if (f.PictureCount == Count) things = f;
            });
            Try(() =>                                            // the diner has the shop in it
            {
                var f = new NupFile(Path.Combine(data, "Levels", "Map", "Map_E", "map_e.nup"));
                Try(() => crate = Spin(f, "tool_box", -0.2, 0.3, 0.6));
                for (int i = 0; i < shop.Length; i++) { int n = i; Try(() => extras[n] = f.Load("shop_tool" + shop[n]).Draw(64, 0, 0)); }
            });
        }

        static Spinning Spin(NupFile f, string name, double from, double above, double sway) { var m = f.Load(name); if (m == null || m.Parts.Count == 0) return null; m.Draw(8, 0, 0); return new Spinning(m, from, above, sway); }

        // Another version of the game or a changed file could have anything in there.
        static void Try(Action a)
        {
            try { a(); }
            catch (IOException) { } catch (NullReferenceException) { } catch (UnauthorizedAccessException) { } catch (ArgumentException) { } catch (IndexOutOfRangeException) { } catch (KeyNotFoundException) { } catch (InvalidDataException) { } catch (OverflowException) { } catch (OutOfMemoryException) { }
        }

        static Bitmap Get(int n)
        {
            if (things == null) return null;
            if (all[n] == null) { Try(() => all[n] = things.Picture(n)); if (all[n] == null) all[n] = new Bitmap(1, 1); }
            return all[n];
        }

        static bool Put(Graphics g, int n, RectangleF r, float strength)
        {
            return Put(g, Get(n), r, strength);
        }

        static bool Put(Graphics g, Bitmap b, RectangleF r, float strength)
        {
            if (b == null) return false;
            var old = g.InterpolationMode; g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            if (strength >= 1) g.DrawImage(b, r);
            else using (var a = new ImageAttributes())
            {
                a.SetColorMatrix(new ColorMatrix { Matrix33 = strength });
                g.DrawImage(b, new[] { r.Location, new PointF(r.Right, r.Y), new PointF(r.X, r.Bottom) }, new RectangleF(0, 0, b.Width, b.Height), GraphicsUnit.Pixel, a);
            }
            g.InterpolationMode = old;
            return true;
        }

        public static bool Face(Graphics g, int character, RectangleF r, float strength) { return Put(g, faces[character], r, strength); }

        public static bool Extra(Graphics g, int n, RectangleF r, float strength) { return Put(g, extras[n], r, strength); }
        public static bool Hint(Graphics g, RectangleF r, float strength) { return hint != null && Put(g, hint.At(0, 1), r, strength); }

        // "time" is in milliseconds and moves the ones that move; 0 for a still picture.
        public static void Draw(Graphics g, Stat s, RectangleF r, int time, double part)
        {
            float x = r.X + r.Width / 2, y = r.Y + r.Height / 2, k = r.Width / 48;   // drawn as if 48 wide
            var old = g.Save();
            switch (s)
            {
                case Stat.Studs:
                    if (Put(g, GoldStud + (time == 0 ? 21 : time / 45 % StudFrames), r, 1)) break;
                    float turn = time == 0 ? 1 : (float)Math.Abs(Math.Cos(time / 450.0));
                    using (var b = new SolidBrush(Color.FromArgb(222, 164, 32))) g.FillEllipse(b, x - 19 * k * turn, y - 19 * k, 38 * k * turn, 38 * k);
                    using (var b = new SolidBrush(Color.FromArgb(250, 204, 70))) g.FillEllipse(b, x - 12 * k * turn, y - 12 * k, 24 * k * turn, 24 * k);
                    break;
                case Stat.Characters:
                    Put(g, Ring, r, 1);
                    var inside = RectangleF.Inflate(r, -r.Width * 0.1f, -r.Height * 0.1f);
                    if (Face(g, time == 0 ? 3 : time / 1500 % faces.Length, inside, 1)) break;
                    using (var b = new SolidBrush(Color.FromArgb(200, 200, 208))) { g.FillEllipse(b, x - 9 * k, y - 18 * k, 18 * k, 18 * k); g.FillPie(b, x - 17 * k, y + 3 * k, 34 * k, 34 * k, 180, 180); }
                    break;
                case Stat.Hints:
                    if (hint != null) { Put(g, hint.At(time, 3000), RectangleF.Inflate(r, -r.Width * 0.03f, -r.Height * 0.03f), 1); break; }
                    using (var f = new Font("Segoe UI", 40 * k, FontStyle.Bold, GraphicsUnit.Pixel)) using (var c = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center }) g.DrawString("?", f, Brushes.White, x, y, c);
                    break;
                case Stat.Episode1: case Stat.Episode2: case Stat.Episode3:
                    Draw(g, Stat.Minikits, r, time, part);
                    using (var f = new Font("Segoe UI", 15 * k, FontStyle.Bold, GraphicsUnit.Pixel)) using (var c = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center }) using (var b = new SolidBrush(Color.FromArgb(0xFE, 0xBE, 0x00)))
                    {
                        g.FillEllipse(b, r.X, r.Bottom - 20 * k, 20 * k, 20 * k);
                        g.DrawString((s - Stat.Episode1 + 1).ToString(), f, Brushes.Black, r.X + 10 * k, r.Bottom - 9.5f * k, c);
                    }
                    break;
                case Stat.Minikits: case Stat.LevelKits:
                    if (minikit != null) { Put(g, minikit.At(time, 3000), r, 1); break; }
                    Canister(g, x, y + (time == 0 ? 0 : (float)Math.Sin(time / 420.0) * 1.6f * k), k, time); break;
                case Stat.SuperKit: if (!Meter(g, x, y, k, time)) Brick(g, x, y, k, time); break;
                case Stat.Levels: Flag(g, x, y, k, time); break;
                case Stat.Extras:
                    if (crate != null) { Put(g, crate.At(time, 5000), r, 1); break; }
                    Star(g, x, y, k, time); break;
                case Stat.Level:
                    using (var n = new Pen(Color.FromArgb(200, 200, 208), 3.5f * k)) g.DrawEllipse(n, x - 18 * k, y - 18 * k, 36 * k, 36 * k);
                    using (var b = new SolidBrush(Color.FromArgb(200, 200, 208))) g.FillPolygon(b, new[] { new PointF(x - 6 * k, y - 10 * k), new PointF(x + 11 * k, y), new PointF(x - 6 * k, y + 10 * k) });
                    break;
                default:                                         // a percentage: a ring that fills up
                    using (var n = new Pen(Color.FromArgb(64, 64, 74), 7 * k)) g.DrawEllipse(n, x - 17 * k, y - 17 * k, 34 * k, 34 * k);
                    if (part > 0) using (var n = new Pen(part >= 1 ? Tracking.Green : Color.FromArgb(0xFE, 0xBE, 0x00), 7 * k)) g.DrawArc(n, x - 17 * k, y - 17 * k, 34 * k, 34 * k, -90, (float)(360 * Math.Min(1, part)));
                    break;
            }
            g.Restore(old);
        }

        // The Jedi meter: a row of studs that light up from left to right, stays full for a moment and starts over.
        static bool Meter(Graphics g, float x, float y, float k, int time)
        {
            if (things == null) return false;
            const int studs = 5; const float step = 7.6f, size = 24;
            float lit = time == 0 ? studs : Math.Min(studs, time % 3200 / 2200f * studs);
            for (int i = 0; i < studs; i++)
            {
                int n = Math.Max(0, Math.Min(MeterSteps - 1, (int)((lit - i) * MeterSteps)));
                Put(g, MeterStud + n, new RectangleF(x + ((i - (studs - 1) / 2f) * step - size * 0.5f) * k, y - size / 2 * k, size * k, size * k), 1);
            }
            return true;
        }

        static void Canister(Graphics g, float x, float y, float k, int time)
        {
            // a white cylinder with a lit window; its stripes move sideways, so it looks like it's turning
            float w = 26 * k, h = 34 * k, l = x - w / 2, t = y - h / 2, e = 8 * k;
            using (var body = new GraphicsPath())
            {
                body.AddArc(l, t - e / 2, w, e, 180, 180); body.AddArc(l, t + h - e / 2, w, e, 0, 180); body.CloseFigure();
                using (var b = new LinearGradientBrush(new RectangleF(l - 1, t, w + 2, h), Color.White, Color.FromArgb(120, 124, 138), 0f)) g.FillPath(b, body);
                var keep = g.Save(); g.SetClip(body, CombineMode.Intersect);
                using (var b = new SolidBrush(Color.FromArgb(70, 190, 255))) g.FillRectangle(b, l, y - 5 * k, w, 10 * k);
                using (var b = new SolidBrush(Color.FromArgb(232, 234, 240)))
                    for (int i = 0; i < 4; i++)
                    {
                        double a = i * Math.PI / 2 + time / 700.0;
                        if (Math.Cos(a) > 0) { float half = (float)Math.Cos(a) * 3.2f * k; g.FillRectangle(b, x + (float)Math.Sin(a) * w / 2 - half, y - 5 * k, half * 2, 10 * k); }
                    }
                using (var n = new Pen(Color.FromArgb(90, 94, 108), 1.6f * k)) { g.DrawLine(n, l, y - 5 * k, l + w, y - 5 * k); g.DrawLine(n, l, y + 5 * k, l + w, y + 5 * k); }
                g.Restore(keep);
                using (var b = new SolidBrush(Color.FromArgb(206, 210, 220))) g.FillEllipse(b, l, t - e / 2, w, e);
                using (var b = new SolidBrush(Color.FromArgb(150, 154, 168))) g.FillEllipse(b, x - 7 * k, t - e / 2 + 1.6f * k, 14 * k, e - 3.2f * k);
            }
        }

        static void Brick(Graphics g, float x, float y, float k, int time)
        {
            Func<float, float, PointF> at = (a, b) => new PointF(x + a * k, y + b * k);
            using (var b = new SolidBrush(Color.FromArgb(255, 214, 84))) g.FillPolygon(b, new[] { at(0, -15), at(20, -5), at(0, 5), at(-20, -5) });
            using (var b = new SolidBrush(Color.FromArgb(232, 176, 36))) g.FillPolygon(b, new[] { at(-20, -5), at(0, 5), at(0, 21), at(-20, 11) });
            using (var b = new SolidBrush(Color.FromArgb(188, 134, 18))) g.FillPolygon(b, new[] { at(20, -5), at(0, 5), at(0, 21), at(20, 11) });
            foreach (var s in new[] { new PointF(0, -10), new PointF(-9.5f, -5.5f), new PointF(9.5f, -5.5f), new PointF(0, -1) })
            {
                using (var b = new SolidBrush(Color.FromArgb(214, 158, 28))) { g.FillEllipse(b, x + (s.X - 5) * k, y + (s.Y - 3) * k, 10 * k, 6 * k); g.FillRectangle(b, x + (s.X - 5) * k, y + (s.Y - 4) * k, 10 * k, 4 * k); }
                using (var b = new SolidBrush(Color.FromArgb(255, 228, 120))) g.FillEllipse(b, x + (s.X - 5) * k, y + (s.Y - 7) * k, 10 * k, 6 * k);
            }
            float glint = time % 2600 / 900f;                    // runs over the front every now and then
            if (time == 0 || glint > 1) return;
            using (var side = new GraphicsPath())
            {
                side.AddPolygon(new[] { at(-20, -5), at(0, 5), at(20, -5), at(20, 11), at(0, 21), at(-20, 11) });
                g.SetClip(side, CombineMode.Intersect);
                using (var b = new SolidBrush(Color.FromArgb(120, 255, 255, 255))) { float m = -28 + 56 * glint; g.FillPolygon(b, new[] { at(m, -8), at(m + 7, -8), at(m + 1, 24), at(m - 6, 24) }); }
            }
        }

        static void Flag(Graphics g, float x, float y, float k, int time)
        {
            using (var n = new Pen(Color.FromArgb(200, 200, 208), 3.4f * k) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawLine(n, x - 15 * k, y - 18 * k, x - 15 * k, y + 19 * k);
            const int across = 5, down = 3;
            Func<int, int, PointF> at = (i, j) => new PointF(x + (-13 + i * 6.6f) * k, y + (-17 + j * 7) * k + (float)Math.Sin(i * 1.1 - time / 260.0) * i * 0.45f * k);
            for (int i = 0; i < across; i++) for (int j = 0; j < down; j++)
                using (var b = new SolidBrush((i + j) % 2 == 0 ? Color.FromArgb(240, 240, 244) : Color.FromArgb(58, 60, 72))) g.FillPolygon(b, new[] { at(i, j), at(i + 1, j), at(i + 1, j + 1), at(i, j + 1) });
        }

        static void Star(Graphics g, float x, float y, float k, int time)
        {
            var p = new PointF[10]; float size = time == 0 ? 20 : 20 + (float)Math.Sin(time / 380.0) * 1.3f;
            for (int i = 0; i < 10; i++) { double a = -Math.PI / 2 + i * Math.PI / 5; float r = (i % 2 == 0 ? size : size * 0.46f) * k; p[i] = new PointF(x + r * (float)Math.Cos(a), y + 1.5f * k + r * (float)Math.Sin(a)); }
            using (var b = new SolidBrush(Color.FromArgb(150, 110, 255))) g.FillPolygon(b, p);
            using (var n = new Pen(Color.FromArgb(206, 188, 255), 2.4f * k) { LineJoin = LineJoin.Round }) g.DrawPolygon(n, p);
        }
    }
}
