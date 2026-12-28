// Original macOS-flavoured wallpapers, computed per pixel (no source images, no dependencies).
// Usage (PowerShell): Add-Type -Path tools\MacWalls.cs -ReferencedAssemblies System.Drawing; [MacWalls]::Run('MacStyle\Wallpapers', 2880, 1800)
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

public static class MacWalls
{
    struct V
    {
        public double R, G, B;
        public V(double r, double g, double b) { R = r; G = g; B = b; }
        public static V operator *(V a, double k) { return new V(a.R * k, a.G * k, a.B * k); }
        public static V operator +(V a, V b) { return new V(a.R + b.R, a.G + b.G, a.B + b.B); }
    }
    static V C(int rgb) { return new V((rgb >> 16 & 255) / 255.0, (rgb >> 8 & 255) / 255.0, (rgb & 255) / 255.0); }
    static V Mix(V a, V b, double t) { t = t < 0 ? 0 : t > 1 ? 1 : t; return a * (1 - t) + b * t; }
    static double Smooth(double a, double b, double x) { double t = (x - a) / (b - a); t = t < 0 ? 0 : t > 1 ? 1 : t; return t * t * (3 - 2 * t); }
    static double Sin(double t) { return Math.Sin(2 * Math.PI * t); }
    static double Hash(int x, int y) { unchecked { uint h = (uint)(x * 374761393 + y * 668265263); h = (h ^ (h >> 13)) * 1274126177; return ((h ^ (h >> 16)) & 0xFFFF) / 65535.0; } }

    /// One sheet of folded colour: crest curve, colours left/right at the crest and deep below it.
    class Sheet
    {
        public double Y, Slope, A1, F1, P1, A2, F2, P2, Depth;
        public V L, R, DL, DR;
        public double Crest(double x) { return Y + Slope * (x - 0.5) + A1 * Sin(F1 * x + P1) + A2 * Sin(F2 * x + P2); }
    }
    static Sheet S(double y, double slope, double a1, double f1, double p1, double a2, double f2, double p2, double depth, int l, int r, int dl, int dr)
    {
        return new Sheet { Y = y, Slope = slope, A1 = a1, F1 = f1, P1 = p1, A2 = a2, F2 = f2, P2 = p2, Depth = depth, L = C(l), R = C(r), DL = C(dl), DR = C(dr) };
    }

    static V Sheets(double x, double y, V sky, Sheet[] all, double shadow, double shine)
    {
        V c = sky;
        const double e = 0.0004;
        foreach (var s in all)
        {
            double crest = s.Crest(x), grad = (s.Crest(x + 0.001) - s.Crest(x - 0.001)) / 0.002 / 1.6;
            double d = (y - crest) / Math.Sqrt(1 + grad * grad); // distance to the fold, not just vertical
            if (d < 0) c = c * (1 - shadow * Math.Exp(d / 0.035) - shadow * 0.5 * Math.Exp(d / 0.12)); // the sheet in front shades the one behind
            double t = d / s.Depth;
            V fill = Mix(Mix(s.L, s.R, Smooth(0, 1, x)), Mix(s.DL, s.DR, Smooth(0, 1, x)), Smooth(0, 1, t));
            fill = fill + new V(1, 0.96, 0.98) * (shine * Math.Exp(-Math.Max(0, d) / 0.012) + shine * 0.6 * Math.Exp(-Math.Max(0, d) / 0.05));
            c = Mix(c, fill, Smooth(-e, e, d));
        }
        return c;
    }

    // ---------------------------------------------------------------- Scenes (x, y in 0..1)
    static readonly Sheet[] coast =
    {
        S(0.30, -0.30, 0.10, 0.75, 0.10, 0.02, 1.9, 0.3, 0.40, 0xFF9A5A, 0xFF5E7E, 0xE8395F, 0xB3246E),
        S(0.46, -0.22, 0.12, 0.80, 0.42, 0.02, 1.7, 0.1, 0.36, 0xFF5470, 0xE23A8C, 0xA41E78, 0x6A1C8A),
        S(0.62,  0.16, 0.11, 0.70, 0.80, 0.02, 2.1, 0.6, 0.34, 0x7A3BD8, 0x4F62F2, 0x3A1E9C, 0x1F2FA8),
        S(0.78,  0.10, 0.09, 0.85, 0.15, 0.02, 1.8, 0.8, 0.30, 0x2F7DF6, 0x35B6FF, 0x143CA8, 0x0E56B8),
        S(0.93, -0.06, 0.06, 0.90, 0.55, 0.01, 2.3, 0.2, 0.22, 0x0F3E9E, 0x1673C8, 0x07184E, 0x082A66),
    };
    static V Coast(double x, double y) { return Sheets(x, y, Mix(Mix(C(0x4F8DF0), C(0xFFC58A), Smooth(0, 1, 1 - x)), C(0xFFB08A), Smooth(0.0, 0.5, y)), coast, 0.30, 0.13); }

