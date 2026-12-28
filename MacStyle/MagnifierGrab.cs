using System.Runtime.InteropServices;
using System.Windows.Threading;
using static MacStyle.Native;

namespace MacStyle;

/// <summary>
/// Belirli pencereleri içermeyen ekran kopyası (Windows Büyüteç arabirimi). Windows 10, saydam (katmanlı) pencerelerde
/// WDA_EXCLUDEFROMCAPTURE işaretini reddeder; Dock, paneller ve menüler hep böyledir. Büyüteç penceresi gizlidir,
/// ekranda hiçbir şey görünmez. Bütün çağrılar kendi iş parçacığında yapılır.
/// </summary>
internal static class MagnifierGrab
{
    [StructLayout(LayoutKind.Sequential)]
    struct Header { public uint Width, Height; public Guid Format; public uint Stride, Offset; public UIntPtr Size; }

    [return: MarshalAs(UnmanagedType.Bool)]
    delegate bool Scaling(IntPtr hwnd, IntPtr src, Header srcHeader, IntPtr dest, Header destHeader, RECT unclipped, RECT clipped, IntPtr dirty);

    [DllImport("magnification.dll")] static extern bool MagInitialize();
    [DllImport("magnification.dll")] static extern bool MagSetWindowSource(IntPtr hwnd, RECT rect);
    [DllImport("magnification.dll")] static extern bool MagSetWindowFilterList(IntPtr hwnd, uint mode, int count, IntPtr[] list);
    [DllImport("magnification.dll")] static extern bool MagSetImageScalingCallback(IntPtr hwnd, Scaling cb);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "CreateWindowExW")]
    static extern IntPtr CreateWindow(uint ex, string cls, string? title, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);

    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr h);

    static Dispatcher? thread;
    static bool failed;
    static IntPtr host, mag;
    static readonly Scaling callback = OnImage; // GC'ye karşı tutulur
    static byte[]? result;
    static int outW, outH, inX, inY, inW, inH, screenW, screenH;

    /// <summary>Bölgenin <paramref name="tw"/>×<paramref name="th"/> boyutuna küçültülmüş BGRA kopyası; olmazsa null.</summary>
    public static byte[]? Grab(IntPtr[] exclude, int x, int y, int w, int h, int tw, int th)
    {
        if (failed) return null;
        thread ??= StartThread();
        // Süre sınırı: DWM yanıt vermezse arayüz kilitlenmesin
        try { return thread.Invoke(() => OnThread(exclude, x, y, w, h, tw, th), DispatcherPriority.Send, CancellationToken.None, TimeSpan.FromMilliseconds(500)); }
        catch (TimeoutException) { return null; }
    }

    static Dispatcher StartThread()
    {
        var ready = new TaskCompletionSource<Dispatcher>();
        var t = new Thread(() =>
        {
            var d = Dispatcher.CurrentDispatcher;
            ready.SetResult(d);
            Dispatcher.Run();
        }) { IsBackground = true, Name = "MagnifierGrab" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        return ready.Task.Result;
    }

    static byte[]? OnThread(IntPtr[] exclude, int x, int y, int w, int h, int tw, int th)
    {
        try
        {
            // Kaynak hep bütün ekrandır, istenen bölge geri çağrıda kesilir: boyutu değişen kaynakta
            // Magnification.dll eski boyuttaki belleğin dışına taşıp programı çökertiyor.
            int sw = GetSystemMetrics(SM_CXSCREEN), sh = GetSystemMetrics(SM_CYSCREEN);
            if (sw != screenW || sh != screenH)
            {
                if (host != IntPtr.Zero) DestroyWindow(host); // çözünürlük değişti
                host = mag = IntPtr.Zero;
                screenW = sw; screenH = sh;
            }
            if (mag == IntPtr.Zero && !Create()) { failed = true; return null; }
            if (!MagSetWindowFilterList(mag, 0 /*EXCLUDE*/, exclude.Length, exclude)) return null;
            outW = tw; outH = th; inX = x; inY = y; inW = w; inH = h; result = null;
            // Geri çağrı bu çağrı dönmeden gelir
            return MagSetWindowSource(mag, new RECT { Left = 0, Top = 0, Right = sw, Bottom = sh }) ? result : null;
        }
        catch (Exception ex) { App.Log(ex); failed = true; return null; }
    }

    static bool Create()
    {
        if (!MagInitialize()) return false;
        host = CreateWindow(0x80000 | 0x20 | 0x80 | 0x08000000 /*LAYERED|TRANSPARENT|TOOLWINDOW|NOACTIVATE*/, "Static", null, 0x80000000 /*POPUP*/, 0, 0, screenW, screenH, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (host == IntPtr.Zero) return false;
        SetLayeredWindowAttributes(host, 0, 255, 2);
        mag = CreateWindow(0, "Magnifier", null, 0x50000000 /*CHILD|VISIBLE*/, 0, 0, screenW, screenH, host, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        return mag != IntPtr.Zero && MagSetImageScalingCallback(mag, callback);
    }

    static unsafe bool OnImage(IntPtr hwnd, IntPtr src, Header s, IntPtr dest, Header d, RECT unclipped, RECT clipped, IntPtr dirty)
    {
        if (src == IntPtr.Zero || s.Stride < s.Width * 4 || inX < 0 || inY < 0 || inX + inW > s.Width || inY + inH > s.Height) return false;
        var px = new byte[outW * outH * 4];
        byte* from = (byte*)src + s.Offset;
        fixed (byte* to = px)
            for (int y = 0; y < outH; y++)
            {
                uint* row = (uint*)(from + (inY + (long)((y + 0.5) * inH / outH)) * s.Stride);
                uint* o = (uint*)to + y * outW;
                for (int x = 0; x < outW; x++) o[x] = row[inX + (int)((x + 0.5) * inW / outW)] | 0xFF000000;
            }
        result = px;
        return true;
    }
}
