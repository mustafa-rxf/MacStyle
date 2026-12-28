using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MacStyle;

/// <summary>
/// Kendi Liquid Glass arka planımız. Windows'un sistem bulanıklığı (DWM accent) bu cihazda arkayı
/// örneklemiyor (siyah çıkıyor) ve pencere şeklini de yok sayıyor. Bu yüzden:
///   1) pencere görünmeden hemen önce arkasındaki ekran bölgesi 1/4 çözünürlükte bir kez kopyalanır,
///   2) bulanıklaştırılır (3 geçişli kutu bulanıklığı ≈ Gauss), renkler biraz canlandırılır,
///   3) zemine göre hafifçe koyulaştırılır/açılır ve camın içine yerleştirilir.
/// Açılışta ~birkaç ms; açık kaldığı sürece hiçbir maliyeti yok.
/// </summary>
internal sealed class Backdrop
{
    const int Down = 2; // yarı çözünürlük: cam daha net (az bulanık), kırılma detayı görünür

    public required BitmapSource Image { get; init; }
    public required Int32Rect Screen { get; init; } // fiziksel piksel
    /// <summary>Ortalama parlaklık 0..1 (yazı rengini seçmek için).</summary>
    public double Luma { get; init; }
    public bool IsDark { get; init; }
    /// <summary>Üst kenarın (menü çubuğunun arkası) parlaklığı 0..1, koyulaştırmadan önce.</summary>
    public double TopLuma { get; init; }
    /// <summary>Camın parlaklığı 0..255: bu değerden sonrası sıkıştırılır / beyaz bir sayfanın üstünde bile en çok bu olur (beyaz yazıyla karşıtlık ~5,8).</summary>
    const double Knee = 66, Brightest = 100;

    byte[] pixels = Array.Empty<byte>();
    int pw, ph;

    public enum Tone { Auto, Clear }

    /// <summary>Ekranın (fiziksel piksel) bölgesini kopyalayıp cam görüntüsü üretir.</summary>
    public static Backdrop? Capture(int x, int y, int w, int h, Tone tone = Tone.Auto, int blur = 2)
    {
        var region = new Int32Rect(x, y, w, h);
        var sw0 = System.Diagnostics.Stopwatch.StartNew();
        byte[]? px = GrabRegion(region);
        App.Perf($"grab {w}x{h} {sw0.ElapsedMilliseconds}ms");
        return px == null ? null : FromPixels(px, region, tone, blur);
    }

    /// <summary>Bölgeyi ana ekranın içine sığdırır.</summary>
    static Int32Rect Fit(Int32Rect r)
    {
        int sw = Native.GetSystemMetrics(Native.SM_CXSCREEN), sh = Native.GetSystemMetrics(Native.SM_CYSCREEN);
        int l = Math.Clamp(r.X, 0, sw - 1), t = Math.Clamp(r.Y, 0, sh - 1);
        int right = Math.Clamp(r.X + r.Width, l + 1, sw), bottom = Math.Clamp(r.Y + r.Height, t + 1, sh);
        return new Int32Rect(l, t, right - l, bottom - t);
    }

    /// <summary>Ham (küçültülmüş) ekran kopyası. Herhangi bir iş parçacığından çağrılabilir.</summary>
    internal static byte[]? GrabRegion(Int32Rect region)
    {
        var r = Fit(region);
        return Grab(r.X, r.Y, r.Width, r.Height, Math.Max(1, r.Width / Down), Math.Max(1, r.Height / Down));
    }

    /// <summary><see cref="GrabRegion"/> çıktısından cam üretir (aynı bölgeyle çağrılmalı).</summary>
    internal static Backdrop FromPixels(byte[] px, Int32Rect region, Tone tone, int blur)
    {
        var r = Fit(region);
        return Process(px, Math.Max(1, r.Width / Down), Math.Max(1, r.Height / Down), r, tone, blur);
    }