    static readonly Sheet[] coastNight = coast.Select(s => new Sheet { Y = s.Y, Slope = s.Slope, A1 = s.A1, F1 = s.F1, P1 = s.P1, A2 = s.A2, F2 = s.F2, P2 = s.P2, Depth = s.Depth,
        L = Night(s.L), R = Night(s.R), DL = Night(s.DL) * 0.55, DR = Night(s.DR) * 0.55 }).ToArray();
    static V Night(V c) { return Mix(c * 0.60, new V(0.05, 0.07, 0.24), 0.35); }
    static V CoastNight(double x, double y) { return Sheets(x, y, Mix(C(0x070A20), C(0x2A1748), Smooth(0, 0.6, y)), coastNight, 0.45, 0.07); }

    // Dynamic wallpaper: the same coast in morning mist and in evening light
    static V CoastMorning(double x, double y) { V c = Coast(x, y); return Mix(new V(1 - (1 - c.R) * 0.72, 1 - (1 - c.G) * 0.70, 1 - (1 - c.B) * 0.74), new V(1.0, 0.90, 0.86), 0.16 + 0.14 * (1 - y)); }
    static V CoastEvening(double x, double y) { V c = Coast(x, y); return Mix(new V(c.R * 0.86, c.G * 0.56, c.B * 0.70), new V(0.42, 0.12, 0.34), 0.20 + 0.10 * y); }

    static readonly Sheet[] canyon =
    {
        S(0.24,  0.34, 0.08, 0.70, 0.25, 0.015, 1.8, 0.5, 0.42, 0xFFB3D1, 0xF58AC8, 0xE86AB8, 0xB858D0),
        S(0.40,  0.26, 0.10, 0.75, 0.62, 0.015, 2.0, 0.2, 0.38, 0xF07CC4, 0xC46AE8, 0xB04AC8, 0x7A44D0),
        S(0.57, -0.14, 0.10, 0.80, 0.95, 0.015, 1.7, 0.7, 0.34, 0xC45CE0, 0x8A5CF0, 0x7838C0, 0x4A34B8),
        S(0.74, -0.18, 0.08, 0.72, 0.30, 0.015, 2.2, 0.4, 0.32, 0x8448E0, 0x5A4CE8, 0x4424A0, 0x2C2490),
        S(0.90,  0.08, 0.06, 0.95, 0.70, 0.010, 2.0, 0.9, 0.24, 0x4A2CB4, 0x3A34C0, 0x1C1060, 0x181660),
    };
    static V Canyon(double x, double y) { return Sheets(x, y, Mix(C(0xFFE3EC), C(0xFFC2DA), Smooth(0, 0.45, y)), canyon, 0.24, 0.14); }

