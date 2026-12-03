using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using static MacStyle.Native;

namespace MacStyle;

public partial class DockWindow : Window
{
    const double BottomGap = 5;   // ekran kenarı ile Dock arası (DIP)

    readonly ObservableCollection<DockItem> items = new();   // sabitlenenler
    readonly ObservableCollection<DockItem> extras = new();  // en çok kullanılanlar + açık olan diğerleri
    readonly DockItem trash;
    IntPtr hwnd;
    AppBar? appBar;
    uint shellHookMsg;
    int lastWidthPx, lastHeightPx;
    static readonly uint TaskbarCreated = RegisterWindowMessage("TaskbarCreated");

    // Pencere açılıp kapanınca toplu (debounce) yenileme. Zamanlayıcılar tek seferlik çalışır.
    readonly DispatcherTimer refreshSoon = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(150) };
    readonly DispatcherTimer refreshLate = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(1500) };

    // Simgeler büyütülmüş hâlde de net görünsün diye büyütme oranı kadar yüksek çözünürlükte yüklenir.
    double IconPx => Math.Ceiling(App.Config.IconSize * ShellWindow.Scale(this) * Math.Max(1, App.Config.Magnification));

    // ---- Otomatik gizleme
    // reveal: 0 = tamamen gizli (ekranın altında), 1 = tamamen görünür.
    // Animasyon zamanlayıcısı sadece kayma sırasında (~130 ms) çalışır; boşta hiçbir şey çalışmaz.
    double reveal = 1, revealTarget = 1;
    readonly DispatcherTimer hideDelay = new() { Interval = TimeSpan.FromMilliseconds(700) };
    EdgeTrigger? edge;
    int openMenus;
    // Pencere küçültülünce/kapanınca: Windows'un animasyonu bitsin, sonra masaüstü göründüyse Dock çıksın
    readonly DispatcherTimer desktopCheck = new() { Interval = TimeSpan.FromMilliseconds(260) };
    bool fadeHide;
    bool fullscreen;
    int xPx, yShownPx, yHiddenPx;

    public static DockWindow? Instance { get; private set; }
    readonly DockItem downloads;
    DownloadsWindow? downloadsPanel;

    /// <summary>Dock'un üstünde açılan panel (İndirilenler) açıkken Dock gizlenmesin.</summary>
    public void Hold(bool on)
    {
        if (on) { openMenus++; hideDelay.Stop(); }
        else { openMenus = Math.Max(0, openMenus - 1); ScheduleHide(); }
    }

    void OpenDownloads(object sender)
    {
        // Bu tıklama, açık paneli "dışarı tıklama" olarak az önce kapattıysa yeniden açma
        if ((DateTime.UtcNow - DownloadsWindow.ClosedAt).TotalMilliseconds < 350) return;
        if (sender is FrameworkElement b)
        {
            double s = ShellWindow.Scale(this);
            var center = b.PointToScreen(new Point(b.ActualWidth / 2, 0));
            var top = Root.PointToScreen(new Point(0, 0));
            PopupPanel.DockAnchor = new Point(center.X / s, top.Y / s);
        }
        PopupPanel.Toggle(ref downloadsPanel, () => new DownloadsWindow());
    }

    public DockWindow()
    {
        InitializeComponent();
        Instance = this;
        Apps.ItemsSource = items;
        Extras.ItemsSource = extras;
        trash = new DockItem { Name = "Çöp Kutusu", IsTrash = true, Launch = "shell:RecycleBinFolder" };
        TrashHost.Content = trash;
        LaunchpadHost.Content = new DockItem { Name = "Launchpad", IsLaunchpad = true, Icon = LaunchpadWindow.DockIcon() };
        downloads = new DockItem { Name = "İndirilenler", IsDownloads = true, Launch = DownloadsWindow.Folder };
        DownloadsHost.Content = downloads;

        refreshSoon.Tick += (_, _) => { refreshSoon.Stop(); RefreshRunning(); };
        refreshLate.Tick += (_, _) => { refreshLate.Stop(); RefreshRunning(); };

        hideDelay.Tick += (_, _) => { hideDelay.Stop(); TryHide(); };
        desktopCheck.Tick += (_, _) => DesktopCheckTick();
        glassRefresh.Tick += (_, _) =>
        {
            // Dock görünürken arkası değişti: camı yeniden çek. Ekran kopyası ekran kartını kısa süre bekletir;
            // pencere açılırken/geçerken bunu yapmamak için olaylar durulunca (son olaydan 400 ms sonra) bir kez çekilir.
            glassRefresh.Stop();
            if (revealTarget > 0 && !fadeHide && IsVisible) CaptureBackdrop();
        };
        MouseEnter += (_, _) => hideDelay.Stop();
        MouseLeave += (_, _) => { magnified = false; RelaxIcons(); ScheduleHide(); };
        MouseMove += Dock_MouseMove;

        SourceInitialized += OnSourceInitialized;
        App.EnergySaverChanged += ApplyBackdrop;
        App.Foreground.Changed += OnForegroundChanged;
        App.FullscreenChanged += OnFullscreenChanged;
        DpiChanged += (_, _) => { ReloadIcons(); Place(); };
    }

    // ---------------------------------------------------------------- Otomatik gizleme
    bool AutoHide => App.Config.DockAutoHide;

    void ShowDock()
    {
        hideDelay.Stop();
        if (fullscreen) return;
        AnimateTo(1);
    }

    void ScheduleHide()
    {
        if (!AutoHide) return;
        hideDelay.Stop();
        hideDelay.Start();
    }

    void TryHide()
    {
        if (Showcase.Active) return;
        if (!AutoHide || IsMouseOver || openMenus > 0 || IsDesktopForeground()) return;
        // Fare alt kenarda Dock'un hizasında duruyorsa henüz gizleme; kısa süre sonra tekrar bak.
        if (CursorInDockZone()) { hideDelay.Stop(); hideDelay.Start(); return; }
        AnimateTo(0);
    }

    /// <summary>Fare Dock'un altında/üstünde, ekranın alt kenarına kadar olan bölgede mi? (gidip gelme titremesini önler)</summary>
    bool CursorInDockZone()
    {
        if (!GetCursorPos(out var p)) return false;
        int sh = GetSystemMetrics(SM_CYSCREEN);
        return p.X >= xPx && p.X <= xPx + lastWidthPx && p.Y >= yShownPx && p.Y <= sh;
    }

    static bool IsDesktopWindow(IntPtr h) => ClassName(h) is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";

    /// <summary>
    /// Masaüstü mü önde: öndeki pencere masaüstü/görev çubuğu, hiç yok ya da küçültülmüş
    /// (son pencere küçültülünce ya da kapanınca Windows böyle bırakır).
    /// </summary>
    static bool DesktopVisible()
    {
        var fg = GetForegroundWindow();
        if (fg != IntPtr.Zero && WindowTracker.IsOwn(fg)) fg = App.Foreground.LastExternal; // panelimiz önde: arkasındakine bak
        return fg == IntPtr.Zero || IsDesktopWindow(fg) || IsIconic(fg) || !IsWindowVisible(fg) || !AppWindowOnPrimary();
    }

    /// <summary>
    /// Ana ekranda (Dock'un olduğu ekran) açık, küçültülmemiş bir uygulama penceresi var mı?
    /// Öndeki pencereye güvenmek yetmiyor: son pencere kapanınca/küçülünce Windows odağı çoğu zaman
    /// görünmez bir pencerede bırakır ve masaüstüne tıklanana kadar "masaüstü" demez.
    /// </summary>
    static bool AppWindowOnPrimary()
    {
        int sw = GetSystemMetrics(SM_CXSCREEN), sh = GetSystemMetrics(SM_CYSCREEN);
        bool found = false;
        EnumWindows((h, _) =>
        {
            if (IsIconic(h) || !WindowTracker.IsTaskbarWindow(h) || WindowTracker.IsOwn(h) || IsDesktopWindow(h)) return true;
            if (!GetWindowRect(h, out var r)) return true;
            int w = Math.Min(r.Right, sw) - Math.Max(r.Left, 0), hh = Math.Min(r.Bottom, sh) - Math.Max(r.Top, 0);
            // Büyütülmüş pencereler kenarlardan birkaç piksel taşar: alttaki ekrandaki pencere sayılmasın
            if (w > 64 && hh > 64) { found = true; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    static bool IsDesktopForeground() => DesktopVisible();

    void CheckDesktopSoon()
    {
        if (!AutoHide) return;
        desktopCheckStep = 0;
        desktopCheck.Stop();
        desktopCheck.Interval = TimeSpan.FromMilliseconds(260);
        desktopCheck.Start();
    }

    // Masaüstü/uygulama kararı: hemen ve kısa süre sonra bir kez daha (VS Code gibi uygulamalar pencereyi
    // önce görünmez/gizli açar; ilk bakışta "masaüstü" görünür, pencere biraz sonra belirir).
    int desktopCheckStep;
    void DesktopCheckTick()
    {
        desktopCheck.Stop();
        if (!AutoHide || fullscreen) return;
        if (DesktopVisible()) ShowDock();
        else if (revealTarget > 0 && openMenus == 0 && !IsMouseOver && !CursorInDockZone()) { HideNow(); return; }
        if (++desktopCheckStep < 3) { desktopCheck.Interval = TimeSpan.FromMilliseconds(400); desktopCheck.Start(); }
    }

    readonly DispatcherTimer glassRefresh = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(400) };
    void RefreshGlassSoon()
    {
        if (revealTarget <= 0 || !App.UseTranslucency) return;
        glassRefresh.Stop(); // her yeni olay bekleme süresini baştan başlatır: art arda olaylar tek kopya
        glassRefresh.Start();
    }

    void OnForegroundChanged(IntPtr fg)
    {
        RefreshGlassSoon();
        if (!AutoHide) return;
        // Masaüstüne geçilince Dock çıksın (pencere animasyonu bitince, arkasını doğru kopyalamak için)
        if (IsDesktopWindow(fg) || IsIconic(fg) || !AppWindowOnPrimary()) { CheckDesktopSoon(); return; }
        // Bir uygulama açıldı ya da öne geldi: Dock hemen çekilsin
        desktopCheck.Stop();
        if (openMenus == 0 && revealTarget > 0) HideNow();
    }

    /// <summary>
    /// Uygulama öne gelince Dock kısa sürede kayarak ve solarak çekilir. Camı masaüstü görünürken
    /// hesaplandığı için yeni açılan uygulamanın üstünde masaüstünün renkleri kalmasın.
    /// </summary>
    void HideNow()
    {
        if (Showcase.Active) return;
        hideDelay.Stop();
        fadeHide = true;
        AnimateTo(0, fast: true);
    }

    /// <summary>README görselleri: Dock'u tamamen görünür yerine koyar.</summary>
    /// <summary>Geliştirme: Dock görünürken camı art arda yeniler, her adımı PNG olarak kaydeder.</summary>
    internal async Task GlassTest(string dir)
    {
        ShowcaseReveal();
        for (int i = 1; i <= 5; i++)
        {
            await Task.Delay(300);
            CaptureBackdrop();
            await Task.Delay(100);
            double s = ShellWindow.Scale(this);
            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(ActualWidth * s), (int)(ActualHeight * s), 96 * s, 96 * s, PixelFormats.Pbgra32);
            rtb.Render(this);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
            using var f = File.Create(Path.Combine(dir, $"glass{i}.png"));
            enc.Save(f);
        }
    }

    internal void ShowcaseReveal()
    {
        hideDelay.Stop();
        reveal = revealTarget = 1;
        slideActive = false;
        Place();
        CaptureBackdrop();
        MoveToReveal();
    }

    void SetFade(double opacity)
    {
        if (Content is UIElement root && Math.Abs(root.Opacity - opacity) > 0.001) root.Opacity = opacity;
    }

    void OnFullscreenChanged(bool fs)
    {
        fullscreen = fs;
        if (fs) { reveal = revealTarget = 0; slideActive = false; MoveToReveal(); edge?.Hide(); }
        else { edge?.Show(); Place(); if (!AutoHide) AnimateTo(1); }
    }

    void AnimateTo(double target, bool fast = false)
    {
        if (target <= 0) DockLabel.HideNow();
        if (target > 0 && fadeHide) { fadeHide = false; SetFade(1); }
        // Gizliyken açılıyor: arkasını şimdi (Dock ekranda değilken) kopyala
        if (target > 0 && reveal < 0.001 && revealTarget < 0.001) CaptureBackdrop();
        if (Math.Abs(revealTarget - target) < 0.001 && slideActive && !fast) return;
        revealTarget = target;
        if (Math.Abs(reveal - target) < 0.001) { if (fadeHide) { fadeHide = false; SetFade(1); } return; }
        // Zamana bağlı kayma: nereden başlarsa başlasın aynı hızda, ekran yenilemesiyle senkron
        slideFrom = reveal;
        slideStart = TimeSpan.MinValue;
        slideMs = target > reveal ? 340 : fast ? 190 : 260;
        slideActive = true;
        EnsureFrames();
    }

    bool slideActive;
    double slideFrom, slideMs;
    TimeSpan slideStart;

    // ---------------------------------------------------------------- Kare döngüsü (sadece animasyon varken)
    bool framesOn;
    TimeSpan lastFrame;

    void EnsureFrames()
    {
        if (framesOn) return;
        framesOn = true;
        lastFrame = TimeSpan.Zero;
        CompositionTarget.Rendering += OnFrame;
    }

    void OnFrame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == lastFrame) return; // aynı kare için ikinci çağrı
        double dt = lastFrame == TimeSpan.Zero ? 16 : Math.Min(50, (now - lastFrame).TotalMilliseconds);
        lastFrame = now;
        bool busy = false;

        if (slideActive)
        {
            if (slideStart == TimeSpan.MinValue) slideStart = now;
            double t = Math.Min(1, (now - slideStart).TotalMilliseconds / slideMs);
            double e2 = revealTarget > slideFrom
                ? 1 - Math.Pow(1 - t, 4)                                   // açılış: hızlı başlayıp yumuşakça yavaşlar
                : t * t * (3 - 2 * t);                                     // kapanış: yumuşak başla, yumuşak bit
            reveal = slideFrom + (revealTarget - slideFrom) * e2;
            if (fadeHide) SetFade(Math.Max(0, 1 - t * 1.3)); // kayarken solar, sonuna doğru tamamen kaybolur
            MoveToReveal();
            if (t >= 1)
            {
                reveal = revealTarget; slideActive = false;
                if (fadeHide && reveal < 0.001) { fadeHide = false; SetFade(1); } // ekran dışında: bir sonraki açılış için
                if (screenBelow && reveal < 0.001) ParkSoon();
            }
            else busy = true;
        }

        if (iconTargets.Count > 0) busy |= StepIcons(dt);

        if (!busy) { framesOn = false; CompositionTarget.Rendering -= OnFrame; }
    }

    // Her ikon hedef ölçek/kaymaya doğru üstel yumuşatmayla ilerler (fare olayları düzensiz gelse de akıcı)
    readonly Dictionary<Button, (double Scale, double Offset)> iconTargets = new();

    void SetTarget(Button b, double scale, double offset)
    {
        iconTargets[b] = (scale, offset);
        EnsureFrames();
    }

    bool StepIcons(double dt)
    {
        double a = 1 - Math.Exp(-dt / 55.0); // ~55 ms zaman sabiti: yumuşak ama gecikmesiz
        bool moving = false;
        foreach (var (b, tgt) in iconTargets.ToArray())
        {
            var (sc, mv) = Transforms(b);
            if (sc == null || mv == null) { iconTargets.Remove(b); continue; }
            if (sc.HasAnimatedProperties) { sc.BeginAnimation(ScaleTransform.ScaleXProperty, null); sc.BeginAnimation(ScaleTransform.ScaleYProperty, null); }
            if (mv.HasAnimatedProperties) mv.BeginAnimation(TranslateTransform.XProperty, null);
            double s2 = sc.ScaleX + (tgt.Scale - sc.ScaleX) * a;
            double x2 = mv.X + (tgt.Offset - mv.X) * a;
            if (Math.Abs(s2 - tgt.Scale) < 0.002 && Math.Abs(x2 - tgt.Offset) < 0.1)
            {
                s2 = tgt.Scale; x2 = tgt.Offset;
                iconTargets.Remove(b);
            }
            else moving = true;
            sc.ScaleX = sc.ScaleY = s2;
            mv.X = x2;
        }
        return moving;
    }

    void RelaxIcons()
    {
        foreach (var b in AllButtons()) SetTarget(b, 1, 0);
    }

    void MoveToReveal()
    {
        int y = (int)Math.Round(yHiddenPx + (yShownPx - yHiddenPx) * reveal);
        ClipToScreen(y);
        SetWindowPos(hwnd, HWND_TOPMOST, xPx, WindowY(y), 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
    }

    /// <summary>
    /// Altta ekran varken pencere kaymaz: ana ekrandaki yerinde durur, içerik pencerenin içinde kayar ve
    /// aynı karede kırpılır. (Pencereyi kaydırınca kırpma bir kare geriden geldiği için Dock'un ucu bir an
    /// alttaki ekranda görünüyordu.) Tamamen gizlenince pencere kısa süre sonra ekran dışına alınır.
    /// </summary>
    int WindowY(int y) => screenBelow && (reveal > 0.001 || slideActive) ? yShownPx : y;

    DispatcherTimer? parkTimer;
    void ParkSoon()
    {
        parkTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(150), DispatcherPriority.Background, (_, _) =>
        {
            parkTimer!.Stop();
            if (reveal < 0.001 && !slideActive) SetWindowPos(hwnd, HWND_TOPMOST, xPx, yHiddenPx, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
        }, Dispatcher);
        parkTimer.Stop();
        parkTimer.Start();
    }

    readonly TranslateTransform slide = new();

    // ---------------------------------------------------------------- Çift ekran (ör. Zenbook Duo: ikinci ekran altta)
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
    bool screenBelow;
    int screenBottomPx;
    double clippedTo = double.NaN;

    /// <summary>
    /// Ana ekranın altında başka ekran varsa Dock gizlenirken o ekrana taşmasın: ana ekran sınırının altında
    /// kalan kısmı kırpılır (kayarken de, gizliyken de ikinci ekranda hiçbir parçası görünmez).
    /// </summary>
    void ClipToScreen(int y)
    {
        if (Content is not UIElement root) return;
        double scale = ShellWindow.Scale(this);
        double offset = screenBelow && WindowY(y) == yShownPx ? (y - yShownPx) / scale : 0;
        if (!ReferenceEquals(root.RenderTransform, slide)) root.RenderTransform = slide;
        if (Math.Abs(slide.Y - offset) > 0.01) slide.Y = offset;
        double visible = screenBelow ? (screenBottomPx - y) / scale : double.PositiveInfinity;
        if (visible >= ActualHeight) visible = double.PositiveInfinity;
        if (visible == clippedTo) return;
        clippedTo = visible;
        root.Clip = double.IsPositiveInfinity(visible) ? null : new RectangleGeometry(new Rect(0, 0, Math.Max(1, ActualWidth), Math.Max(0, visible)));
    }

    void TrackMenu(ContextMenu menu)
    {
        openMenus++;
        hideDelay.Stop();
        DockLabel.HideNow();
        menu.Closed += (_, _) => { openMenus--; ScheduleHide(); };
    }

    void OnSourceInitialized(object? sender, EventArgs e)
    {
        hwnd = new WindowInteropHelper(this).Handle;
        ShellWindow.Prepare(hwnd, rounded: true);
        HwndSource.FromHwnd(hwnd)!.AddHook(WndProc);

        shellHookMsg = RegisterWindowMessage("SHELLHOOK");
        RegisterShellHookWindow(hwnd);

        appBar = new AppBar(hwnd, ABE_BOTTOM);
        if (Reserve) appBar.Register();
        appBar.PositionChanged += Place;

        if (AutoHide && !Showcase.Active)
        {
            edge = new EdgeTrigger();
            edge.MouseEnter += (_, _) => ShowDock();
            edge.MouseLeave += (_, _) => ScheduleHide();
            edge.Show();
        }

        App.Perf("dock src");
        LoadPinned();
        SyncTaskbarPins();
        TaskbarPins.Watch(() => Dispatcher.BeginInvoke(() => { pinSync.Stop(); pinSync.Start(); }));
        App.Perf("dock pinned");
        RefreshRunning();
        App.Perf("dock running");
        ApplyBackdrop();
        Place();
        App.Perf("dock placed");
        Dispatcher.BeginInvoke(DockLabel.Prewarm, DispatcherPriority.ApplicationIdle);
        // Açılışta kısa bir süre görünsün, sonra gizlensin.
        ScheduleHide();
        hideDelay.Interval = TimeSpan.FromMilliseconds(1500);
        hideDelay.Tick += ResetHideDelay;
    }

    void ResetHideDelay(object? s, EventArgs e)
    {
        hideDelay.Interval = TimeSpan.FromMilliseconds(700);
        hideDelay.Tick -= ResetHideDelay;
    }

    bool Reserve => App.Config.ReserveDockSpace && !App.Config.DockAutoHide;

    protected override void OnClosed(EventArgs e)
    {
        refreshSoon.Stop();
        refreshLate.Stop();
        if (framesOn) CompositionTarget.Rendering -= OnFrame;
        hideDelay.Stop();
        edge?.Close();
        DeregisterShellHookWindow(hwnd);
        appBar?.Unregister();
        base.OnClosed(e);
    }

    const double DockRadius = 20;

    Backdrop? backdrop;

    /// <summary>
    /// Şeffaf Liquid Glass: Dock'un duracağı yerin arkası (Dock henüz ekranda değilken) kopyalanıp bulanıklaştırılır.
    /// Sadece Dock gizliyken açılırken yapılır; açık dururken hiçbir şey çalışmaz. Enerji tasarrufunda düz renk.
    /// </summary>
    void CaptureBackdrop()
    {
        if (!App.UseTranslucency || lastWidthPx <= 0) return;
        long perf0 = System.Diagnostics.Stopwatch.GetTimestamp();
        try { CaptureBackdropCore(); }
        finally { if (App.PerfOn) App.Perf($"dock cam {System.Diagnostics.Stopwatch.GetElapsedTime(perf0).TotalMilliseconds:F0}ms (görünür={IsVisible})"); }
    }

    void CaptureBackdropCore()
    {
        int m = (int)(30 * ShellWindow.Scale(this));
        // Ekran kopyası saydam pencereleri de içerir: Dock ekrandayken kendi camını da çeker, her yenilemede
        // cam üst üste biner ve parlar. Çekim süresince Dock'u ekran görüntülerinden hariç tut (ekranda görünmeye
        // devam eder); DwmFlush, işaretin bir sonraki karede uygulanmasını bekler.
        bool exclude = hwnd != IntPtr.Zero && IsVisible;
        // Windows 10 2004 öncesinde bu işaret yok: görünürken yeniden kopyalama (kendi camını kopyalardı)
        if (exclude && !SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE)) return;
        if (exclude) DwmFlush();
        try { backdrop = Backdrop.Capture(xPx - m, yShownPx - m, lastWidthPx + 2 * m, lastHeightPx + 2 * m, Backdrop.Tone.Clear, blur: 2); }
        finally { if (exclude) SetWindowDisplayAffinity(hwnd, WDA_NONE); }
        ApplyBackdrop();
    }

    const uint WDA_NONE = 0, WDA_EXCLUDEFROMCAPTURE = 0x11;

    /// <summary>
    /// Dock'un üstünde açılan menülerin camı hesaplanırken Dock kopyada görünmesin: yoksa camın kırılan alt kenarı
    /// hemen alttaki simgeyi (ör. mavi VS Code simgesi) çekip menünün altında renkli bir çizgi yapıyor.
    /// Ekranda hiçbir şey değişmez, sadece ekran kopyasından çıkar.
    /// </summary>
    internal bool HideFromCapture(bool hide)
    {
        if (hwnd == IntPtr.Zero || !IsVisible) return false;
        return SetWindowDisplayAffinity(hwnd, hide ? WDA_EXCLUDEFROMCAPTURE : WDA_NONE) && hide;
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")] static extern int DwmFlush();
    DispatcherTimer? wallpaperTimer;

    /// <summary>
    /// Duvar kağıdı değişti: Windows'un geçiş animasyonu bitince camı yeniden kopyala (Dock kendini kopyalamaz,
    /// bkz. CaptureBackdrop). Gizliyse bir sonraki açılışta kopyalanır.
    /// </summary>
    public void OnWallpaperChanged()
    {
        wallpaperTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(1300), DispatcherPriority.Background, (_, _) =>
        {
            wallpaperTimer!.Stop();
            if (!App.UseTranslucency || hwnd == IntPtr.Zero) return;
            if (!IsVisible || reveal < 0.999) { backdrop = null; return; }
            CaptureBackdrop();
        }, Dispatcher);
        wallpaperTimer.Stop();
        wallpaperTimer.Start();
    }

    void ApplyBackdrop()
    {
        bool on = App.UseTranslucency;
        if (on && backdrop != null)
        {
            double s = ShellWindow.Scale(this);
            Surface.Background = backdrop.Glass(new Rect(xPx, yShownPx, lastWidthPx, lastHeightPx), DockRadius * s, s);
        }
        else Surface.Background = on ? Brushes.Transparent : new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x3E));
    }

    // ---------------------------------------------------------------- Yerleşim
    void Place()
    {
        if (appBar == null || hwnd == IntPtr.Zero) return;
        double scale = ShellWindow.Scale(this);
        int w = WidthPx(scale);
        int h = (int)Math.Round((double)Application.Current.Resources["DockHeight"] * scale);
        int gap = (int)Math.Round(BottomGap * scale);

        int sw = GetSystemMetrics(SM_CXSCREEN), sh = GetSystemMetrics(SM_CYSCREEN);
        int bottom = Reserve ? appBar.Reserve(h + gap * 2).Bottom : sh;
        xPx = (sw - w) / 2;
        yShownPx = bottom - gap - h;
        yHiddenPx = sh + 2;

        screenBottomPx = sh;
        screenBelow = MonitorFromPoint(new POINT { X = xPx + w / 2, Y = sh + 4 }, 0 /*DEFAULTTONULL*/) != IntPtr.Zero;
        int y = (int)Math.Round(yHiddenPx + (yShownPx - yHiddenPx) * reveal);
        ClipToScreen(y);
        bool sizeChanged = w != lastWidthPx || h != lastHeightPx || backdrop == null;
        lastWidthPx = w; lastHeightPx = h;
        if (sizeChanged && reveal < 0.001 || backdrop == null && !IsVisible) CaptureBackdrop();
        SetWindowPos(hwnd, HWND_TOPMOST, xPx, WindowY(y), w, h, SWP_NOACTIVATE | SWP_SHOWWINDOW);

        // Alt kenardaki görünmez tetikleyici: Dock genişliğinde, 2 piksel yüksekliğinde.
        if (edge != null && !fullscreen)
        {
            // Altta ikinci ekran varsa fare sınırdan tek hareketle geçip aşağı ekrana kayar; ince bir şerit
            // neredeyse hiç yakalanmaz. Bu yüzden o durumda şerit kalın (fare hızla geçse de içine düşer).
            int eh = (int)Math.Round((screenBelow ? 12 : 3) * scale);
            edge.PlaceAt(xPx, sh - eh, w, eh);
        }
    }

    void PlaceIfSizeChanged()
    {
        if (WidthPx(ShellWindow.Scale(this)) != lastWidthPx) Place();
    }

    /// <summary>Genişliği öğe sayısından hesaplar (şablonların yüklenmesini beklemeye gerek yok).</summary>
    int WidthPx(double scale)
    {
        double item = (double)Application.Current.Resources["ItemWidth"];
        double dip = (items.Count + extras.Count + 3) * item   // Launchpad + uygulamalar + İndirilenler + çöp kutusu
                   + 11 * (extras.Count > 0 ? 2 : 1)            // ayırıcı çizgiler (1 + 2×5)
                   + 12                                          // köşeler büyük yuvarlak: iki yanda ek pay
                   + 10                          // iç kenar boşluğu (StackPanel Margin 5,0)
                   + 8;                          // dış nefes payı
        return (int)Math.Ceiling(dip * scale);
    }

    // ---------------------------------------------------------------- Mesajlar (olay tabanlı, polling yok)
    IntPtr WndProc(IntPtr h, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (!App.PerfOn || msg != shellHookMsg) return WndProcCore(h, msg, wParam, lParam, ref handled);
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        var r = WndProcCore(h, msg, wParam, lParam, ref handled);
        double ms = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        App.Perf($"{(ms >= 4 ? "YAVAŞ " : "")}{ms:F0}ms dock shellhook {(int)wParam & 0x7FFF}");
        return r;
    }

    IntPtr WndProcCore(IntPtr h, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (DebugStats.Enabled) DebugStats.Hit(msg == shellHookMsg ? $"dock shellhook {(int)wParam}" : $"dock msg 0x{msg:X}");
        if (appBar != null && appBar.HandleMessage(msg, wParam, lParam)) { handled = true; return IntPtr.Zero; }

        if (msg == shellHookMsg)
        {
            int code = (int)wParam & 0x7FFF;
            // Pencere kapandı (2), küçültüldü/büyütüldü (5) ya da "hiçbir şey" öne geçti (4, pencere yok): masaüstü göründü mü?
            if (code is 1 /*HSHELL_WINDOWCREATED*/ or HSHELL_WINDOWDESTROYED or 5 /*HSHELL_GETMINRECT*/) RefreshGlassSoon();
            if (code is 1 /*HSHELL_WINDOWCREATED*/ or HSHELL_WINDOWDESTROYED or 5 /*HSHELL_GETMINRECT*/ || code == 4 /*HSHELL_WINDOWACTIVATED*/ && lParam == IntPtr.Zero)
                CheckDesktopSoon();
            if (code is HSHELL_WINDOWCREATED or HSHELL_WINDOWDESTROYED or HSHELL_WINDOWREPLACED)
            {
                refreshSoon.Stop(); refreshSoon.Start();
                // Bazı uygulamalar (Store/UWP) pencereyi birkaç yüz ms sonra görünür yapar.
                if (code == HSHELL_WINDOWCREATED) { refreshLate.Stop(); refreshLate.Start(); }
            }
        }
        else if (msg == WM_DISPLAYCHANGE)
            Dispatcher.BeginInvoke(Place, DispatcherPriority.Background);
        else if (msg == TaskbarCreated)
        {
            if (Reserve) { appBar?.Unregister(); appBar?.Register(); }
            Place();
        }
        return IntPtr.Zero;
    }

    // ---------------------------------------------------------------- Öğeler
    void LoadPinned()
    {
        int px = (int)IconPx;
        foreach (var p in App.Config.Pinned)
        {
            string? exe = p.Id != null && !p.Id.StartsWith("aumid:") ? p.Id : null;
            items.Add(new DockItem
            {
                Name = p.Name, Launch = p.Launch, Id = p.Id, ExePath = exe, IsPinned = true, IconFile = p.Icon,
                Icon = IconLoader.FromImageFile(p.Icon, px) ?? IconLoader.ForApp(p.Id ?? p.Launch, exe, p.Launch, IntPtr.Zero, px),
            });
        }
        trash.Icon = IconLoader.ForPath(IconLoader.RecycleBin, px);
        downloads.Icon = DownloadsWindow.DockIcon();
    }

    IEnumerable<DockItem> AllItems => items.Concat(extras);

    // ---------------------------------------------------------------- Görev çubuğuna sabitlenenler
    // Explorer kaydı art arda birkaç kez yazar: son değişiklikten kısa süre sonra bir kez oku.
    DispatcherTimer? pinSyncTimer;
    DispatcherTimer pinSync => pinSyncTimer ??= MakePinSync();
    DispatcherTimer MakePinSync()
    {
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        t.Tick += (_, _) => { t.Stop(); SyncTaskbarPins(); };
        return t;
    }

    /// <summary>
    /// Windows görev çubuğuna sabitlenmiş her uygulama Dock'ta da sabitli olsun. Her öğe bir kez eklenir;
    /// kullanıcı Dock'tan çıkarırsa (görev çubuğunda dursa bile) geri eklenmez.
    /// </summary>
    void SyncTaskbarPins()
    {
        List<TaskbarPins.Pin> pins;
        try { pins = TaskbarPins.Read(); }
        catch (Exception ex) { App.Log(ex); return; }

        var seen = App.Config.TaskbarPinsSeen ??= new();
        int px = (int)IconPx;
        bool changed = false;
        foreach (var pin in pins)
        {
            if (seen.Contains(pin.Key, StringComparer.OrdinalIgnoreCase)) continue;
            seen.Add(pin.Key);
            changed = true;
            var p = pin.App;
            var existing = AllItems.FirstOrDefault(i => !i.IsTrash &&
                (string.Equals(i.Id, p.Id, StringComparison.OrdinalIgnoreCase) || string.Equals(i.Launch, p.Launch, StringComparison.OrdinalIgnoreCase)));
            if (existing != null)
            {
                if (!existing.IsPinned) { existing.IsPinned = true; extras.Remove(existing); items.Add(existing); }
                continue;
            }
            string? exe = p.Id != null && !p.Id.StartsWith("aumid:") && p.Id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? p.Id : null;
            items.Add(new DockItem
            {
                Name = p.Name, Launch = p.Launch, Id = p.Id, ExePath = exe, IsPinned = true, IconFile = p.Icon,
                Icon = IconLoader.FromImageFile(p.Icon, px) ?? IconLoader.ForApp(p.Id ?? p.Launch, exe, p.Launch, IntPtr.Zero, px)
                       ?? IconLoader.ForPath(p.Launch, px),
            });
        }
        if (!changed) return;
        SavePinned();
        if (hwnd == IntPtr.Zero) return; // ilk yüklemede: çalışanlar/yerleşim birazdan zaten hesaplanıyor
        frequentAt = DateTime.MinValue;
        RefreshRunning();
        Place();
    }

    void ReloadIcons()
    {
        int px = (int)IconPx;
        foreach (var it in AllItems)
            it.Icon = IconLoader.FromImageFile(it.IconFile, px) ?? IconLoader.ForApp(it.Id ?? it.Launch ?? it.Name, it.ExePath, it.Launch, it.Windows.FirstOrDefault(), px) ?? it.Icon;
        trash.Icon = IconLoader.ForPath(IconLoader.RecycleBin, px);
        downloads.Icon = DownloadsWindow.DockIcon();
    }

    // En çok kullanılanlar listesi: Windows'un kaydından okunur, en fazla 10 dakikada bir tazelenir.
    List<UsageStats.App> frequent = new();
    DateTime frequentAt = DateTime.MinValue;
    const int FrequentCount = 4;

    bool frequentLoading;

    void RefreshRunning()
    {
        DebugStats.Hit("RefreshRunning");
        List<AppWindowGroup> groups;
        try { groups = WindowTracker.Enumerate(); }
        catch (Exception ex) { App.Log(ex); return; }

        var byId = groups.ToDictionary(g => g.Id, StringComparer.OrdinalIgnoreCase);
        var pinnedIds = new HashSet<string>(items.Where(i => i.Id != null).Select(i => i.Id!), StringComparer.OrdinalIgnoreCase);

        // 1) Sabitlenenlerin çalışıyor/çalışmıyor durumu
        foreach (var it in items)
        {
            it.Windows.Clear();
            if (it.Id != null && byId.TryGetValue(it.Id, out var g)) it.Windows.AddRange(g.Windows);
            it.IsRunning = it.Windows.Count > 0;
        }

        // 2) Sağ bölüm: en çok kullanılanlar + açık olan diğer uygulamalar (macOS "son kullanılanlar" bölümü gibi)
        // Kullanım istatistiği (kayıt defteri taraması) arka planda hesaplanır; bitince Dock tazelenir
        if (DateTime.UtcNow - frequentAt > TimeSpan.FromMinutes(10) && !frequentLoading)
        {
            frequentLoading = true;
            var exclude = new HashSet<string>(pinnedIds, StringComparer.OrdinalIgnoreCase);
            Task.Run(() => UsageStats.MostUsed(FrequentCount, exclude)).ContinueWith(t =>
            {
                frequentLoading = false;
                if (t.IsCompletedSuccessfully) { frequent = t.Result; frequentAt = DateTime.UtcNow; }
                else frequentAt = DateTime.UtcNow;
                RefreshRunning();
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        App.Perf("rr a");
        var old = extras.ToDictionary(e => e.Id ?? "", StringComparer.OrdinalIgnoreCase);
        var wanted = new List<DockItem>();
        int px = (int)IconPx;

        foreach (var f in frequent.Where(f => !pinnedIds.Contains(f.Id)))
        {
            byId.TryGetValue(f.Id, out var g);
            var it = old.GetValueOrDefault(f.Id) ?? new DockItem
            {
                Id = f.Id, ExePath = f.Exe, Launch = f.Launch,
                Name = AppNames.For(f.Id, f.Exe, g?.Windows[0] ?? IntPtr.Zero),
                Icon = IconLoader.ForApp(f.Id, f.Exe, f.Launch, g?.Windows[0] ?? IntPtr.Zero, px),
            };
            wanted.Add(it);
        }
        foreach (var g in groups)
        {
            if (pinnedIds.Contains(g.Id) || wanted.Any(w => string.Equals(w.Id, g.Id, StringComparison.OrdinalIgnoreCase))) continue;
            var first = g.Windows[0];
            wanted.Add(old.GetValueOrDefault(g.Id) ?? new DockItem
            {
                Id = g.Id, ExePath = g.ExePath,
                Launch = g.Id.StartsWith("aumid:") ? @"shell:AppsFolder\" + g.Id[6..] : g.ExePath,
                Name = AppNames.For(g.Id, g.ExePath, first),
                Icon = IconLoader.ForApp(g.Id, g.ExePath, null, first, px),
            });
        }
        App.Perf("rr items");
        foreach (var it in wanted)
        {
            it.IsPinned = false;
            it.Windows.Clear();
            if (it.Id != null && byId.TryGetValue(it.Id, out var g)) it.Windows.AddRange(g.Windows);
            it.IsRunning = it.Windows.Count > 0;
        }

        // Koleksiyonu yerinde güncelle (var olan simgeler yeniden oluşturulmasın, animasyonlar bozulmasın)
        for (int i = extras.Count - 1; i >= 0; i--)
            if (!wanted.Contains(extras[i])) extras.RemoveAt(i);
        for (int i = 0; i < wanted.Count; i++)
        {
            int cur = extras.IndexOf(wanted[i]);
            if (cur < 0) extras.Insert(i, wanted[i]);
            else if (cur != i) extras.Move(cur, i);
        }
        ExtrasSeparator.Visibility = extras.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        App.Perf("rr coll");
        PlaceIfSizeChanged();
        App.Perf("rr placed");
    }

    static DockItem? ItemOf(object sender) => (sender as FrameworkElement)?.DataContext as DockItem;

    // ---------------------------------------------------------------- Etkileşim
    void Item_Click(object sender, RoutedEventArgs e)
    {
        DockLabel.HideNow();
        var item = ItemOf(sender);
        if (item == null) return;
        try
        {
            if (item.IsLaunchpad) { LaunchpadWindow.Toggle(); return; }
            if (item.IsDownloads) { OpenDownloads(sender); return; }
            if (item.IsTrash) { Launch(item); return; }

            var wins = item.Windows.Where(IsWindow).ToList();
            if (wins.Count == 0) { Bounce(sender); Launch(item); refreshLate.Stop(); refreshLate.Start(); return; }

            if (wins.Count > 1) { ShowWindowPicker(sender, item, wins); return; } // birden çok pencere: seçtir

            // Küçültülmüş pencere Windows'ta hâlâ "öndeki" sayılabilir (başka pencere öne gelmediyse): önce onu aç
            var w = wins[0];
            if (IsIconic(w) || w != GetForegroundWindow()) ActivateWindow(w); // öne getir
            else ShowWindow(w, SW_MINIMIZE);                                  // zaten öndeyse küçült
        }
        catch (Exception ex) { App.Log(ex); }
    }

    /// <summary>Aynı uygulamanın birden çok penceresi: başlıklarıyla liste, tıklanan öne gelir.</summary>
    void ShowWindowPicker(object sender, DockItem item, List<IntPtr> wins)
    {
        var menu = new ContextMenu { PlacementTarget = (UIElement)sender, Placement = PlacementMode.Top, VerticalOffset = -4 };
        menu.Items.Add(new MenuItem { Header = item.Name, IsEnabled = false, FontWeight = FontWeights.SemiBold });
        var fg = App.Foreground.Current;
        foreach (var w in wins.Take(15))
        {
            var title = WindowTitle(w);
            if (title.Length > 60) title = title[..57] + "…";
            if (IsIconic(w)) title += "  (küçültülmüş)";
            var mi = Item(title, () => ActivateWindow(w));
            mi.IsChecked = w == fg;
            menu.Items.Add(mi);
        }
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Tümünü Öne Getir", () =>
        {
            for (int i = wins.Count - 1; i >= 0; i--) ActivateWindow(wins[i]);
        }));
        if (!string.IsNullOrEmpty(item.Launch)) menu.Items.Add(Item("Yeni Pencere", () => Launch(item)));
        TrackMenu(menu);
        menu.IsOpen = true;
    }

    void Item_MouseDown(object sender, MouseButtonEventArgs e)
    {
        // Orta tık: yeni pencere / yeni örnek
        if (e.ChangedButton == MouseButton.Middle && ItemOf(sender) is { IsTrash: false, IsLaunchpad: false } item)
        {
            Bounce(sender);
            Launch(item);
            e.Handled = true;
        }
    }

    static void Launch(DockItem item)
    {
        if (string.IsNullOrEmpty(item.Launch)) return;
        try
        {
            if (item.Launch.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
                Process.Start(new ProcessStartInfo("explorer.exe", item.Launch) { UseShellExecute = true });
            else
            {
                var psi = new ProcessStartInfo(item.Launch) { UseShellExecute = true };
                if (File.Exists(item.Launch)) psi.WorkingDirectory = Path.GetDirectoryName(item.Launch);
                Process.Start(psi);
            }
        }
        catch (Exception ex) { App.Log(ex); }
    }

    // Uygulama adı etiketi (WPF ToolTip yerine: her gösterimde pencere oluşturup arayüzü dondurmuyor)
    void Item_MouseEnter(object sender, MouseEventArgs e)
    {
        if (sender is FrameworkElement el && openMenus == 0) DockLabel.Hover(el, ItemOf(sender)?.Name);
    }

    bool magnified;

    /// <summary>
    /// macOS büyütmesi: farenin yatay konumundan kesintisiz hesaplanır (Gauss eğrisi). İkonlar fareyi akıcı izler;
    /// hangi ikonun "üzerinde" olunduğuna bağlı olmadığı için ikonlar kayarken titreme/sıçrama olmaz.
    /// Sadece fare Dock üzerindeyken çalışır.
    /// </summary>
    void Dock_MouseMove(object sender, MouseEventArgs e)
    {
        double m = App.Config.Magnification;
        if (m <= 1.001) return;
        var buttons = AllButtons();
        if (buttons.Count == 0) return;
        double mx = e.GetPosition(DockContent).X;
        double W = (double)Application.Current.Resources["ItemWidth"], icon = App.Config.IconSize;
        double sigma = 1.15 * W, k = (m - 1);
        magnified = true;
        foreach (var b in buttons)
        {
            double cx = b.TranslatePoint(new Point(b.ActualWidth / 2, 0), DockContent).X;
            double d = cx - mx;
            double scale = 1 + k * Math.Exp(-d * d / (2 * sigma * sigma));
            // Yer açma: büyüme alanının mouse ile ikon arası integrali (erf) → sürekli ve pürüzsüz
            double offset = k * icon / W * sigma * Math.Sqrt(Math.PI / 2) * Erf(d / (sigma * Math.Sqrt(2))) * 0.6;
            SetTarget(b, scale, offset);
        }
    }

    static double Erf(double x)
    {
        // Abramowitz-Stegun yaklaşımı (yeterince hassas)
        double t = 1 / (1 + 0.3275911 * Math.Abs(x));
        double y = 1 - (((((1.061405429 * t - 1.453152027) * t) + 1.421413741) * t - 0.284496736) * t + 0.254829592) * t * Math.Exp(-x * x);
        return Math.Sign(x) * y;
    }

    static void SetIcon(object sender, double scale, double offsetX)
    {
        var (sc, move) = Transforms(sender);
        if (sc == null || move == null) return;
        // Giriş animasyonu sürüyorsa onu bozmadan sonraki konuma bırak
        if (sc.HasAnimatedProperties) { AnimateIcon(sender, scale, offsetX, 60); return; }
        sc.ScaleX = sc.ScaleY = scale;
        move.X = offsetX;
    }

    void Item_MouseLeave(object sender, MouseEventArgs e) { if (sender is FrameworkElement el) DockLabel.Leave(el); } // sıfırlama Dock'tan çıkınca yapılır

    List<Button> AllButtons()
    {
        var list = new List<Button>();
        if (FindChild<Button>(LaunchpadHost) is { } lp) list.Add(lp);
        for (int i = 0; i < items.Count; i++)
            if (FindChild<Button>(Apps.ItemContainerGenerator.ContainerFromIndex(i)) is { } b) list.Add(b);
        for (int i = 0; i < extras.Count; i++)
            if (FindChild<Button>(Extras.ItemContainerGenerator.ContainerFromIndex(i)) is { } b) list.Add(b);
        if (FindChild<Button>(DownloadsHost) is { } dl) list.Add(dl);
        if (FindChild<Button>(TrashHost) is { } t) list.Add(t);
        return list;
    }

    static T? FindChild<T>(DependencyObject? parent) where T : DependencyObject
    {
        if (parent == null) return null;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var c = VisualTreeHelper.GetChild(parent, i);
            if (c is T t) return t;
            if (FindChild<T>(c) is { } r) return r;
        }
        return null;
    }

    /// <summary>
    /// macOS dalga büyütmesi: üzerindeki ikon en çok, komşuları giderek daha az büyür ve
    /// yana açılarak yer verir. <paramref name="hovered"/> = -1 hepsini normale döndürür.
    /// </summary>
    void Magnify(int hovered, List<Button>? buttons = null)
    {
        buttons ??= AllButtons();
        double m = App.Config.Magnification, icon = App.Config.IconSize;
        double[] falloff = { 1, 0.45, 0.15 };
        var scales = buttons.Select((_, j) =>
        {
            int d = hovered < 0 ? 99 : Math.Abs(j - hovered);
            return d < falloff.Length ? 1 + (m - 1) * falloff[d] : 1.0;
        }).ToArray();

        for (int j = 0; j < buttons.Count; j++)
        {
            double offset = 0;
            if (hovered >= 0 && j != hovered)
            {
                int dir = Math.Sign(j - hovered);
                double grow = (scales[hovered] - 1) * icon / 2;
                for (int k = hovered + dir; k != j; k += dir) grow += (scales[k] - 1) * icon;
                grow += (scales[j] - 1) * icon / 2;
                offset = dir * grow * 0.6;
            }
            AnimateIcon(buttons[j], scales[j], offset);
        }
    }

    static (ScaleTransform? scale, TranslateTransform? move) Transforms(object sender)
    {
        if (sender is not Button { Content: Grid g } || g.Children[0] is not Image img) return (null, null);
        // Şablondan gelen dönüşümler dondurulmuş (frozen) olur; ilk kullanımda değiştirilebilir kopya ver.
        if (img.RenderTransform is not TransformGroup { IsFrozen: false } tg)
        {
            tg = new TransformGroup();
            tg.Children.Add(new ScaleTransform());
            tg.Children.Add(new TranslateTransform());
            img.RenderTransform = tg;
        }
        return (tg.Children[0] as ScaleTransform, tg.Children[1] as TranslateTransform);
    }

    /// <summary>Kısa, kendiliğinden biten animasyon; boşta hiçbir şey çalışmaz.</summary>
    static void AnimateIcon(object sender, double to, double offsetX = 0, int ms = 160)
    {
        var (scale, move) = Transforms(sender);
        if (scale == null || move == null) return;
        var dur = TimeSpan.FromMilliseconds(ms);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        if (Math.Abs(scale.ScaleX - to) > 0.001 || scale.HasAnimatedProperties)
        {
            var anim = new DoubleAnimation(to, dur) { EasingFunction = ease, FillBehavior = FillBehavior.Stop };
            anim.Completed += (_, _) => { scale.ScaleX = scale.ScaleY = to; };
            scale.ScaleX = scale.ScaleY = to; // bitişte kalacağı değer
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
        }
        var mv = new DoubleAnimation(offsetX, dur) { EasingFunction = ease, FillBehavior = FillBehavior.Stop };
        move.X = offsetX;
        move.BeginAnimation(TranslateTransform.XProperty, mv);
    }

    /// <summary>Uygulama açılırken macOS'taki gibi zıplama (2 kez).</summary>
    static void Bounce(object sender)
    {
        var (_, move) = Transforms(sender);
        if (move == null) return;
        var anim = new DoubleAnimationUsingKeyFrames { RepeatBehavior = new RepeatBehavior(3) };
        anim.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        anim.KeyFrames.Add(new EasingDoubleKeyFrame(-18, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(260)),
            new QuadraticEase { EasingMode = EasingMode.EaseOut }));
        anim.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(520)),
            new QuadraticEase { EasingMode = EasingMode.EaseIn }));
        move.BeginAnimation(TranslateTransform.YProperty, anim);
    }

    void Item_RightClick(object sender, MouseButtonEventArgs e)
    {
        DockLabel.HideNow();
        var item = ItemOf(sender);
        if (item == null) return;
        e.Handled = true;
        var menu = new ContextMenu { PlacementTarget = (UIElement)sender, Placement = PlacementMode.Top, VerticalOffset = -4 };

        if (item.IsLaunchpad)
            menu.Items.Add(Item("Aç", LaunchpadWindow.Toggle));
        else if (item.IsDownloads)
            menu.Items.Add(Item("İndirilenler klasörünü aç", () => Launch(item)));
        else if (item.IsTrash)
        {
            menu.Items.Add(Item("Aç", () => Launch(item)));
            menu.Items.Add(Item("Çöp Kutusunu Boşalt…", () => SHEmptyRecycleBin(hwnd, null, 0)));
        }
        else
        {
            var wins = item.Windows.Where(IsWindow).Take(12).ToList();
            foreach (var w in wins)
            {
                var title = WindowTitle(w);
                if (title.Length > 60) title = title[..57] + "…";
                menu.Items.Add(Item(title, () => ActivateWindow(w)));
            }
            if (wins.Count > 0) menu.Items.Add(new Separator());

            if (!string.IsNullOrEmpty(item.Launch))
                menu.Items.Add(Item(wins.Count > 0 ? "Yeni Pencere" : "Aç", () => Launch(item)));

            var keep = new MenuItem { Header = "Dock'ta Tut", IsCheckable = true, IsChecked = item.IsPinned };
            keep.Click += (_, _) => TogglePin(item);
            menu.Items.Add(keep);

            if (item.ExePath != null && File.Exists(item.ExePath))
                menu.Items.Add(Item("Dosya Konumunu Göster", () =>
                    Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{item.ExePath}\"") { UseShellExecute = true })));

            if (wins.Count > 0)
            {
                menu.Items.Add(new Separator());
                menu.Items.Add(Item("Çık", () => { foreach (var w in wins) PostMessage(w, WM_CLOSE, IntPtr.Zero, IntPtr.Zero); }));
            }
        }
        TrackMenu(menu);
        menu.IsOpen = true;
    }

    static MenuItem Item(string header, Action action)
    {
        var m = new MenuItem { Header = header };
        m.Click += (_, _) => { try { action(); } catch (Exception ex) { App.Log(ex); } };
        return m;
    }

    void TogglePin(DockItem item)
    {
        if (item.IsPinned)
        {
            item.IsPinned = false;
            items.Remove(item);
        }
        else
        {
            item.IsPinned = true;
            extras.Remove(item);
            items.Add(item);
        }
        SavePinned();
        frequentAt = DateTime.MinValue; // en çok kullanılanlar listesini sabitlenenlere göre yeniden hesapla
        RefreshRunning();
        Place();
    }

    void SavePinned()
    {
        App.Config.Pinned = items.Where(i => i.IsPinned)
            .Select(i => new PinnedApp { Name = i.Name, Launch = i.Launch ?? "", Id = i.Id, Icon = i.IconFile })
            .ToList();
        App.Config.Save();
    }

    // ---------------------------------------------------------------- Sürükle-bırak ile ekleme
    void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Link : DragDropEffects.None;
        e.Handled = true;
    }

    void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        int px = (int)IconPx;
        foreach (var path in files)
        {
            string? exe = path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? path
                        : path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? ResolveShortcut(path) : null;
            if (exe != null && !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) exe = null;
            string id = exe ?? path;

            var existing = AllItems.FirstOrDefault(i => string.Equals(i.Id, id, StringComparison.OrdinalIgnoreCase));
            if (existing != null) { if (!existing.IsPinned) TogglePin(existing); continue; }

            string name = exe != null ? AppNames.For(exe, exe, IntPtr.Zero) : Path.GetFileNameWithoutExtension(path);
            if (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) name = Path.GetFileNameWithoutExtension(path);

            var item = new DockItem
            {
                Name = name, Launch = path, Id = id, ExePath = exe, IsPinned = true,
                Icon = IconLoader.ForApp(id, exe, path, IntPtr.Zero, px) ?? IconLoader.ForPath(path, px),
            };
            items.Add(item);
        }
        SavePinned();
        frequentAt = DateTime.MinValue;
        RefreshRunning();
        Place();
    }
}