    static Backdrop Process(byte[] px, int tw, int th, Int32Rect screen, Tone tone, int blur)
    {
        double sum = 0;
        for (int i = 0; i < px.Length; i += 4) sum += 0.0722 * px[i] + 0.7152 * px[i + 1] + 0.2126 * px[i + 2];
        double luma = sum / (tw * th) / 255.0;

        double top = 0; int strip = Math.Max(1, th / 34) * tw * 4;
        for (int i = 0; i < strip; i += 4) top += 0.0722 * px[i] + 0.7152 * px[i + 1] + 0.2126 * px[i + 2];

        for (int pass = 0; pass < 2; pass++) { BlurH(px, tw, th, blur); BlurV(px, tw, th, blur); }

        // Canlılık + zemine göre çok hafif ton (cam beyaz/siyah bir yüzey değil; arkadakinin hafif değişmiş hali)
        double sat = 1.3;
        double mul, add;
        // Dock'ta (Clear) yazı yok, sadece beyaz simgeler ve noktalar: cam daha açık kalabilir
        double knee = tone == Tone.Clear ? 100 : Knee, brightest = tone == Tone.Clear ? 150 : Brightest;
        // Çok hafif beyaz örtü: cam arkadakiyle karışmasın, kendi yüzeyi olduğu belli olsun
        if (tone == Tone.Clear) { mul = 0.95; add = 255 * 0.055; }
        else { mul = 0.88; add = 255 * 0.05; }
        for (int i = 0; i < px.Length; i += 4)
        {
            double b = px[i], g = px[i + 1], r = px[i + 2];
            double l = 0.0722 * b + 0.7152 * g + 0.2126 * r;
            b = l + (b - l) * sat; g = l + (g - l) * sat; r = l + (r - l) * sat;
            double k = 1;
            // Beyaz yazı her yerde okunsun: parlak noktalar tek tek yumuşakça koyulaşır, koyu ve orta tonlar olduğu gibi
            // kalır. (Ortalamaya bakmak yetmiyordu: yarısı beyaz bir pencerede yazının yarısı kayboluyordu.)
            double lum = l * mul + add;
            if (lum > knee) k = (knee + (brightest - knee) * (1 - Math.Exp(-(lum - knee) / (brightest - knee)))) / lum;
            px[i] = Clamp((b * mul + add) * k); px[i + 1] = Clamp((g * mul + add) * k); px[i + 2] = Clamp((r * mul + add) * k);
            px[i + 3] = 255;
        }

        var bmp = BitmapSource.Create(tw, th, 96, 96, PixelFormats.Bgra32, null, px, tw * 4);
        bmp.Freeze();
        return new Backdrop { Image = bmp, Screen = screen, Luma = luma, TopLuma = top / (strip / 4) / 255.0, IsDark = true, pixels = px, pw = tw, ph = th };
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool SystemParametersInfo(uint action, uint param, System.Text.StringBuilder value, uint ini);

    /// <summary>
    /// Duvar kağıdından cam arka planı (masaüstü widget'ları için: önlerinde pencere olsa bile doğru görünür).
    /// Duvar kağıdı "doldur" kipindeymiş gibi ekrana yerleştirilir.
    /// </summary>
    public static Backdrop? FromWallpaper()
    {
        if (FakeScreen != null)
            return Capture(0, 0, Native.GetSystemMetrics(Native.SM_CXSCREEN), Native.GetSystemMetrics(Native.SM_CYSCREEN), Tone.Auto, 3);
        try
        {
            var sb = new System.Text.StringBuilder(520);
            SystemParametersInfo(0x73 /*SPI_GETDESKWALLPAPER*/, 520, sb, 0);
            string path = sb.ToString();
            int sw = Native.GetSystemMetrics(Native.SM_CXSCREEN), sh = Native.GetSystemMetrics(Native.SM_CYSCREEN);
            int tw = sw / Down, th = sh / Down;
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(new SolidColorBrush(DesktopColor()), null, new Rect(0, 0, tw, th));
                if (File.Exists(path))
                {
                    var img = new BitmapImage();
                    img.BeginInit();
                    img.UriSource = new Uri(path);
                    img.CacheOption = BitmapCacheOption.OnLoad;
                    // Windows slayt gösterisinde hep aynı dosyanın üstüne yazar: WPF'in önbelleği eski resmi vermesin
                    img.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                    img.DecodePixelWidth = Math.Max(tw, 64);
                    img.EndInit();
                    double k = Math.Max(tw / (double)img.PixelWidth, th / (double)img.PixelHeight);
                    double iw = img.PixelWidth * k, ih = img.PixelHeight * k;
                    dc.DrawImage(img, new Rect((tw - iw) / 2, (th - ih) / 2, iw, ih));
                }
            }
            var rtb = new RenderTargetBitmap(tw, th, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            var px = new byte[tw * th * 4];
            rtb.CopyPixels(px, tw * 4, 0);
            return Process(px, tw, th, new Int32Rect(0, 0, sw, sh), Tone.Auto, 3);
        }
        catch (Exception ex) { App.Log(ex); return null; }
    }

    /// <summary>Duvar kağıdı yerine düz renk seçilmişse o renk.</summary>
    static Color DesktopColor()
    {
        try
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\Colors");
            var c = (k?.GetValue("Background") as string)?.Split(' ').Select(byte.Parse).ToArray();
            if (c is { Length: 3 }) return Color.FromRgb(c[0], c[1], c[2]);
        }
        catch { }
        return Color.FromRgb(0x20, 0x20, 0x28);
    }