    /// Soft petals opening from the bottom centre over a blue ground.
    static V Bloom(double x, double y)
    {
        double px = (x - 0.5) * 1.6, py = 1.12 - y;
        V c = Mix(Mix(C(0x8FC3F2), C(0x3F7FD8), Smooth(0, 1, y)), C(0xE9F3FF), 0.55 * Math.Exp(-((px * px) / 0.5 + (py - 1.0) * (py - 1.0) / 0.08)));
        for (int ring = 0; ring < 4; ring++)
        {
            double len = 1.02 - ring * 0.19;
            int n = 5 - (ring & 1);
            // outer petals first, the middle one of each ring last (on top)
            for (int k = 0; k < n; k++)
            {
                int i = (k & 1) == 0 ? k / 2 : n - 1 - k / 2;
                double a = (i - (n - 1) / 2.0) * (0.46 - ring * 0.02);
                double ca = Math.Cos(a), sa = Math.Sin(a);
                double u = px * ca - py * sa, v = px * sa + py * ca; // v along the petal
                double t = v / len;
                double bend = 0.035 * Math.Sin(t * 3.0 + i * 1.7 + ring);
                double half = 0.235 * (1 - ring * 0.10) * Math.Pow(Math.Max(0, Math.Sin(Math.PI * Math.Min(1, Math.Max(0, t * 0.94 + 0.03)))), 0.62);
                double d = half - Math.Abs(u - bend);
                if (t <= 0 || t >= 1.03) d = -1;
                if (d < 0) { if (d > -0.2 && t > 0) c = c * (1 - 0.26 * Math.Exp(d / 0.022) * (1 - Smooth(0.86, 1.02, t))); continue; }
                V baseC = Mix(C(0xD9361E), C(0xFF7A1F), Smooth(0.05, 0.62, t));
                V col = Mix(baseC, C(0xFFC36B), Smooth(0.55, 1.0, t));
                double side = (u - bend) / Math.Max(1e-4, half);
                col = col * (0.80 + 0.24 * Smooth(-1, 0.9, -side * Math.Cos(a) + 0.2));
                col = col + new V(1, 0.85, 0.65) * (0.22 * Math.Exp(-d / 0.008) + 0.10 * Math.Exp(-Math.Abs(side) * 6));
                c = Mix(c, col, Smooth(0, 0.0012, d));
            }
        }
        return c;
    }

    static double Ridge(double x, double seed, double rough)
    {
        double v = 0, a = 1, f = 1.3;
        for (int o = 0; o < 7; o++)
        {
            double p = x * f + seed * (o + 1.7); int i = (int)Math.Floor(p); double t = p - i; t = t * t * (3 - 2 * t);
            int s = (int)(seed * 97) + o * 13;
            v += a * (Hash(i, s) * (1 - t) + Hash(i + 1, s) * t); a *= rough; f *= 2.05;
        }
        return v;
    }

    /// Lake at dawn: mountain ranges fading into haze and mirrored in still water.
    static V Lake(double x, double y)
    {
        const double shore = 0.62;
        bool water = y > shore;
        double depth = y - shore, yy = y, xx = x;
        if (water)
        {
            yy = shore - depth * 0.92;
            xx += 0.0035 * Smooth(0, 0.35, depth) * Math.Sin(y * 420 + 3 * Math.Sin(x * 9)) * Math.Exp(-0.2 / (depth + 0.05));
        }
        V c = Mix(Mix(C(0x2F6FC4), C(0x8FC4EE), Smooth(0, 0.36, yy)), C(0xFFE0C2), Smooth(0.24, 0.60, yy));
        c = c + new V(1, 0.75, 0.45) * (0.30 * Math.Exp(-((xx - 0.66) * (xx - 0.66) / 0.03 + (yy - 0.50) * (yy - 0.50) / 0.012)));
        int[] tint = { 0xA9BFE0, 0x7F9FCF, 0x4F78B0, 0x274D7E };
        double[] height = { 0.27, 0.34, 0.42, 0.52 }, amp = { 0.17, 0.15, 0.12, 0.08 }, seed = { 3.1, 7.7, 12.3, 19.9 };
        for (int i = 0; i < 4; i++)
        {
            double top = height[i] + amp[i] * (1.0 - Ridge(xx * (1.4 + i * 0.35), seed[i], 0.46) / 1.0) * 0.9;
            double d = yy - top;
            V m = Mix(C(tint[i]), C(0xF3D9CC), (0.62 - i * 0.15) * Smooth(0, 0.30, d));
            double slope = Ridge((xx + 0.004) * (1.4 + i * 0.35), seed[i], 0.46) - Ridge((xx - 0.004) * (1.4 + i * 0.35), seed[i], 0.46);
            m = m * (1 + 0.55 * Math.Max(-0.35, Math.Min(0.35, -slope)) * Math.Exp(-Math.Max(0, d) / 0.10));
            c = Mix(c, m, Smooth(-0.0006, 0.0006, d));
        }
        if (water)
        {
            c = Mix(c, C(0x123A66), 0.18 + 0.50 * Smooth(0, 0.42, depth));
            c = c + new V(0.8, 0.9, 1) * (0.16 * Math.Exp(-depth / 0.004));
        }
        return c;
    }

