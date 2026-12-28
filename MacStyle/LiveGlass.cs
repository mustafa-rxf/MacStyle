using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace MacStyle;

/// <summary>
/// Canlı cam: yüzey ekranda durduğu sürece arkası yeniden örneklenir; video, kaydırma ya da taşınan pencere camda
/// donup kalmaz. Kopya ve cam hesabı arka planda yapılır, arayüz sadece hazır fırçayı takar.
/// Arkası değişmiyorsa hiçbir şey çizilmez ve örnekleme aralığı kendiliğinden uzar (100 ms → 0,5 sn).
/// </summary>
internal sealed class LiveGlass
{
    [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);
    [DllImport("dwmapi.dll")] static extern int DwmFlush();
    const uint WDA_NONE = 0, WDA_EXCLUDEFROMCAPTURE = 0x11;

    // ---------------------------------------------------------------- Kendi pencerelerimizi içermeyen ekran kopyası
    static readonly object grabLock = new();

    /// <summary>
    /// <paramref name="hide"/> pencereleri ekran kopyasında görünmezken <paramref name="grab"/> çalışır (ekranda görünmeye
    /// devam ederler). Kopyalar tek sıraya girer: biri işareti kaldırırken diğeri kopyalamasın.
    /// Windows 10 bu işareti saydam pencerelerde kabul etmez; o zaman Büyüteç arabirimi kullanılır
    /// (<see cref="MagnifierGrab"/>). İkisi de olmazsa null döner (cam kendi üstüne binip parlamasın).
    /// </summary>
    public static T? Excluding<T>(IEnumerable<IntPtr> hide, Func<T?> grab) where T : class
    {
        lock (grabLock)
        {
            var list = hide.Where(h => h != IntPtr.Zero && Native.IsWindowVisible(h)).Distinct().ToArray();
            if (list.Length == 0) return grab();
            if (affinityWorks)
            {
                var done = new List<IntPtr>();
                try
                {
                    foreach (var h in list)
                    {
                        if (!SetWindowDisplayAffinity(h, WDA_EXCLUDEFROMCAPTURE)) { affinityWorks = false; break; }
                        done.Add(h);
                    }
                    if (affinityWorks)
                    {
                        DwmFlush(); // işaret bir sonraki karede geçerli olur
                        return grab();
                    }
                }
                finally { foreach (var h in done) SetWindowDisplayAffinity(h, WDA_NONE); }
            }
            excluded = list;
            try { return grab(); }
            finally { excluded = null; }
        }
    }
    static bool affinityWorks = true;
    /// <summary>Dolu iken <see cref="Backdrop"/> kopyayı Büyüteç ile, bu pencereler olmadan alır.</summary>
    [ThreadStatic] internal static IntPtr[]? excluded;

    // ---------------------------------------------------------------- Döngü
    /// <summary>Ekranda canlı camı olan pencereler: birbirlerinin camında da görünmesinler.</summary>
    static readonly List<LiveGlass> active = new();
    /// <summary>Kopyada görünmemesi gereken kendi pencerelerimiz (Dock + açık cam yüzeyler). Arayüz iş parçacığından.</summary>
    public static IntPtr[] Own() => active.Select(a => a.hwnd).Append(DockWindow.Instance?.Handle ?? IntPtr.Zero).ToArray();

    readonly Border[] surfaces;
    readonly Func<bool> ready;
    readonly Func<Backdrop?> current;
    readonly Action<Backdrop> changed;
    readonly Backdrop.Tone tone;
    readonly int blur;
    readonly CancellationTokenSource stop = new();
    readonly SemaphoreSlim wake = new(0, 1);
    DateTime eager = DateTime.MinValue;

    /// <summary>
    /// Bir pencere açıldı, kapandı ya da taşınıyor: seyrekleşmiş örnekleme beklemeden uyanır ve bir süre sık bakar.
    /// (Yoksa kapanan pencerenin görüntüsü camda yarım saniye kadar kalıyordu.)
    /// </summary>
    public static void Stir(int ms = 900) { foreach (var g in active) g.Poke(ms); }
    /// <summary>Taşıma bitti: kısa süre daha bak, sonra yine seyrekleş.</summary>
    public static void Settle() { foreach (var g in active) { g.eager = DateTime.MinValue; g.Poke(900); } }
    void Poke(int ms)
    {
        var until = DateTime.UtcNow.AddMilliseconds(ms);
        if (until > eager) eager = until;
        if (wake.CurrentCount == 0) wake.Release();
    }
    bool Eager => DateTime.UtcNow < eager;
    IntPtr hwnd;