    /// <summary>Verilen öğenin ekrandaki yerine denk gelen, kenarları kırılmış Liquid Glass fırçası.</summary>
    public Brush BrushFor(FrameworkElement el) => BrushFor(el, 0);

    /// <param name="extraHeight">Öğenin alttan bu kadar (DIP) uzamış halinin camı (boyut animasyonu öncesi).</param>
    public Brush BrushFor(FrameworkElement el, double extraHeight) => ShapeOf(el, extraHeight) is { } s ? Pinned(s) : Brushes.Transparent;

    /// <summary>Bir cam yüzeyin ekrandaki yeri (fiziksel px) ve öğe içindeki boyutu (DIP).</summary>
    internal readonly record struct Shape(Rect Screen, double Radius, double Scale, Size Size);

    /// <summary>Arayüz iş parçacığında ölçülür; <see cref="Pinned"/> ise arka planda da çalışabilir.</summary>
    internal static Shape? ShapeOf(FrameworkElement el, double extraHeight)
    {
        if (PresentationSource.FromVisual(el) is not { } source || el.ActualWidth <= 0 || el.ActualHeight + extraHeight <= 0) return null;
        // Animasyon (ölçek/kaydırma) dönüşümlerini yok say: camın yeri, öğenin son yerleşimine göre hesaplanır
        // Öğenin kendi penceresinin kökü. Window.GetWindow olmaz: açılır menülerde menüyü açan pencereyi verir,
        // cam da ekranın başka yerinin görüntüsünü (orada olmayan simgeleri) gösterir.
        var win = source.RootVisual;
        Point tl, br;
        if (win != null)
        {
            var off = new Vector();
            for (Visual? v = el; v != null && v != win; v = VisualTreeHelper.GetParent(v) as Visual)
                off += VisualTreeHelper.GetOffset(v);
            tl = win.PointToScreen((Point)off);
            br = win.PointToScreen((Point)off + new Vector(el.ActualWidth, el.ActualHeight + extraHeight));
        }
        else
        {
            tl = el.PointToScreen(new Point(0, 0));
            br = el.PointToScreen(new Point(el.ActualWidth, el.ActualHeight + extraHeight));
        }
        double scale = (br.X - tl.X) / el.ActualWidth;
        double radius = el is Border b ? b.CornerRadius.TopLeft : 0;
        return new Shape(new Rect(tl, br), radius * scale, scale, new Size(el.ActualWidth, el.ActualHeight + extraHeight));
    }

    internal Brush Pinned(Shape s)
    {
        if (s.Screen.Width <= 0) return Brushes.Transparent;
        // Cam görüntüsü öğenin o anki boyutuna mutlak olarak sabitlenir: öğe sonradan uzar/kısalırsa
        // görüntü esneyip "büyümez", sadece kesilir (yeni cam bir sonraki güncellemede gelir).
        if (Glass(s.Screen, s.Radius, s.Scale) is not ImageBrush g) return Brushes.Transparent;
        var pinned = new ImageBrush(g.ImageSource)
        {
            Stretch = Stretch.Fill,
            ViewportUnits = BrushMappingMode.Absolute,
            Viewport = new Rect(s.Size),
        };
        pinned.Freeze();
        return pinned;
    }

    /// <summary>
    /// Ekrandaki bir dikdörtgen (fiziksel px) için Liquid Glass görüntüsü:
    ///  • kenar şeridinde arka plan dışa doğru örneklenir → düz çizgiler kenarda eğilir (mercek/kırılma),
    ///  • kırmızı/mavi kanallar biraz farklı kırılır → kenarda ince renk ayrışması,
    ///  • sol üstten gelen ışığa bakan kenarda parlak yansıma, karşı kenarda sönük yansıma.
    /// Ortası net ve düz kalır. Sadece açılışta/boyut değişince hesaplanır.
    /// </summary>
    readonly Dictionary<(int, int, int, int, int), Brush> glassCache = new();

