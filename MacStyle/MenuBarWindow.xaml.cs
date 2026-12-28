using System.Diagnostics;
using System.Globalization;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using static MacStyle.Native;

namespace MacStyle;

public partial class MenuBarWindow : Window
{
    public const double BarHeight = 26;

    IntPtr hwnd;
    AppBar? appBar;
    readonly DispatcherTimer clock = new(DispatcherPriority.Background);
    readonly List<IntPtr> powerNotifications = new();
    static readonly uint TaskbarCreated = RegisterWindowMessage("TaskbarCreated");

    public MenuBarWindow()
    {
        InitializeComponent();
        OpenOnPress(Root);
        clock.Tick += (_, _) => UpdateClock();
        SourceInitialized += OnSourceInitialized;
        App.Foreground.Changed += UpdateActiveApp;
        App.Foreground.Changed += _ => UpdateLanguage();
        traySoon.Tick += (_, _) => { traySoon.Stop(); RefreshTray(); };
        MouseEnter += (_, _) => RefreshTraySoon();
        App.EnergySaverChanged += ApplyBackdrop;
        NetworkChange.NetworkAddressChanged += (_, _) => Dispatcher.BeginInvoke(UpdateNetwork);
        NetworkChange.NetworkAvailabilityChanged += (_, _) => Dispatcher.BeginInvoke(UpdateNetwork);
        DpiChanged += (_, _) => Place();
    }

    /// <summary>Menü çubuğu penceresi (panellerin "dışarı tıklama" kontrolünde içeride sayılır).</summary>
    public static IntPtr Handle { get; private set; }

    void OnSourceInitialized(object? sender, EventArgs e)
    {
        hwnd = new WindowInteropHelper(this).Handle;
        Handle = hwnd;
        Instance = this;
        ShellWindow.Prepare(hwnd, rounded: false);
        HwndSource.FromHwnd(hwnd)!.AddHook(WndProc);

        App.Perf("bar src");
        appBar = new AppBar(hwnd, ABE_TOP);
        appBar.Register();
        App.Perf("bar appbar");
        appBar.PositionChanged += Place;
        appBar.FullscreenChanged += fs =>
        {
            SetWindowPos(hwnd, fs ? HWND_NOTOPMOST : HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            App.RaiseFullscreen(fs);
        };

        foreach (var g in new[] { GUID_BATTERY_PERCENTAGE_REMAINING, GUID_ACDC_POWER_SOURCE, GUID_CONSOLE_DISPLAY_STATE, GUID_POWER_SAVING_STATUS, GUID_ENERGY_SAVER_STATUS })
        {
            var guid = g;
            var h = RegisterPowerSettingNotification(hwnd, ref guid, 0);
            if (h != IntPtr.Zero) powerNotifications.Add(h);
        }

        // Ekran kilitlenince haber al (Mac tarzı kilit ekranı: LockApp'e DLL yüklenir)
        WTSRegisterSessionNotification(hwnd, 0 /*NOTIFY_FOR_THIS_SESSION*/);

        // Alt+Boşluk: arama (macOS'ta Cmd+Boşluk). Kısayol tuşu olay tabanlıdır, klavyeyi izlemez.
        RegisterHotKey(hwnd, 1, MOD_ALT | MOD_NOREPEAT, 0x20);
        RegisterHotKey(hwnd, 2, MOD_ALT | MOD_NOREPEAT, 0x72); // Alt+F3: Mission Control
        RefreshClipboard();
        MacStyle.Focus.Changed += UpdateFocus;
        UpdateFocus();

        App.Perf("bar notif");
        Place();
        App.Perf("bar place");
        ApplyBackdrop();
        UpdatePower();
        App.Perf("bar power");
        UpdateNetwork();
        App.Perf("bar net");
        UpdateClock();
        UpdateActiveApp(App.Foreground.Current);
        App.Perf("bar active");
        UpdateLanguage();
        if (!Showcase.Active) { WatchTray(); RefreshTray(); }
    }

    // ---------------------------------------------------------------- Bildirim alanı simgeleri
    readonly DispatcherTimer traySoon = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(400) };
    WinEventProc? trayProc; // GC'ye karşı tutulur
    IntPtr trayHook;
    string traySignature = "";
    bool trayReading, trayExpanded;

