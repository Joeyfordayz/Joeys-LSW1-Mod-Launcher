// Reads models and pictures out of the game's .nup files and draws the models, turned to any side, into small pictures.
// Everything is found by its name and nothing is changed. What can't be read is left out.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace LswLauncher
{
    // One .nup file: names, materials, objects made of strips of triangles, vertex lists and DDS pictures.
    class NupFile
    {
        readonly byte[] b;
        readonly int[] head = new int[16];
        readonly List<int> pictures = new List<int>();
        readonly Dictionary<string, int> objects = new Dictionary<string, int>();
        readonly Dictionary<int, int> lists = new Dictionary<int, int>();   // where each vertex list is

        int At(int o) { return BitConverter.ToInt32(b, o + 64); }   // addresses in the file don't count its header

        public NupFile(string path)
        {
            b = File.ReadAllBytes(path);
            for (int i = 0; i < 16; i++) head[i] = BitConverter.ToInt32(b, i * 4);
            for (int i = head[2] + 64; i + 128 < b.Length && i < head[5] + 64; i += 4)
                if (b[i] == 'D' && b[i + 1] == 'D' && b[i + 2] == 'S' && b[i + 3] == ' ' && BitConverter.ToInt32(b, i + 4) == 124) pictures.Add(i);
            int v = head[5] + 64, n = BitConverter.ToInt32(b, v);
            for (int i = 0; i < n; i++) lists[BitConverter.ToInt32(b, v + 20 + i * 12) + 1] = v + BitConverter.ToInt32(b, v + 24 + i * 12);
            int table = At(head[6] + 0x14);
            for (int s = head[8]; s < head[10]; s += 0x50)
            {
                int name = At(s + 68) + 64, end = Array.IndexOf(b, (byte)0, name), one = At(s + 64);
                if (one <= 0 || one > b.Length - 132) continue;
                int thing = At(one + 64); if (thing < 0 || thing >= At(head[6] + 0x10)) continue;
                objects[System.Text.Encoding.ASCII.GetString(b, name, end - name)] = At(table + 4 * thing);
            }
        }

        public int PictureCount { get { return pictures.Count; } }
        public Bitmap Picture(int n) { int w, h; var p = Decode(pictures[n], out w, out h); return ToBitmap(p, w, h); }

        int Material(int n) { return At(head[3] + 4 + 4 * n) + 64; }

        public static Bitmap ToBitmap(int[] px, int w, int h)
        {
            var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            var d = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, bmp.PixelFormat);
            Marshal.Copy(px, 0, d.Scan0, px.Length);
            bmp.UnlockBits(d);
            return bmp;
        }

        // DXT3: blocks of 4x4 pixels, 4 bits of alpha for each and then two colors with 2 bits for each to mix them.
        int[] Decode(int at, out int w, out int h)
        {
            h = BitConverter.ToInt32(b, at + 12); w = BitConverter.ToInt32(b, at + 16);
            if (BitConverter.ToInt32(b, at + 84) != 0x33545844 || w < 4 || h < 4 || w > 512 || h > 512 || at + 128 + w * h > b.Length) throw new InvalidDataException();
            var px = new int[w * h]; var c = new int[4, 3];
            for (int y = 0, p = at + 128; y < h; y += 4)
                for (int x = 0; x < w; x += 4, p += 16)
                {
                    ulong alpha = BitConverter.ToUInt64(b, p); uint pick = BitConverter.ToUInt32(b, p + 12);
                    for (int k = 0; k < 2; k++) { int v = BitConverter.ToUInt16(b, p + 8 + k * 2); c[k, 0] = (v >> 11) * 255 / 31; c[k, 1] = (v >> 5 & 63) * 255 / 63; c[k, 2] = (v & 31) * 255 / 31; }
                    for (int k = 0; k < 3; k++) { c[2, k] = (2 * c[0, k] + c[1, k]) / 3; c[3, k] = (c[0, k] + 2 * c[1, k]) / 3; }
                    for (int i = 0; i < 16; i++)
                    {
                        int q = (int)(pick >> i * 2 & 3), a = (int)(alpha >> i * 4 & 15) * 17;
                        px[(y + i / 4) * w + x + i % 4] = a << 24 | c[q, 0] << 16 | c[q, 1] << 8 | c[q, 2];
                    }
                }
            return px;
        }

        public Model Load(string name)
        {
            int o; if (!objects.TryGetValue(name, out o)) return null;
            var m = new Model();
            for (int part = At(o + 12), left = 64; part != 0 && left > 0; part = At(part), left--)
            {
                int count = At(part + 20), at = lists[At(part + 28)], mat = Material(At(part + 8)), t = BitConverter.ToInt16(b, mat + 0x78);
                var p = new Model.Part { V = new float[count * 8] };
                for (int i = 0; i < count; i++)                  // place, normal, color (not used), place in the picture
                    for (int k = 0; k < 8; k++) p.V[i * 8 + k] = BitConverter.ToSingle(b, at + i * 36 + (k < 6 ? k * 4 : k * 4 + 4));
                for (int k = 0; k < 3; k++) p.Color[k] = BitConverter.ToSingle(b, mat + 0x54 + k * 4);
                if (t != -1) p.Picture = Decode(pictures[t & 0x7FFF], out p.W, out p.H);
                var tri = new List<int>();
                for (int strip = At(part + 48), more = 256; strip != 0 && more > 0; strip = At(strip), more--)
                {
                    if (At(strip + 4) != 6) continue;
                    int n = At(strip + 8) & 0xFFFF, ix = At(strip + 12) + 64;
                    for (int i = 0; i + 2 < n; i++)
                    {
                        int x = BitConverter.ToUInt16(b, ix + i * 2), y = BitConverter.ToUInt16(b, ix + i * 2 + 2), z = BitConverter.ToUInt16(b, ix + i * 2 + 4);
                        if (x == y || y == z || x == z || x >= count || y >= count || z >= count) continue;
                        tri.Add(x); tri.Add(y); tri.Add(z);
                    }
                }
                p.Tri = tri.ToArray();
                m.Parts.Add(p);
            }
            m.Measure();
            return m;
        }
    }

    class Model
    {
        public class Part { public float[] V; public int[] Tri, Picture; public int W, H; public readonly float[] Color = new float[3]; }
        public readonly List<Part> Parts = new List<Part>();
        float cx, cy, cz, round, tall;                           // its middle, and how far it reaches from there

        public void Measure()
        {
            var lo = new[] { 1e9f, 1e9f, 1e9f }; var hi = new[] { -1e9f, -1e9f, -1e9f };
            foreach (var p in Parts) for (int i = 0; i < p.V.Length; i++) if (i % 8 < 3) { lo[i % 8] = Math.Min(lo[i % 8], p.V[i]); hi[i % 8] = Math.Max(hi[i % 8], p.V[i]); }
            cx = (lo[0] + hi[0]) / 2; cy = (lo[1] + hi[1]) / 2; cz = (lo[2] + hi[2]) / 2; tall = (hi[1] - lo[1]) / 2;
            foreach (var p in Parts) for (int i = 0; i < p.V.Length; i += 8) round = Math.Max(round, (float)Math.Sqrt((p.V[i] - cx) * (p.V[i] - cx) + (p.V[i + 2] - cz) * (p.V[i + 2] - cz)));
        }

        // Turned around itself and seen from a bit above, both in radians. The size stays the same from every side.
        public Bitmap Draw(int size, double turn, double above)
        {
            int n = size * 2;                                    // twice as big, then made smaller for smooth edges
            var px = new int[n * n]; var depth = new float[n * n];
            for (int i = 0; i < depth.Length; i++) depth[i] = 1e9f;
            float ct = (float)Math.Cos(turn), st = (float)Math.Sin(turn), ca = (float)Math.Cos(above), sa = (float)Math.Sin(above);
            float k = n * 0.49f / Math.Max(round, tall * ca + round * sa), eps = round * 0.004f;
            foreach (var p in Parts)
            {
                int c = p.V.Length / 8; float[] X = new float[c], Y = new float[c], Z = new float[c], L = new float[c];
                for (int i = 0; i < c; i++)
                {
                    float x = p.V[i * 8] - cx, y = p.V[i * 8 + 1] - cy, z = p.V[i * 8 + 2] - cz, a = ct * x + st * z, d = ct * z - st * x;
                    X[i] = n / 2f + a * k; Y[i] = n / 2f - (ca * y + sa * d) * k; Z[i] = ca * d - sa * y;
                    float nx = p.V[i * 8 + 3], ny = p.V[i * 8 + 4], nz = p.V[i * 8 + 5], na = ct * nx + st * nz, nd = ct * nz - st * nx;
                    float up = ca * ny + sa * nd, to = ca * nd - sa * ny;
                    L[i] = 0.55f + 0.62f * Math.Max(0, -0.38f * na + 0.6f * up - 0.7f * to);
                }
                for (int t = 0; t < p.Tri.Length; t += 3)
                {
                    int i0 = p.Tri[t], i1 = p.Tri[t + 1], i2 = p.Tri[t + 2];
                    float x0 = X[i0], y0 = Y[i0], ax = X[i1] - x0, ay = Y[i1] - y0, bx = X[i2] - x0, by = Y[i2] - y0, area = ax * by - bx * ay;
                    if (Math.Abs(area) < 1e-6f) continue;
                    int left = Math.Max(0, (int)Math.Min(x0, Math.Min(X[i1], X[i2]))), right = Math.Min(n - 1, (int)Math.Max(x0, Math.Max(X[i1], X[i2])) + 1);
                    int top = Math.Max(0, (int)Math.Min(y0, Math.Min(Y[i1], Y[i2]))), bottom = Math.Min(n - 1, (int)Math.Max(y0, Math.Max(Y[i1], Y[i2])) + 1);
                    for (int y = top; y <= bottom; y++)
                        for (int x = left; x <= right; x++)
                        {
                            float dx = x + 0.5f - x0, dy = y + 0.5f - y0, u = (dx * by - bx * dy) / area, v = (ax * dy - dx * ay) / area, w = 1 - u - v;
                            if (u < 0 || v < 0 || w < 0) continue;
                            float z = w * Z[i0] + u * Z[i1] + v * Z[i2]; int at = y * n + x;
                            if (z >= depth[at] - eps) continue;
                            float r = p.Color[0], g = p.Color[1], b = p.Color[2], light = w * L[i0] + u * L[i1] + v * L[i2];
                            if (p.Picture != null)
                            {
                                float s = w * p.V[i0 * 8 + 6] + u * p.V[i1 * 8 + 6] + v * p.V[i2 * 8 + 6], q = w * p.V[i0 * 8 + 7] + u * p.V[i1 * 8 + 7] + v * p.V[i2 * 8 + 7];
                                s -= (float)Math.Floor(s); q -= (float)Math.Floor(q);
                                int c4 = p.Picture[Math.Min(p.H - 1, (int)(q * p.H)) * p.W + Math.Min(p.W - 1, (int)(s * p.W))];
                                if ((uint)c4 >> 24 < 128) continue;
                                r *= (c4 >> 16 & 255) / 255f; g *= (c4 >> 8 & 255) / 255f; b *= (c4 & 255) / 255f;
                            }
                            depth[at] = z;
                            px[at] = 255 << 24 | (int)Math.Min(255, r * light * 255) << 16 | (int)Math.Min(255, g * light * 255) << 8 | (int)Math.Min(255, b * light * 255);
                        }
                }
            }
            var small = new int[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    int a = 0, r = 0, g = 0, b = 0;
                    for (int i = 0; i < 4; i++) { int c = px[(y * 2 + i / 2) * n + x * 2 + i % 2]; if (c == 0) continue; a++; r += c >> 16 & 255; g += c >> 8 & 255; b += c & 255; }
                    if (a > 0) small[y * size + x] = a * 255 / 4 << 24 | r / a << 16 | g / a << 8 | b / a;
                }
            return NupFile.ToBitmap(small, size, size);
        }
    }
}