    public Brush Glass(Rect screenRect, double radiusPx, double dpiScale)
    {
        var key = ((int)Math.Round(screenRect.X), (int)Math.Round(screenRect.Y), (int)Math.Round(screenRect.Width), (int)Math.Round(screenRect.Height), (int)Math.Round(radiusPx));
        if (glassCache.TryGetValue(key, out var cached)) return cached;
        var made = MakeGlass(screenRect, radiusPx, dpiScale);
        if (glassCache.Count > 8) glassCache.Clear();
        glassCache[key] = made;
        return made;
    }

    Brush MakeGlass(Rect screenRect, double radiusPx, double dpiScale)
    {
        int w = Math.Max(2, (int)Math.Round(screenRect.Width / Down)), h = Math.Max(2, (int)Math.Round(screenRect.Height / Down));
        if (w * h > 3_000_000 || pixels.Length == 0) return Brushes.Transparent;
        double ox = (screenRect.X - Screen.X) / Down, oy = (screenRect.Y - Screen.Y) / Down;
        double r = Math.Min(radiusPx / Down, Math.Min(w, h) / 2.0);
        double dip = dpiScale / Down;                                   // 1 DIP'in küçük görüntüdeki karşılığı
        double bezel = Math.Min(Math.Min(w, h) * 0.30, 22 * dip);       // kırılan kenar şeridi
        double strength = bezel * 0.65;                                 // en dışta ne kadar uzaktan örneklenir
        double rim = Math.Max(1.0, 1.6 * dip);                          // parlak kenar kalınlığı
        double hx = w / 2.0, hy = h / 2.0;
        const double lx = -0.55, ly = -0.83;                            // ışık: sol üstten

        var swg = System.Diagnostics.Stopwatch.StartNew();
        var outp = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                // Yuvarlak dikdörtgen işaretli uzaklık (SDF) ve dış normal
                double px = x + 0.5 - hx, py = y + 0.5 - hy;
                double qx = Math.Abs(px) - (hx - r), qy = Math.Abs(py) - (hy - r);
                double nx, ny, dist;
                if (qx > 0 && qy > 0)
                {
                    double len = Math.Sqrt(qx * qx + qy * qy);
                    dist = len - r; nx = qx / len * Math.Sign(px); ny = qy / len * Math.Sign(py);
                }
                else if (qx > qy) { dist = qx - r; nx = Math.Sign(px); ny = 0; }
                else { dist = qy - r; nx = 0; ny = Math.Sign(py); }
                double d = -dist; // kenara uzaklık (içeride pozitif)

                double sx = ox + x + 0.5, sy = oy + y + 0.5;
                int o = (y * w + x) * 4;
                if (d < bezel)
                {
                    double t = 1 - Math.Max(0, d) / bezel;          // kenarda 1, içte 0
                    double disp = strength * t * t * t;              // içte yumuşak, kenarda güçlü bükülme
                    Sample(sx + nx * disp * 1.12, sy + ny * disp * 1.12, out _, out _, out double rr);
                    Sample(sx + nx * disp, sy + ny * disp, out _, out double gg, out _);
                    Sample(sx + nx * disp * 0.88, sy + ny * disp * 0.88, out double bb, out _, out _);
                    double lift = 14 * t * t;                        // kalın kenar biraz daha aydınlık
                    double spec = 0;
                    if (d < rim * 2.5)
                    {
                        double facing = nx * lx + ny * ly;
                        double edge = 1 - Math.Max(0, d) / (rim * 2.5);
                        spec = (facing > 0 ? 160 * Math.Pow(facing, 1.5) : 60 * Math.Pow(-facing, 2)) * edge * edge;
                    }
                    outp[o] = Clamp(bb + lift + spec); outp[o + 1] = Clamp(gg + lift + spec); outp[o + 2] = Clamp(rr + lift + spec);
                }
                else
                {
                    Sample(sx, sy, out double bb, out double gg, out double rr);
                    outp[o] = (byte)bb; outp[o + 1] = (byte)gg; outp[o + 2] = (byte)rr;
                }
                outp[o + 3] = 255;
            }

