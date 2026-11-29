using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MacStyle;

/// <summary>
/// Liquid Glass renkleri. Cam beyaz/koyu bir yüzey değil, arkası görünen şeffaf bir katmandır;
/// yazı rengi arkadaki içeriğe uyar (macOS'taki gibi). Panel açılırken arkasındaki ekran bölgesinin
/// parlaklığı bir kez ölçülür (16×16 piksellik küçültülmüş örnek — maliyeti yok denecek kadar az).
/// </summary>
internal static class GlassPalette
{
    static SolidColorBrush B(uint argb) => new(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb));

    static LinearGradientBrush V(uint top, uint bottom) => new(
        new GradientStopCollection { new(((SolidColorBrush)B(top)).Color, 0), new(((SolidColorBrush)B(bottom)).Color, 1) },
        new Point(0, 0), new Point(0, 1));

    /// <summary>Pencerenin kaynaklarına koyu ya da açık zemin paletini yazar (DynamicResource ile bağlanır).</summary>
    public static void Apply(FrameworkElement w, bool darkBackground, bool translucent)
    {
        var r = w.Resources;
        if (darkBackground)
        {
            r["PanelFg"] = B(0xFFFFFFFF);
            r["PanelSub"] = B(0xB8FFFFFF);
            r["PanelTint"] = translucent ? B(0x1A0C0C10) : B(0xFF2C2C30);
            r["TileFill"] = V(0x24FFFFFF, 0x10FFFFFF);
            r["TileEdge"] = B(0x38FFFFFF);
            r["Subtle"] = B(0x26FFFFFF);
            r["SubtleStrong"] = B(0x40FFFFFF);
            r["Line"] = B(0x2EFFFFFF);
        }
        else
        {
            r["PanelFg"] = B(0xFF1D1D1F);
            r["PanelSub"] = B(0xCC3C3C43);
            r["PanelTint"] = translucent ? B(0x24FFFFFF) : B(0xFFF2F2F4);
            r["TileFill"] = V(0x40FFFFFF, 0x1FFFFFFF);
            r["TileEdge"] = B(0x8CFFFFFF);
            r["Subtle"] = B(0x1A000000);
            r["SubtleStrong"] = B(0x2E000000);
            r["Line"] = B(0x1F000000);
        }
    }

    // ------------------------------------------------------------ Ekran örnekleme
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr dc, int mode);
    [DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr d, int x, int y, int w, int h, IntPtr s, int sx, int sy, int sw, int sh, uint rop);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr d, int x, int y, int w, int h, IntPtr s, int sx, int sy, uint rop);
    [DllImport("gdi32.dll")] static extern int GetDIBits(IntPtr dc, IntPtr bmp, uint start, uint lines, byte[] bits, ref BMI info, uint usage);
    [StructLayout(LayoutKind.Sequential)]
    struct BMI { public int Size, Width, Height; public short Planes, Bits; public int Compression, SizeImage, XPpm, YPpm, ClrUsed, ClrImportant; }
    const uint SRCCOPY = 0x00CC0020, CAPTUREBLT = 0x40000000;

    /// <summary>Ekranın verilen (piksel) bölgesi koyu mu? Hata olursa duvar kağıdı koyu olduğu için true.</summary>
    public static bool IsDark(int x, int y, int w, int h)
    {
        const int N = 16;
        IntPtr screen = GetDC(IntPtr.Zero), mem = IntPtr.Zero, bmp = IntPtr.Zero;
        try
        {
            mem = CreateCompatibleDC(screen);
            bmp = CreateCompatibleBitmap(screen, N, N);
            var old = SelectObject(mem, bmp);
            SetStretchBltMode(mem, 4 /*HALFTONE*/);
            StretchBlt(mem, 0, 0, N, N, screen, x, y, Math.Max(1, w), Math.Max(1, h), SRCCOPY);
            SelectObject(mem, old);
            var info = new BMI { Size = 40, Width = N, Height = -N, Planes = 1, Bits = 32 };
            var px = new byte[N * N * 4];
            if (GetDIBits(mem, bmp, 0, N, px, ref info, 0) == 0) return true;
            double sum = 0;
            for (int i = 0; i < px.Length; i += 4)
                sum += 0.0722 * px[i] + 0.7152 * px[i + 1] + 0.2126 * px[i + 2];
            return sum / (N * N) < 150; // 0..255; açık griler ve üzeri "açık zemin"
        }
        catch { return true; }
        finally
        {
            if (bmp != IntPtr.Zero) DeleteObject(bmp);
            if (mem != IntPtr.Zero) DeleteDC(mem);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    /// <summary>Geliştirme: ekranın bir bölgesini (bulanıklık dahil, gerçekte görüldüğü gibi) PNG'ye kaydeder.</summary>
    public static void CaptureToPng(int x, int y, int w, int h, string file)
    {
        IntPtr screen = GetDC(IntPtr.Zero);
        IntPtr mem = CreateCompatibleDC(screen), bmp = CreateCompatibleBitmap(screen, w, h);
        var old = SelectObject(mem, bmp);
        BitBlt(mem, 0, 0, w, h, screen, x, y, SRCCOPY | CAPTUREBLT);
        SelectObject(mem, old);
        try
        {
            var src = Imaging.CreateBitmapSourceFromHBitmap(bmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(src));
            using var fs = File.Create(file);
            enc.Save(fs);
        }
        finally { DeleteObject(bmp); DeleteDC(mem); ReleaseDC(IntPtr.Zero, screen); }
    }
}