    public void RefreshTraySoon() { if (App.Config.ShowTrayIcons && !traySoon.IsEnabled) traySoon.Start(); }

    /// <summary>Simge eklenince/değişince görev çubuğunun iş parçacığından olay gelir; sürekli yoklama yok.</summary>
    void WatchTray()
    {
        if (trayHook != IntPtr.Zero) UnhookWinEvent(trayHook);
        trayHook = IntPtr.Zero;
        var tray = FindWindow("Shell_TrayWnd", null);
        if (tray == IntPtr.Zero) return;
        uint tid = GetWindowThreadProcessId(tray, out uint pid);
        trayProc = (_, _, h, _, _, _, _) => { if (h != IntPtr.Zero && ClassName(h) == "ToolbarWindow32") RefreshTraySoon(); };
        trayHook = SetWinEventHook(0x8000 /*CREATE*/, 0x800C /*NAMECHANGE*/, IntPtr.Zero, trayProc, pid, tid, WINEVENT_OUTOFCONTEXT);
    }

    public async void RefreshTray()
    {
        if (!App.Config.ShowTrayIcons) { TrayHost.Children.Clear(); traySignature = ""; TrayMore.Visibility = Visibility.Collapsed; return; }
        if (trayReading) return;
        trayReading = true;
        try
        {
            var (supported, icons) = await Task.Run(() => (Tray.Supported, Tray.Read().Where(i => !Tray.AlreadyInBar(i)).ToList()));
            int fit = Math.Max(4, (int)(SystemParameters.PrimaryScreenWidth / 4 / 25));
            if (App.Config.DynamicIsland) fit = Math.Clamp((int)((SystemParameters.PrimaryScreenWidth / 2 - 430) / 25), 2, fit); // ortadaki adaya binmesin
            bool more = icons.Count > fit;
            TrayMore.Visibility = more || !supported ? Visibility.Visible : Visibility.Collapsed;
            TrayMore.ToolTip = supported ? (trayExpanded ? "Daha az simge" : "Tüm simgeler") : "Windows simgelerini göster";
            TrayMoreIcon.Text = trayExpanded ? "\uE76C" : "\uE76B";
            var shown = more && !trayExpanded ? icons.Take(fit).ToList() : icons;
            string sig = string.Join("|", shown.Select(i => $"{i.Toolbar}:{i.Command}:{i.Handle}:{i.Tip}"));
            if (sig == traySignature) return;
            traySignature = sig;
            TrayHost.Children.Clear();
            foreach (var i in shown) TrayHost.Children.Add(TrayButton(i));
        }
        catch (Exception ex) { App.Log(ex); }
        finally { trayReading = false; }
    }