        var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, outp, w * 4);
        bmp.Freeze();
        var brush = new ImageBrush(bmp) { Stretch = Stretch.Fill };
        brush.Freeze();
        App.Perf($"glass {w}x{h} {swg.ElapsedMilliseconds}ms");
        return brush;
    }

    /// <summary>Çift doğrusal örnekleme (görüntü sınırında kenar pikselinde kalır).</summary>
    void Sample(double x, double y, out double b, out double g, out double r)
    {
        x = Math.Clamp(x - 0.5, 0, pw - 1.001); y = Math.Clamp(y - 0.5, 0, ph - 1.001);
        int x0 = (int)x, y0 = (int)y;
        double fx = x - x0, fy = y - y0;
        int i00 = (y0 * pw + x0) * 4, i10 = i00 + 4, i01 = i00 + pw * 4, i11 = i01 + 4;
        if (pw == 1) i10 = i00;
        if (ph == 1) { i01 = i00; i11 = i10; }
        double w00 = (1 - fx) * (1 - fy), w10 = fx * (1 - fy), w01 = (1 - fx) * fy, w11 = fx * fy;
        var p = pixels;
        b = p[i00] * w00 + p[i10] * w10 + p[i01] * w01 + p[i11] * w11;
        g = p[i00 + 1] * w00 + p[i10 + 1] * w10 + p[i01 + 1] * w01 + p[i11 + 1] * w11;
        r = p[i00 + 2] * w00 + p[i10 + 2] * w10 + p[i01 + 2] * w01 + p[i11 + 2] * w11;
    }

    static readonly Dictionary<Window, int> suspended = new();
    static readonly Dictionary<Window, List<Action>> updaters = new();

    /// <summary>Boyut animasyonu boyunca camı her karede yeniden hesaplama (mevcut görüntü esner).</summary>
    public static void Suspend(Window w) => suspended[w] = suspended.GetValueOrDefault(w) + 1;

    public static bool IsSuspended(Window w) => suspended.ContainsKey(w);

    /// <summary>Animasyon bitti: camı son boyuta göre bir kez hesapla.</summary>
    public static void Resume(Window w)
    {
        int n = suspended.GetValueOrDefault(w) - 1;
        if (n > 0) { suspended[w] = n; return; }
        suspended.Remove(w);
        if (updaters.TryGetValue(w, out var list)) foreach (var u in list) u();
    }

    /// <summary>Öğenin arka planını bu camla boyar; pencere taşınınca/boyutu değişince günceller.</summary>
    static readonly Dictionary<Window, List<(Border Target, Func<Backdrop?> Source)>> targets = new();

    /// <summary>
    /// Pencere boyu animasyonla değişecek (ör. Wi-Fi listesi açılıyor): cam, son boyut için bir kez hesaplanır ve
    /// ölçeklenmeden üste sabitlenir. Panel uzadıkça cam aşağı doğru açığa çıkar; arka plan hiç esnemez/büyümez.
    /// </summary>
    public static void PrepareResize(Window w, double deltaHeight)
    {
        if (!App.UseTranslucency || !targets.TryGetValue(w, out var list)) return;
        foreach (var (t, src) in list)
        {
            if (src() is not { } bd || t.ActualWidth <= 0) continue;
            double finalH = Math.Max(t.ActualHeight, t.ActualHeight + deltaHeight);
            t.Background = bd.BrushFor(t, finalH - t.ActualHeight); // öğe büyüdükçe açığa çıkar, asla ölçeklenmez
        }
    }

    public static void Bind(Window w, Border target, Func<Backdrop?> source)
    {
        if (!targets.TryGetValue(w, out var tl)) { targets[w] = tl = new(); w.Closed += (_, _) => targets.Remove(w); }
        tl.Add((target, source));
        bool pending = false;
        if (!updaters.TryGetValue(w, out var mine)) { updaters[w] = mine = new(); w.Closed += (_, _) => { updaters.Remove(w); suspended.Remove(w); }; }
        mine.Add(Update);
        void Update()
        {
            if (suspended.ContainsKey(w)) return;
            // Art arda gelen konum/boyut değişikliklerini tek hesaplamada topla
            if (pending) return;
            pending = true;
            target.Dispatcher.BeginInvoke(() =>
            {
                pending = false;
                if (!App.UseTranslucency) return;
                var bd = source();
                if (bd != null) target.Background = bd.BrushFor(target);
            }, System.Windows.Threading.DispatcherPriority.Render);
        }
        target.SizeChanged += (_, _) => Update();
        w.LocationChanged += (_, _) => Update();
        target.Loaded += (_, _) => Update();
    }

    static byte Clamp(double v) => v < 0 ? (byte)0 : v > 255 ? (byte)255 : (byte)v;

    // ---------------------------------------------------------------- Kutu bulanıklığı (kenarlarda kenar pikseli tekrarlanır)
    static void BlurH(byte[] p, int w, int h, int r)
    {
        var line = new int[w * 4];
        int div = r * 2 + 1;
        for (int y = 0; y < h; y++)
        {
            int row = y * w * 4;
            for (int c = 0; c < 3; c++)
            {
                int acc = 0;
                for (int k = -r; k <= r; k++) acc += p[row + Math.Clamp(k, 0, w - 1) * 4 + c];
                for (int x = 0; x < w; x++)
                {
                    line[x * 4 + c] = acc / div;
                    acc += p[row + Math.Min(x + r + 1, w - 1) * 4 + c] - p[row + Math.Max(x - r, 0) * 4 + c];
                }
            }
            for (int x = 0; x < w; x++) for (int c = 0; c < 3; c++) p[row + x * 4 + c] = (byte)line[x * 4 + c];
        }
    }

    static void BlurV(byte[] p, int w, int h, int r)
    {
        var col = new int[h];
        int div = r * 2 + 1, stride = w * 4;
        for (int x = 0; x < w; x++)
            for (int c = 0; c < 3; c++)
            {
                int o = x * 4 + c, acc = 0;
                for (int k = -r; k <= r; k++) acc += p[Math.Clamp(k, 0, h - 1) * stride + o];
                for (int y = 0; y < h; y++)
                {
                    col[y] = acc / div;
                    acc += p[Math.Min(y + r + 1, h - 1) * stride + o] - p[Math.Max(y - r, 0) * stride + o];
                }
                for (int y = 0; y < h; y++) p[y * stride + o] = (byte)col[y];
            }
    }

    // ---------------------------------------------------------------- Ekran kopyası (GDI, küçülterek)
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr dc, int mode);
    [DllImport("gdi32.dll")] static extern bool SetBrushOrgEx(IntPtr dc, int x, int y, IntPtr old);
    [DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr d, int x, int y, int w, int h, IntPtr s, int sx, int sy, int sw, int sh, uint rop);
    [DllImport("gdi32.dll")] static extern int GetDIBits(IntPtr dc, IntPtr bmp, uint start, uint lines, byte[] bits, ref BMI info, uint usage);
    [StructLayout(LayoutKind.Sequential)]
    struct BMI { public int Size, Width, Height; public short Planes, Bits; public int Compression, SizeImage, XPpm, YPpm, ClrUsed, ClrImportant; }

    /// <summary>README görselleri: ekran yerine bu görüntüden (fiziksel piksel, BGRA) kopyala.</summary>
    internal static (byte[] Px, int W, int H)? FakeScreen;

    static byte[]? Grab(int x, int y, int w, int h, int tw, int th)
    {
        if (FakeScreen is { } fs)
        {
            var o = new byte[tw * th * 4];
            for (int ty = 0; ty < th; ty++)
            {
                int sy = Math.Clamp(y + (int)((ty + 0.5) * h / th), 0, fs.H - 1);
                for (int tx = 0; tx < tw; tx++)
                {
                    int sx = Math.Clamp(x + (int)((tx + 0.5) * w / tw), 0, fs.W - 1);
                    Buffer.BlockCopy(fs.Px, (sy * fs.W + sx) * 4, o, (ty * tw + tx) * 4, 4);
                }
            }
            return o;
        }
        if (LiveGlass.excluded is { } own) return MagnifierGrab.Grab(own, x, y, w, h, tw, th);
        IntPtr screen = GetDC(IntPtr.Zero), mem = IntPtr.Zero, bmp = IntPtr.Zero;
        try
        {
            mem = CreateCompatibleDC(screen);
            bmp = CreateCompatibleBitmap(screen, tw, th);
            var old = SelectObject(mem, bmp);
            SetStretchBltMode(mem, 3 /*COLORONCOLOR: hızlı; zaten bulanıklaştırılıyor*/);
            SetBrushOrgEx(mem, 0, 0, IntPtr.Zero);
            StretchBlt(mem, 0, 0, tw, th, screen, x, y, w, h, 0x00CC0020 /*SRCCOPY*/);
            SelectObject(mem, old);
            var info = new BMI { Size = 40, Width = tw, Height = -th, Planes = 1, Bits = 32 };
            var px = new byte[tw * th * 4];
            return GetDIBits(mem, bmp, 0, (uint)th, px, ref info, 0) == 0 ? null : px;
        }
        catch { return null; }
        finally
        {
            if (bmp != IntPtr.Zero) DeleteObject(bmp);
            if (mem != IntPtr.Zero) DeleteDC(mem);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }
}