    LiveGlass(Border[] surfaces, Func<Backdrop?> current, Action<Backdrop> changed, Func<bool> ready, Backdrop.Tone tone, int blur)
    {
        this.surfaces = surfaces; this.current = current; this.changed = changed;
        this.ready = ready; this.tone = tone; this.blur = blur;
    }

    /// <param name="ready">false iken örnekleme yapılmaz (ör. açılış animasyonu ya da boyut değişimi sürüyor).</param>
    /// <param name="changed">Yeni cam hazır (arayüz iş parçacığında, fırçalar takılmadan hemen önce).</param>
    public static LiveGlass? Start(Border[] surfaces, Func<Backdrop?> current, Action<Backdrop> changed, Func<bool> ready,
                                   Backdrop.Tone tone = Backdrop.Tone.Auto, int blur = 2)
    {
        if (!App.UseTranslucency || Showcase.Active || surfaces.Length == 0) return null;
        var g = new LiveGlass(surfaces, current, changed, ready, tone, blur);
        active.Add(g);
        _ = g.Run();
        return g;
    }

    public void Stop()
    {
        active.Remove(this);
        stop.Cancel();
    }

    /// <summary>Geliştirme/test: cam kaç kez yenilendi, kaç kez bakıldı.</summary>
    public int Updates, Samples;

    async Task Run()
    {
        ulong last = 0;
        string lastShape = "";
        double wait = 60;
        try
        {
            while (!stop.IsCancellationRequested)
            {
                await wake.WaitAsync((int)wait, stop.Token);
                if (!App.UseTranslucency || !ready() || Shapes() is not { } shapes) { wait = Eager ? 40 : 120; continue; }

                var region = Region(shapes);
                string shape = string.Join(";", shapes.Select(s => s.Screen.ToString()));
                bool sameShape = shape == lastShape;
                var hide = Own();
                ulong before = last;

                (ulong Hash, Backdrop? Glass, Brush[]? Brushes, double Ms) r = await Task.Run<(ulong, Backdrop?, Brush[]?, double)>(() =>
                {
                    byte[]? px = Excluding(hide, () => Backdrop.GrabRegion(region));
                    if (px == null) return (0, null, null, 0);
                    long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    ulong hash = Hash(px);
                    if (hash == before && sameShape) return (hash, null, null, 0);
                    var bd = Backdrop.FromPixels(px, region, tone, blur);
                    var brushes = shapes.Select(s => bd.Pinned(s)).ToArray();
                    return (hash, bd, brushes, System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
                });
                if (stop.IsCancellationRequested) return;
                Samples++;

                if (r.Glass == null)
                {
                    // Değişiklik yok: giderek seyrekleş
                    wait = Eager ? 45 : Math.Min(Math.Max(100, wait * 1.4), App.EnergySaver ? 1200 : 500);
                    continue;
                }
                last = r.Hash; lastShape = shape;
                // Yavaş bilgisayarda işlemcinin en fazla ~%20'si: hesap uzadıkça aralık da uzar
                wait = Eager ? Math.Max(40, r.Ms * 2) : Math.Max(App.EnergySaver ? 250 : 70, r.Ms * 4);
                if (!ready()) continue;
                changed(r.Glass);
                for (int i = 0; i < surfaces.Length; i++)
                    if (r.Brushes![i] is { } b && b != Brushes.Transparent) surfaces[i].Background = b;
                Updates++;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { App.Log(ex); }
        finally { active.Remove(this); }
    }

    Backdrop.Shape[]? Shapes()
    {
        var list = new Backdrop.Shape[surfaces.Length];
        for (int i = 0; i < surfaces.Length; i++)
        {
            if (PresentationSource.FromVisual(surfaces[i]) is not HwndSource src) return null;
            hwnd = src.Handle;
            list[i] = surfaces[i].IsVisible ? Backdrop.ShapeOf(surfaces[i], 0) ?? default : default; // gizli yüzey: boş kalır
        }
        return list.All(s => s.Screen.Width <= 0) ? null : list;
    }

    static Int32Rect Region(Backdrop.Shape[] shapes)
    {
        var all = Rect.Empty;
        double m = 0;
        foreach (var s in shapes)
        {
            if (s.Screen.Width <= 0) continue;
            all.Union(s.Screen);
            m = Math.Max(m, 30 * s.Scale); // kenardaki kırılma yüzeyin biraz dışını da gösterir
        }
        all.Inflate(m, m);
        return new Int32Rect((int)all.X, (int)all.Y, (int)all.Width, (int)all.Height);
    }

    static ulong Hash(byte[] px)
    {
        ulong h = 14695981039346656037;
        foreach (ulong v in MemoryMarshal.Cast<byte, ulong>(px)) h = (h ^ v) * 1099511628211;
        return h | 1;
    }
}
