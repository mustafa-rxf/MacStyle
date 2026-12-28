using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using static MacStyle.Native;

namespace MacStyle;

/// <summary>
/// macOS'un Genie efekti: küçülen pencere bir huni gibi bükülerek Dock'taki simgesine akar, simgeye tıklayınca geri çıkar.
/// Pencerenin görüntüsü fare "küçült" düğmesine basınca alınır; animasyon kendi iş parçacığında, WPF'siz çizilir.
/// Çalışamadığı her durumda (yönetici penceresi, ikinci ekran, düğmesini kendi çizen programlar) Windows'un kendi
/// küçültmesi olduğu gibi kalır.
/// </summary>
internal static unsafe class Genie
{
    [StructLayout(LayoutKind.Sequential)] struct BLEND { public byte Op, Flags, Alpha, Format; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "CreateWindowExW")]
    static extern IntPtr CreateWindow(uint ex, string cls, string? title, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr h, IntPtr screen, ref POINT dst, ref SIZE size, IntPtr src, ref POINT srcPt, uint key, ref BLEND blend, uint flags);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFO bi, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("dwmapi.dll")] static extern int DwmFlush();
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT r, int size);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flags);
    [DllImport("user32.dll")] static extern bool IsHungAppWindow(IntPtr h);

    /// <summary>Pencerenin görüntüsü (küçültüldükçe bozulmasın diye yarı yarıya küçülen kopyalarıyla).</summary>
    internal sealed class Shot
    {
        public IntPtr Window; public int X, Y, W, H;
        public readonly List<(int[] Px, int W, int H)> Mips = new();
    }

    static readonly List<Shot> kept = new(); // küçültülmüş pencerelerin son görüntüsü: geri açılışta kullanılır
    static int busy;
    static Task<Shot?>? pressed;

    public static bool Enabled => App.Config is { Genie: true, LowPower: false } && !App.EnergySaver && !App.IsFullscreen;
    /// <summary>Test için: son animasyonun kare sayısı ve süresi.</summary>
    internal static (int Frames, double Ms) Last;

    // ---------------------------------------------------------------- Pencerenin kendi "küçült" düğmesi
    /// <summary>Fare kancasından (kendi iş parçacığı): hemen dönmeli, iş arka planda yapılır.</summary>
    public static void OnMouse(bool down, POINT p)
    {
        if (down)
        {
            pressed = null;
            if (!Enabled || busy != 0) return;
            var root = GetAncestor(WindowFromPoint(p), 2);
            App.Perf($"genie tıklama {p.X},{p.Y} {ClassName(root)}");
            if (root == IntPtr.Zero || !GetWindowRect(root, out var r) || p.Y > r.Top + 64 || p.X < r.Right - 320 || WindowTracker.IsOwn(root)) return;
            pressed = Task.Run(() => OnMinimizeButton(root, p) ? Prepare(root) : null);
        }
        else if (pressed is { } t)
        {
            pressed = null;
            // Tıklama pencereye, görüntüsü ekrana konduktan sonra ulaşsın (arada boşluk görünmesin); en çok 120 ms bekler
            var ready = new ManualResetEventSlim();
            Task.Run(() =>
            {
                Shot? s = null;
                try { s = t.Result; if (s != null && OnMinimizeButton(s.Window, p)) Play(s, null, () => IsIconic(s.Window), shown: ready.Set); }
                catch (Exception ex) { App.Log(ex); }
                finally { ready.Set(); if (s != null) Transitions(s.Window, true); }
            });
            ready.Wait(120);
        }
    }

    static bool OnMinimizeButton(IntPtr h, POINT p)
    {
        var ok = SendMessageTimeout(h, 0x84 /*WM_NCHITTEST*/, IntPtr.Zero, (IntPtr)((p.Y << 16) | (p.X & 0xFFFF)), 2 /*ABORTIFHUNG*/, 80, out var hit);
        App.Perf($"genie düğme? {ClassName(h)} yanıt {ok} yer {hit}");
        if (ok == IntPtr.Zero) return false; // yönetici penceresi ya da yanıt vermiyor
        if ((int)hit == 8 /*HTMINBUTTON*/) return true;
        // Standart çerçevede düğmeleri Windows'un kendisi çizer, pencere "başlık" der: yerleri DWM'den (üç düğmenin en soldaki)
        if ((int)hit != 2 /*HTCAPTION*/ || ((long)GetWindowLongPtr(h, -16) & 0x20000 /*WS_MINIMIZEBOX*/) == 0) return false;
        if (DwmGetWindowAttribute(h, 5 /*CAPTION_BUTTON_BOUNDS*/, out RECT b, 16) != 0 || !GetWindowRect(h, out var w)) return false;
        App.Perf($"genie düğmeler {b.Left}-{b.Right}, {b.Top}-{b.Bottom}, pencere {w.Left},{w.Top}");
        int x = p.X - w.Left, y = p.Y - w.Top;
        return x >= b.Left && x < b.Left + (b.Right - b.Left) / 3 && y >= b.Top && y < b.Bottom;
    }

    // ---------------------------------------------------------------- Dock'tan
    public static void Minimize(IntPtr h)
    {
        if (!Enabled || busy != 0) { ShowWindow(h, SW_MINIMIZE); return; }
        Task.Run(() =>
        {
            try
            {
                if (Prepare(h) is not { } s) { ShowWindowAsync(h, SW_MINIMIZE); return; }
                if (!Play(s, () => ShowWindowAsync(h, SW_MINIMIZE), () => IsIconic(h)) && !IsIconic(h)) ShowWindowAsync(h, SW_MINIMIZE);
                Transitions(h, true);
            }
            catch (Exception ex) { App.Log(ex); ShowWindowAsync(h, SW_MINIMIZE); }
        });
    }

    /// <summary>Küçültülmüş pencereyi Dock'tan geri çıkarır. Görüntüsü yoksa false: normal açılmalı.</summary>
    public static bool Restore(IntPtr h)
    {
        if (!Enabled || busy != 0 || !IsIconic(h)) return false;
        Shot? s;
        lock (kept) { s = kept.FirstOrDefault(k => k.Window == h); if (s != null) kept.Remove(s); }
        if (s == null) return false;
        var ui = Application.Current.Dispatcher;
        void Open() => ui.Invoke(() => ActivateWindow(h), DispatcherPriority.Send, CancellationToken.None, TimeSpan.FromMilliseconds(500));
        Task.Run(() =>
        {
            Transitions(h, false);
            try { if (!Play(s, Open, () => !IsIconic(h), reverse: true) && IsIconic(h)) Open(); }
            catch (Exception ex) { App.Log(ex); try { Open(); } catch { } }
            Transitions(h, true);
        });
        return true;
    }

    /// <summary>Windows'un kendi küçültme animasyonu bu pencere için kısa süre kapanır (üst üste binmesin).</summary>
    internal static int Transitions(IntPtr h, bool on) { int off = on ? 0 : 1; return DwmSetWindowAttribute(h, 3 /*TRANSITIONS_FORCEDISABLED*/, ref off, 4); }

    static Shot? Prepare(IntPtr h)
    {
        if (IsIconic(h) || IsHungAppWindow(h) || DwmGetWindowAttribute(h, 9 /*EXTENDED_FRAME_BOUNDS*/, out RECT r, 16) != 0) return null;
        int sw = GetSystemMetrics(SM_CXSCREEN), sh = GetSystemMetrics(SM_CYSCREEN);
        int l = Math.Max(0, r.Left), t = Math.Max(0, r.Top), w = Math.Min(sw, r.Right) - l, hh = Math.Min(sh, r.Bottom) - t;
        if (w < 80 || hh < 60 || (long)w * hh < (long)(r.Right - r.Left) * (r.Bottom - r.Top) / 2) return null; // başka ekranda
        var own = Application.Current.Dispatcher.Invoke(LiveGlass.Own, DispatcherPriority.Send, CancellationToken.None, TimeSpan.FromMilliseconds(250)).Where(o => o != IntPtr.Zero).ToArray();
        if (MagnifierGrab.Grab(own, l, t, w, hh, w, hh) is not { } px) { App.Perf("genie: görüntü alınamadı"); return null; }
        int hr = Transitions(h, false);
        App.Perf($"genie hazır {w}x{hh}, geçiş kapatma 0x{hr:X}");
        return MakeShot(h, l, t, w, hh, px);
    }

    internal static Shot MakeShot(IntPtr h, int x, int y, int w, int hh, byte[] px)
    {
        var s = new Shot { Window = h, X = x, Y = y, W = w, H = hh };
        s.Mips.Add((MemoryMarshal.Cast<byte, int>(px).ToArray(), w, hh));
        while (s.Mips.Count < 5 && s.Mips[^1].W > 16 && s.Mips[^1].H > 16) s.Mips.Add(Half(s.Mips[^1]));
        return s;
    }

    static (int[], int, int) Half((int[] Px, int W, int H) a)
    {
        int w = a.W / 2, h = a.H / 2;
        var o = new int[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = 2 * y * a.W + 2 * x;
                uint p = (uint)a.Px[i], q = (uint)a.Px[i + 1], r = (uint)a.Px[i + a.W], s = (uint)a.Px[i + a.W + 1];
                uint rb = ((p & 0xFF00FF) + (q & 0xFF00FF) + (r & 0xFF00FF) + (s & 0xFF00FF)) >> 2 & 0xFF00FF;
                uint g = ((p & 0xFF00) + (q & 0xFF00) + (r & 0xFF00) + (s & 0xFF00)) >> 2 & 0xFF00;
                o[y * w + x] = (int)(0xFF000000 | rb | g);
            }
        return (o, w, h);
    }

    // ---------------------------------------------------------------- Animasyon
    /// <param name="act">Animasyon hazır olunca yapılacak iş (küçült / geri aç); düğmeye kullanıcı bastıysa null.</param>
    /// <param name="done">Pencere gerçekten küçüldü / açıldı mı?</param>
    static bool Play(Shot s, Action? act, Func<bool> done, bool reverse = false, Action? shown = null)
    {
        if (Interlocked.Exchange(ref busy, 1) != 0) return false;
        IntPtr hwnd = IntPtr.Zero, dc = IntPtr.Zero, bmp = IntPtr.Zero, old = IntPtr.Zero;
        var ui = Application.Current.Dispatcher;
        try
        {
            var target = ui.Invoke(() => DockWindow.Instance?.GenieBegin(s.Window), DispatcherPriority.Send, CancellationToken.None, TimeSpan.FromMilliseconds(400));
            App.Perf($"genie hedef {target}");
            if (target is not { } to) return false;
            int x0 = (int)Math.Min(s.X, to.X), y0 = s.Y, w = (int)Math.Ceiling(Math.Max(s.X + s.W, to.Right)) - x0, h = (int)Math.Ceiling(Math.Max(s.Y + s.H, to.Bottom)) - y0;
            hwnd = CreateWindow(0x80000 | 0x20 | 0x80 | 0x08000000 | 8 /*LAYERED|TRANSPARENT|TOOLWINDOW|NOACTIVATE|TOPMOST*/, "Static", null, 0x80000000, x0, y0, w, h, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            dc = CreateCompatibleDC(IntPtr.Zero);
            var bi = new BITMAPINFO { bmiHeader = new BITMAPINFOHEADER { biSize = 40, biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 } };
            bmp = CreateDIBSection(dc, ref bi, 0, out var bits, IntPtr.Zero, 0);
            if (hwnd == IntPtr.Zero || bmp == IntPtr.Zero) return false;
            old = SelectObject(dc, bmp);

            void Draw(double t)
            {
                Render(s, to, t, (int*)bits, x0, y0, w, h);
                var at = new POINT { X = x0, Y = y0 }; var zero = new POINT(); var size = new SIZE { cx = w, cy = h };
                var blend = new BLEND { Alpha = (byte)(255 * Math.Clamp((1 - t) / 0.12, 0, 1)), Format = 1 };
                UpdateLayeredWindow(hwnd, IntPtr.Zero, ref at, ref size, dc, ref zero, 0, ref blend, 2);
            }
            bool Wait(int ms) { var c = System.Diagnostics.Stopwatch.StartNew(); while (!done()) { if (c.ElapsedMilliseconds > ms) return false; Thread.Sleep(4); } return true; }

            if (!reverse)
            {
                // İlk kare pencerenin tıpatıp aynısı: gerçek pencere altından çekilirken boşluk görünmez
                Draw(0);
                ShowWindow(hwnd, SW_SHOWNA);
                DwmFlush();
                shown?.Invoke();
                act?.Invoke();
                if (!Wait(act == null ? 350 : 1200)) return false; // düğmeden vazgeçildi ya da program küçülmedi
                lock (kept) { kept.RemoveAll(k => k.Window == s.Window || !IsWindow(k.Window) || !IsIconic(k.Window)); kept.Add(s); if (kept.Count > 3) kept.RemoveAt(0); }
            }
            double total = reverse ? 400 : 480;
            int frames = 0;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (true)
            {
                double t = Math.Min(1, clock.Elapsed.TotalMilliseconds / total);
                Draw(reverse ? 1 - t : t);
                if (frames++ == 0 && reverse) ShowWindow(hwnd, SW_SHOWNA);
                if (t >= 1) break;
                DwmFlush(); // ekran yenilemesiyle aynı tempo
            }
            Last = (frames, clock.Elapsed.TotalMilliseconds);
            if (reverse)
            {
                act?.Invoke();
                Wait(800);
                Thread.Sleep(50); // gerçek pencere ilk karesini çizsin
                DwmFlush();
            }
            return true;
        }
        finally
        {
            if (hwnd != IntPtr.Zero) DestroyWindow(hwnd);
            if (old != IntPtr.Zero) SelectObject(dc, old);
            if (bmp != IntPtr.Zero) DeleteObject(bmp);
            if (dc != IntPtr.Zero) DeleteDC(dc);
            ui.BeginInvoke(() => DockWindow.Instance?.GenieEnd());
            Interlocked.Exchange(ref busy, 0);
        }
    }

    static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;
    static double Smooth(double v) { v = Clamp01(v); return v * v * (3 - 2 * v); }

    /// <summary>
    /// t=0: pencerenin kendisi, t=1: simgenin içinde. Önce alt kenar simgeye uzanıp huni oluşur, sonra görüntü huniden aşağı kayar.
    /// </summary>
    internal static void Render(Shot s, Rect to, double t, int* dst, int ox, int oy, int dw, int dh)
    {
        double ty = Math.Max(to.Y + to.Height / 2, s.Y + 60);
        double bend = Smooth(t / 0.52), slide = Clamp01((t - 0.16) / 0.84); slide *= slide * (1.6 - 0.6 * slide);
        double top = s.Y + (ty - s.Y) * slide, bottom = Math.Max(top + 1, s.Y + s.H + (ty + to.Height / 2 - s.Y - s.H) * bend);
        Parallel.For(0, dh, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) }, row =>
        {
            int* o = dst + (long)row * dw;
            new Span<int>(o, dw).Clear();
            double y = row + oy + 0.5;
            if (y < top || y > bottom) return;
            double k = bend * Smooth((y - s.Y) / (ty - s.Y));
            double l = s.X + (to.X - s.X) * k - ox, r = s.X + s.W + (to.Right - s.X - s.W) * k - ox;
            double width = r - l;
            if (width < 1) return;
            int m = 0;
            for (double c = s.W / width; c >= 1.8 && m < s.Mips.Count - 1; c /= 2) m++;
            var (px, mw, mh) = s.Mips[m];
            int sy = Math.Min(mh - 1, (int)((y - top) / (bottom - top) * mh)) * mw;
            int from = Math.Max(0, (int)Math.Floor(l + 0.001)), until = Math.Min(dw, (int)Math.Ceiling(r - 0.001));
            double step = mw / width;
            long u = (long)((from + 0.5 - l) * step * 65536), du = (long)(step * 65536);
            fixed (int* p = px)
                for (int x = from; x < until; x++, u += du)
                {
                    int i = (int)(u >> 16);
                    o[x] = p[sy + (i < 0 ? 0 : i >= mw ? mw - 1 : i)];
                }
            // Yumuşak kenar
            if (from >= l - 1 && from < l) o[from] = Fade(o[from], from + 1 - l);
            if (until - 1 < r && until > r && until - 1 > from) o[until - 1] = Fade(o[until - 1], r - (until - 1));
        });
    }

    static int Fade(int c, double a)
    {
        uint k = (uint)(Clamp01(a) * 256), v = (uint)c;
        return (int)(((v >> 24) * k >> 8 << 24) | (((v & 0xFF00FF) * k >> 8) & 0xFF00FF) | (((v & 0xFF00) * k >> 8) & 0xFF00));
    }
}