    static FrameworkElement TrayButton(Tray.Icon icon)
    {
        bool mono = App.Config.MonoTrayIcons;
        // Windows'un kendi simgeleri (ses, USB) bizim çizimimizle; programlarınki tek renk (Ayarlar'dan renkli yapılabilir)
        string? kind = mono && ProcessPath(icon.OwnerPid)?.EndsWith(@"\explorer.exe", StringComparison.OrdinalIgnoreCase) == true ? Icons.ForSystemTray(icon.Tip) : null;
        FrameworkElement img = kind != null ? new IconView { Kind = kind, Width = 18, Height = 18 } : new Image { Source = mono ? Icons.Mono(icon.Image) : icon.Image, Width = 16, Height = 16 };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        var b = new Border { Child = img, Padding = new Thickness(4, 0, 4, 0), Margin = new Thickness(0, 3, 0, 3), CornerRadius = new CornerRadius(6), Background = Brushes.Transparent };
        if (icon.Tip.Length > 0) b.ToolTip = icon.Tip;
        b.MouseEnter += (_, _) => b.Background = new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF));
        b.MouseLeave += (_, _) => b.Background = Brushes.Transparent;
        b.MouseLeftButtonDown += (_, e) => { e.Handled = true; Tray.Click(icon, right: false, twice: e.ClickCount == 2); };
        b.MouseRightButtonUp += (_, e) => { e.Handled = true; Tray.Click(icon, right: true); };
        return b;
    }

    void TrayMore_Click(object sender, RoutedEventArgs e)
    {
        if (!Tray.Supported) { TaskbarHider.Peek(); return; }
        trayExpanded = !trayExpanded;
        traySignature = "";
        RefreshTray();
    }

    // ---------------------------------------------------------------- Klavye dili
    /// <summary>Dili değişecek pencere: öndeki uygulama (bizim panelimiz öndeyse arkasındaki).</summary>
    static IntPtr TypingWindow()
    {
        var fg = GetForegroundWindow();
        return fg == IntPtr.Zero || WindowTracker.IsOwn(fg) ? App.Foreground.LastExternal : fg;
    }

    public void UpdateLanguage()
    {
        try
        {
            var all = KeyboardLanguage.Layouts();
            LangButton.Visibility = all.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
            if (all.Length < 2) return;
            var cur = KeyboardLanguage.Of(TypingWindow());
            if (cur == IntPtr.Zero) { if (LangText.Text.Length == 0) LangText.Text = KeyboardLanguage.Short(all[0], all); return; }
            LangText.Text = KeyboardLanguage.Short(cur, all);
            LangButton.ToolTip = KeyboardLanguage.Name(cur);
        }
        catch (Exception ex) { App.Log(ex); }
    }

    void Lang_Click(object sender, RoutedEventArgs e)
    {
        var target = TypingWindow();
        var cur = KeyboardLanguage.Of(target);
        var menu = new ContextMenu { PlacementTarget = LangButton, Placement = PlacementMode.Bottom, VerticalOffset = 2 };
        foreach (var hkl in KeyboardLanguage.Layouts())
        {
            var m = Item(KeyboardLanguage.Name(hkl), async () => { KeyboardLanguage.Switch(target, hkl); await Task.Delay(200); UpdateLanguage(); });
            m.IsChecked = hkl == cur;
            menu.Items.Add(m);
        }
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Dil Ayarları…", () => Open("ms-settings:regionlanguage")));
        menu.IsOpen = true;
    }

    protected override void OnClosed(EventArgs e)
    {
        clock.Stop();
        traySoon.Stop();
        if (trayHook != IntPtr.Zero) UnhookWinEvent(trayHook);
        for (int i = 1; i <= 3; i++) UnregisterHotKey(hwnd, i);
        ClipboardHistory.Stop();
        MacStyle.Focus.Changed -= UpdateFocus;
        WTSUnRegisterSessionNotification(hwnd);
        foreach (var h in powerNotifications) UnregisterPowerSettingNotification(h);
        powerNotifications.Clear();
        appBar?.Unregister();
        base.OnClosed(e);
    }

    void Place()
    {
        if (appBar == null) return;
        double scale = ShellWindow.Scale(this);
        int h = (int)Math.Round(BarHeight * scale);
        var rc = appBar.Reserve(h);
        SetWindowPos(hwnd, HWND_TOPMOST, rc.Left, rc.Top, rc.Right - rc.Left, h, SWP_NOACTIVATE | SWP_SHOWWINDOW);
        FitCenter();
        DynamicIsland.Place();
    }

    /// <summary>Uygulama adı ve program simgeleri ortadaki adaya binmesin.</summary>
    internal void FitCenter()
    {
        AppName.MaxWidth = App.Config.DynamicIsland ? Math.Clamp(SystemParameters.PrimaryScreenWidth / 2 - 170, 80, 420) : 420;
        traySignature = "";
        RefreshTraySoon();
    }

    internal void ApplyBackdrop()
    {
        bool on = App.UseTranslucency;
        // macOS Tahoe: menü çubuğu tamamen şeffaf; arkasında doğrudan duvar kağıdı görünür.
        // Beyaz yazı her duvar kağıdında okunsun diye üstte çok hafif bir gölgelenme + yazı gölgesi.
        if (on)
        {
            // Duvar kağıdının üstü açık renkse gölgelenme koyulaşır, yoksa beyaz yazı kaybolur
            double light = Math.Clamp(((Widgets.Wallpaper?.TopLuma ?? 0) - 0.45) / 0.35, 0, 1);
            var g = new LinearGradientBrush(Color.FromArgb((byte)(0x38 + 0x60 * light), 0, 0, 0), Color.FromArgb((byte)(0x06 + 0x6A * light), 0, 0, 0), 90);
            g.Freeze();
            Root.Background = g;
            Root.Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                BlurRadius = 5, ShadowDepth = 0, Opacity = 0.45, Color = Colors.Black,
                RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance,
            };
        }
        else
        {
            Root.Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x1E, 0x20));
            Root.Effect = null;
        }
    }

    IntPtr WndProc(IntPtr h, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (DebugStats.Enabled) DebugStats.Hit($"bar msg 0x{msg:X}" + (msg == WM_POWERBROADCAST ? $" w={wParam}" : ""));
        if (appBar != null && appBar.HandleMessage(msg, wParam, lParam)) { handled = true; return IntPtr.Zero; }

        // Duvar kağıdı değişti: widget camı ve (açıksa) kilit ekranı resmi güncellensin
        if (msg == 0x001A /*WM_SETTINGCHANGE*/ && (int)wParam == 0x0014 /*SPI_SETDESKWALLPAPER*/)
        {
            Widgets.RefreshWallpaper();
            DockWindow.Instance?.OnWallpaperChanged();
            LockScreenStyle.OnWallpaperChanged();
        }

        if (msg == WM_POWERBROADCAST)
        {
            if ((int)wParam == PBT_POWERSETTINGCHANGE)
            {
                var s = Marshal.PtrToStructure<POWERBROADCAST_SETTING>(lParam);
                if (s.PowerSetting == GUID_CONSOLE_DISPLAY_STATE)
                {
                    // Ekran kapalıyken saati hiç uyandırma.
                    if (s.Data == 0) clock.Stop(); else { UpdateClock(); UpdatePower(); }
                }
                else if (s.PowerSetting == GUID_POWER_SAVING_STATUS || s.PowerSetting == GUID_ENERGY_SAVER_STATUS)
                    App.RefreshEnergySaver();
                else
                    UpdatePower();
            }
            else if ((int)wParam == PBT_APMPOWERSTATUSCHANGE) UpdatePower();
        }
        else if (msg == 0x02B1 /*WM_WTSSESSION_CHANGE*/ && (int)wParam == 7 /*WTS_SESSION_LOCK*/)
            LockScreenMod.OnLocked();
        else if (msg == 0x02B1 /*WM_WTSSESSION_CHANGE*/ && (int)wParam == 8 /*WTS_SESSION_UNLOCK*/)
            LockScreenMod.OnUnlocked();
        else if (msg == WM_HOTKEY && (int)wParam == 1)
            OpenSearch();
        else if (msg == WM_HOTKEY && (int)wParam == 2)
            MissionControl.Toggle();
        else if (msg == WM_HOTKEY && (int)wParam == 3)
            OpenClipboard();
        else if (msg == ClipboardHistory.WM_CLIPBOARDUPDATE)
            ClipboardHistory.OnChanged();
        else if (msg == WM_DISPLAYCHANGE)
            Dispatcher.BeginInvoke(Place, DispatcherPriority.Background);
        else if (msg == TaskbarCreated)
        {
            // Explorer yeniden başladı: kaydı yenile, görev çubuğunu tekrar gizle.
            if (App.Config.HideWindowsTaskbar) TaskbarHider.Hide();
            appBar?.Unregister();
            appBar?.Register();
            Place();
            WatchTray();
            traySignature = "";
            RefreshTraySoon();
        }
        return IntPtr.Zero;
    }

    // ---------------------------------------------------------------- Saat
    void UpdateClock()
    {
        var now = DateTime.Now;
        App.RaiseMinute();
        Widgets.CheckWallpaper();
        RefreshTraySoon();
        ClockText.Text = now.ToString(App.Config.ClockFormat, CultureInfo.CurrentCulture);
        // Sadece bir sonraki dakikanın başında uyan.
        clock.Interval = TimeSpan.FromMilliseconds(60_000 - (now.Second * 1000 + now.Millisecond) + 30);
        clock.Start();
    }

    // ---------------------------------------------------------------- Pil
    void UpdatePower()
    {
        DebugStats.Hit("UpdatePower");
        App.RaisePower();
        if (!GetSystemPowerStatus(out var st) || (st.BatteryFlag & 128) != 0 || st.BatteryLifePercent > 100)
        {
            BatteryButton.Visibility = Visibility.Collapsed;
            return;
        }
        int pct = st.BatteryLifePercent;
        bool plugged = st.ACLineStatus == 1;
        bool charging = (st.BatteryFlag & 8) != 0;

        BatteryButton.Visibility = Visibility.Visible;
        BatteryText.Visibility = App.Config.ShowBatteryPercent ? Visibility.Visible : Visibility.Collapsed;
        BatteryText.Text = string.Format(CultureInfo.CurrentCulture, "{0:P0}", pct / 100.0);
        BatteryFill.Width = Math.Max(1.5, 17 * pct / 100.0);
        Bolt.Visibility = plugged ? Visibility.Visible : Visibility.Collapsed;

        Color fill = App.EnergySaver ? Color.FromRgb(0xFF, 0xD6, 0x0A)
                   : plugged && charging ? Color.FromRgb(0x30, 0xD1, 0x58)
                   : !plugged && pct <= 20 ? Color.FromRgb(0xFF, 0x45, 0x3A)
                   : Color.FromArgb(0xF2, 0xFF, 0xFF, 0xFF);
        BatteryFill.Background = new SolidColorBrush(fill);

        string state = plugged ? (charging ? "Şarj oluyor" : "Prize takılı") : "Pil";
        string time = !plugged && st.BatteryLifeTime > 0 ? $" — yaklaşık {TimeSpan.FromSeconds(st.BatteryLifeTime):h\\:mm} kaldı" : "";
        BatteryButton.ToolTip = $"{state}: %{pct}{time}" + (App.EnergySaver ? "\nEnerji tasarrufu açık" : "");
    }

    // ---------------------------------------------------------------- Ağ
    void UpdateNetwork()
    {
        DebugStats.Hit("UpdateNetwork");
        bool wifi = false, ethernet = false;
        string? ssidName = null;
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211) { wifi = true; ssidName ??= ni.Name; }
                else if (ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet && !ni.Description.Contains("Virtual", StringComparison.OrdinalIgnoreCase)
                         && !ni.Description.Contains("Hyper-V", StringComparison.OrdinalIgnoreCase)) ethernet = true;
            }
        }
        catch { }

        NetIcon.Kind = !wifi && ethernet ? "ethernet" : "wifi";
        NetIcon.Opacity = wifi || ethernet ? 1.0 : 0.35;
        NetButton.ToolTip = wifi ? "Wi-Fi bağlı" : ethernet ? "Ethernet bağlı" : "Bağlantı yok";
    }

    // ---------------------------------------------------------------- Aktif uygulama
    void UpdateActiveApp(IntPtr fg)
    {
        DebugStats.Hit("UpdateActiveApp");
        if (fg == IntPtr.Zero) return;
        string cls = ClassName(fg);
        if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
        {
            AppName.Text = "Masaüstü";
            return;
        }
        var (id, exe) = WindowTracker.Identify(fg);
        if (id == null) { var t = WindowTitle(fg); if (t.Length > 0) AppName.Text = t; return; }
        AppName.Text = AppNames.For(id, exe, fg);
    }

    // ---------------------------------------------------------------- Tıklamalar
    /// <summary>
    /// macOS'taki gibi menüler fareye BASILDIĞI anda açılsın. (Ayrıca odak almayan pencerede
    /// WPF'in ilk tıklamada Click üretmeme sorununu da ortadan kaldırır.)
    /// </summary>
    static void OpenOnPress(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is Button b)
                b.PreviewMouseLeftButtonDown += (_, e) =>
                {
                    e.Handled = true;
                    b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, b));
                };
            OpenOnPress(child);
        }
    }

    // Paneller menü çubuğunun altından açılır (Windows'un alttan açılan panelleri yerine).
    ControlCenterWindow? controlCenter;
    WifiWindow? wifi;
    CalendarWindow? calendar;
    SearchWindow? search;
    BatteryWindow? battery;
    NotificationCenterWindow? notificationCenter;
    SpeedWindow? speed;
    public static MenuBarWindow? Instance { get; private set; }
    [DllImport("wtsapi32.dll")] static extern bool WTSRegisterSessionNotification(IntPtr hwnd, int flags);
    [DllImport("wtsapi32.dll")] static extern bool WTSUnRegisterSessionNotification(IntPtr hwnd);

    // Not: Açık paneli burada önceden kapatmıyoruz. Önce yenisi açılır (odağı alır), eskisi kendiliğinden kapanır;
    // aksi halde odak arkadaki uygulamaya kayıp yeni panel açılamıyordu.
    void OpenSearch() => PopupPanel.Toggle(ref search, () => new SearchWindow());
    public void OpenBattery() => PopupPanel.Toggle(ref battery, () => new BatteryWindow());
    void Battery_Click(object sender, RoutedEventArgs e) => OpenBattery();

    ClipboardWindow? clipboard;
    public void OpenClipboard() => PopupPanel.Toggle(ref clipboard, () => new ClipboardWindow());

    /// <summary>Pano geçmişi ayarı değişti: dinlemeyi ve Alt+V kısayolunu aç/kapat.</summary>
    public void RefreshClipboard()
    {
        UnregisterHotKey(hwnd, 3);
        if (!App.Config.ClipboardHistory) { ClipboardHistory.Stop(); return; }
        ClipboardHistory.Start(hwnd);
        RegisterHotKey(hwnd, 3, MOD_ALT | MOD_NOREPEAT, 0x56);
    }

    FocusWindow? focus;
    public void OpenFocus() => PopupPanel.Toggle(ref focus, () => new FocusWindow());
    void Focus_Click(object sender, RoutedEventArgs e) => OpenFocus();
    void UpdateFocus()
    {
        FocusButton.Visibility = MacStyle.Focus.On ? Visibility.Visible : Visibility.Collapsed;
        if (MacStyle.Focus.Current is not { } m) return;
        FocusIcon.Kind = m.Icon;
        FocusButton.ToolTip = $"{m.Name}: {MacStyle.Focus.Status}";
    }

    void QuickSettings_Click(object sender, RoutedEventArgs e) => OpenControlCenter(false);
    void Wifi_Click(object sender, RoutedEventArgs e) => PopupPanel.Toggle(ref wifi, () => new WifiWindow());
    void Search_Click(object sender, RoutedEventArgs e) => OpenSearch();

    void OpenControlCenter(bool wifi)
    {
        if (controlCenter != null && !controlCenter.IsVisible) controlCenter.ExpandWifi = wifi;
        PopupPanel.Toggle(ref controlCenter, () => new ControlCenterWindow(wifi));
    }

    /// <summary>
    /// Açılıştan kısa süre sonra, boştayken panelleri ekran dışında bir kez hazırlar (pencere + çizim yüzeyi).
    /// Sonra hep aynı pencereler gizlenip gösterilir: tıklayınca anında açılırlar.
    /// </summary>
    public void PrewarmPanels()
    {
        var steps = new Action[]
        {
            () => PopupPanel.Prepare(ref mainMenu, () => new MainMenuWindow()),
            () => PopupPanel.Prepare(ref controlCenter, () => new ControlCenterWindow(false)),
            () => PopupPanel.Prepare(ref battery, () => new BatteryWindow()),
            () => PopupPanel.Prepare(ref wifi, () => new WifiWindow()),
            () => PopupPanel.Prepare(ref calendar, () => new CalendarWindow()),
            () => PopupPanel.Prepare(ref search, () => new SearchWindow()),
            () => PopupPanel.Prepare(ref notificationCenter, () => new NotificationCenterWindow()),
            LaunchpadWindow.Prewarm, // ızgara + simgeler arka planda hazırlanır
        };
        int i = 0;
        void Next()
        {
            if (i >= steps.Length)
            {
                if (App.PerfOn)
                {
                    using var pr = System.Diagnostics.Process.GetCurrentProcess();
                    App.Perf($"mem: gc={GC.GetTotalMemory(true) / 1048576}MB private={pr.PrivateMemorySize64 / 1048576}MB ws={pr.WorkingSet64 / 1048576}MB");
                }
                return;
            }
            try { steps[i++](); } catch (Exception ex) { App.Log(ex); }
            if (App.PerfOn) { using var pr2 = System.Diagnostics.Process.GetCurrentProcess(); App.Perf($"prewarm {i}: private={pr2.PrivateMemorySize64 / 1048576}MB"); }
            Dispatcher.BeginInvoke(Next, DispatcherPriority.ApplicationIdle);
        }
        Dispatcher.BeginInvoke(Next, DispatcherPriority.ApplicationIdle);
    }

    // macOS gibi: saate tıklayınca Bildirim Merkezi açılır (takvim, içindeki takvim widget'ından açılır)
    void Clock_Click(object sender, RoutedEventArgs e) => OpenNotificationCenter();
    public void OpenNotificationCenter() => PopupPanel.Toggle(ref notificationCenter, () => new NotificationCenterWindow());
    public void OpenCalendar() => PopupPanel.Toggle(ref calendar, () => new CalendarWindow());

    MainMenuWindow? mainMenu;
    void Logo_Click(object sender, RoutedEventArgs e) => PopupPanel.Toggle(ref mainMenu, () => new MainMenuWindow());
    public void OpenSpeed() => PopupPanel.Toggle(ref speed, () => new SpeedWindow());
    public void ResetTray() { traySignature = ""; RefreshTray(); }

    internal static async void UpdateNow()
    {
        if (Updater.Pending is { } pending)
        {
            Notify($"MacStyle {pending.Version.ToString(3)} kuruluyor. Birkaç saniye kapanıp kendiliğinden yeniden açılacak.");
            Updater.Install();
            return;
        }
        // Yeni sürüm bulununca hemen haber ver: indirme ~1 dk sürebilir, bitince kurulup yeniden açılır
        try
        {
            var result = await Updater.CheckAsync(manual: true, v => Application.Current.Dispatcher.BeginInvoke(() =>
                Notify($"MacStyle {v.ToString(3)} bulundu ve indiriliyor.\n\nİnince kendiliğinden kurulacak: MacStyle birkaç saniye kapanıp yeni sürümle yeniden açılacak (yaklaşık 1 dakika).")));
            if (result != null) Notify(result);
        }
        catch (Exception ex) { App.Log(ex); }
    }
    /// <summary>Bilgi mesajı. Menü çubuğu odak almadığı için kutu diğer pencerelerin arkasında kalmasın: en üstte açılır.</summary>
    /// <summary>Bilgi kutusu (Mac tarzı). İlk paragraf başlık, gerisi açıklama olur.</summary>
    internal static void Notify(string text)
    {
        int i = text.IndexOf("\n\n", StringComparison.Ordinal);
        if (i > 0) MacAlert.Info(text[..i], text[(i + 2)..]);
        else MacAlert.Info(text);
    }

    static MenuItem Item(string header, Action action)
    {
        var m = new MenuItem { Header = header };
        m.Click += (_, _) => { try { action(); } catch (Exception ex) { App.Log(ex); } };
        return m;
    }

    internal static void Open(string target) => Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });

    /// <summary>
    /// Windhawk modunun sayfası. Windows'un kilit ekranı ve Gezgin menüleri güvenli/sistem süreçlerinde çizilir;
    /// onları MacStyle değil, Windhawk'ın açık kaynak modları değiştirir (sadece Windows 11 22H2+).
    /// </summary>
    /// <summary>MacStyle'ın kendi kilit ekranı modunu (windhawk/macstyle-lockscreen.wh.cpp) panoya koyar.</summary>
    internal static void CopyLockScreenMod()
    {
        using var s = typeof(MenuBarWindow).Assembly.GetManifestResourceStream("macstyle-lockscreen.wh.cpp");
        if (s == null) { Notify("Mod dosyası bulunamadı."); return; }
        Clipboard.SetText(new StreamReader(s).ReadToEnd());
        bool installed = File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Windhawk", "windhawk.exe"));
        Notify("Mac kilit ekranı modunun kodu panoya kopyalandı.\n\n" +
               (installed ? "" : "1. Önce Windhawk'ı kurun: windhawk.net (açılıyor)\n") +
               "• Windhawk'ta sağ üstteki \"Create a New Mod\" (Yeni Mod Oluştur) düğmesine basın.\n" +
               "• Açılan düzenleyicideki her şeyi silip Ctrl+V ile yapıştırın.\n" +
               "• Soldaki \"Compile Mod\" (Derle) düğmesine basın, sonra \"Exit Editing Mode\" deyin.\n" +
               "• Ekranı kilitleyip (Win+L) deneyin. Ayarlar sekmesinden saat boyutu ve konumu değişir.");
        if (!installed) Open("https://windhawk.net");
    }

    internal static void OpenWindhawk(string mod)
    {
        if (Environment.OSVersion.Version.Build < 22621)
        {
            Notify("Bu mod sadece Windows 11 22H2 ve sonrasında çalışıyor. Bu bilgisayar Windows 10.\n\nKilit ekranı için bu menüdeki \"Mac kilit ekranı modu (Windows 10 ve 11)\" seçeneğini kullanın.");
            return;
        }
        bool installed = File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Windhawk", "windhawk.exe"));
        if (!installed) Notify("Önce Windhawk'ı kurun (windhawk.net, ücretsiz). Sonra bu menüden modu açıp Windhawk'ta \"Yükle\" deyin.");
        Open(installed ? $"https://windhawk.net/mods/{mod}" : "https://windhawk.net");
    }
    internal static void Run(string exe, string args) => Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true });

    internal static void Confirm(string title, string message, string primary, Action action)
    {
        if (MacAlert.Ask(title, message, primary)) action();
    }

    /// <summary>
    /// Modern Standby'lı (S0) cihazlarda ekranı kapatmak bilgisayarı bekleme moduna sokar —
    /// güç düğmesine basmakla aynı.
    /// </summary>
    internal static void Sleep() => PostMessage(HWND_BROADCAST, WM_SYSCOMMAND, new IntPtr(SC_MONITORPOWER), new IntPtr(2));
}