    static readonly Sheet[] meadow =
    {
        S(0.50,  0.05, 0.030, 0.9, 0.10, 0.012, 2.3, 0.4, 0.20, 0x9CC6A8, 0xB4D6A0, 0x6FA888, 0x88BC78),
        S(0.58, -0.10, 0.045, 0.7, 0.55, 0.012, 1.9, 0.2, 0.24, 0x8CC86A, 0xC6E06C, 0x4C9850, 0x74B048),
        S(0.69,  0.14, 0.050, 0.6, 0.85, 0.012, 2.1, 0.6, 0.28, 0x66B84C, 0xA4D848, 0x2C7C3C, 0x4C9A34),
        S(0.84, -0.12, 0.045, 0.8, 0.30, 0.010, 2.6, 0.1, 0.28, 0x3C9A40, 0x78C03C, 0x145428, 0x2A7426),
    };
    /// Rolling green hills; fine contour rows follow each hill like a mown field.
    static V Meadow(double x, double y)
    {
        V sky = Mix(Mix(C(0x2E86DE), C(0x9BD4F7), Smooth(0, 0.42, y)), C(0xFFF1D6), Smooth(0.30, 0.56, y));
        V c = Sheets(x, y, sky, meadow, 0.13, 0.10);
        for (int i = meadow.Length - 1; i >= 1; i--)
        {
            double d = y - meadow[i].Crest(x);
            if (d < 0) continue;
            double row = d + 0.05 * Sin(x * 0.8 + i * 0.3) + 0.12 * (x - 0.5) * (i % 2 == 0 ? 1 : -1);
            double freq = 60 - i * 10;
            c = c * (1 + 0.045 * Math.Sin(2 * Math.PI * row * freq) * Smooth(0.005, 0.05, d));
            break;
        }
        return c;
    }

    // ---------------------------------------------------------------- Output
    static void Render(string file, int w, int h, Func<double, double, V> f)
    {
        var px = new byte[w * h * 4];
        Parallel.For(0, h, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) }, y =>
        {
            for (int x = 0; x < w; x++)
            {
                V c = f((x + 0.25) / w, (y + 0.25) / h) + f((x + 0.75) / w, (y + 0.75) / h); // 2 samples: smooth edges
                double n = (Hash(x, y) - 0.5) * 2.2; // dither, otherwise large gradients show bands
                int o = (y * w + x) * 4;
                px[o] = B(c.B * 127.5 + n); px[o + 1] = B(c.G * 127.5 + n); px[o + 2] = B(c.R * 127.5 + n); px[o + 3] = 255;
            }
        });
        using (var bmp = new Bitmap(w, h, PixelFormat.Format32bppRgb))
        {
            var d = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
            Marshal.Copy(px, 0, d.Scan0, px.Length);
            bmp.UnlockBits(d);
            var p = new EncoderParameters(1);
            p.Param[0] = new EncoderParameter(Encoder.Quality, 93L);
            bmp.Save(file, ImageCodecInfo.GetImageEncoders().First(e => e.MimeType == "image/jpeg"), p);
        }
    }
    static byte B(double v) { return v < 0 ? (byte)0 : v > 255 ? (byte)255 : (byte)v; }

    public static void RunDynamic(string dir, int w, int h)
    {
        Render(Path.Combine(dir, "kiyi-dalgasi-sabah.jpg"), w, h, CoastMorning);
        Render(Path.Combine(dir, "kiyi-dalgasi-aksam.jpg"), w, h, CoastEvening);
    }

    public static void Run(string dir, int w, int h)
    {
        Render(Path.Combine(dir, "kiyi-dalgasi.jpg"), w, h, Coast);
        Render(Path.Combine(dir, "kiyi-dalgasi-gece.jpg"), w, h, CoastNight);
        RunDynamic(dir, w, h);
        Render(Path.Combine(dir, "pembe-kanyon.jpg"), w, h, Canyon);
        Render(Path.Combine(dir, "turuncu-cicek.jpg"), w, h, Bloom);
        Render(Path.Combine(dir, "dag-golu.jpg"), w, h, Lake);
        Render(Path.Combine(dir, "yesil-tepeler.jpg"), w, h, Meadow);
    }
}
