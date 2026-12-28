using System.Windows;
using Microsoft.Win32;

namespace MacStyle;

public partial class App : Application
{
    Mutex? mutex;
    MenuBarWindow? bar;
    DockWindow? dock;
    bool cleanedUp;

    public static Config Config { get; private set; } = null!;
    internal static ForegroundTracker Foreground { get; } = new();

    /// <summary>Windows "Enerji tasarrufu" açık mı? Açıkken bulanıklık kapatılır.</summary>
    public static bool EnergySaver { get; private set; }
    public static event Action? EnergySaverChanged;
    static readonly System.Diagnostics.Stopwatch perfClock = System.Diagnostics.Stopwatch.StartNew();
    /// <summary>Geliştirme: MACSTYLE_PERF ortam değişkeni varsa süre ölçümlerini yazar.</summary>
    public static readonly bool PerfOn = Environment.GetEnvironmentVariable("MACSTYLE_PERF") != null;
    /// <summary>Geliştirme (MACSTYLE_PERF): arayüz iş parçacığında 8 ms'den uzun süren her işi kaydeder.</summary>
    static void WatchSlowOperations()
    {
        var started = new Dictionary<System.Windows.Threading.DispatcherOperation, long>();
        var hooks = Current.Dispatcher.Hooks;
        hooks.OperationStarted += (_, e) => started[e.Operation] = System.Diagnostics.Stopwatch.GetTimestamp();
        hooks.OperationCompleted += (_, e) =>
        {
            if (!started.Remove(e.Operation, out long t0)) return;
            double ms = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            if (ms < 8) return;
            const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            var m = e.Operation.GetType().GetField("_method", F)?.GetValue(e.Operation) as Delegate;
            string what = $"{m?.Method.DeclaringType?.Name}.{m?.Method.Name}";
            // Zamanlayıcı: hangi Tick işleyicisi?
            if (e.Operation.GetType().GetField("_args", F)?.GetValue(e.Operation) is System.Windows.Threading.DispatcherTimer timer
                && typeof(System.Windows.Threading.DispatcherTimer).GetField("Tick", F)?.GetValue(timer) is Delegate tick)
                what = "timer " + timer.Interval.TotalMilliseconds + "ms → " + string.Join(", ", tick.GetInvocationList().Select(d => $"{d.Method.DeclaringType?.FullName}.{d.Method.Name}"));
            Perf($"YAVAŞ {ms:F0}ms {e.Operation.Priority} {what}");
        };
        hooks.OperationAborted += (_, e) => started.Remove(e.Operation);
    }

    public static void Perf(string what)
    {
        if (!PerfOn) return;
        try { File.AppendAllText(Path.Combine(MacStyle.Config.Dir, "perf.log"), $"{perfClock.ElapsedMilliseconds,7} ms  {what}\n"); } catch { }
    }

    /// <summary>Durumu doğrudan Windows'tan okur (bildirimdeki değere güvenmek yerine).</summary>
    public static void RefreshEnergySaver()
    {
        bool on;
        try { on = PowerControl.EnergySaverOn; }
        catch { return; }
        SetEnergySaver(on);
    }

    public static void SetEnergySaver(bool on)
    {
        if (EnergySaver == on) return;
        EnergySaver = on;
        EnergySaverChanged?.Invoke();
    }

    public static bool UseTranslucency => Config.Translucent && !Config.LowPower;
    /// <summary>Dock büyütme oranı (eski PC modunda kapalı).</summary>
    public static double Magnification => Config.LowPower ? 1 : Config.Magnification;

    public static void RefreshAppearance() => EnergySaverChanged?.Invoke();

    /// <summary>Tam ekran uygulama (oyun, video) açıldı/kapandı.</summary>
    public static event Action<bool>? FullscreenChanged;
    /// <summary>Menü çubuğunun dakika saatinden (ek zamanlayıcı yok; ekran kapalıyken durur).</summary>
    public static event Action? MinuteTick;
    public static void RaiseMinute() => MinuteTick?.Invoke();
    /// <summary>Pil/şarj durumu değişti (Windows güç bildiriminden).</summary>
    public static event Action? PowerChanged;
    public static void RaisePower() => PowerChanged?.Invoke();
    public static bool IsFullscreen { get; private set; }
    public static void RaiseFullscreen(bool fs) { IsFullscreen = fs; FullscreenChanged?.Invoke(fs); }

    protected override void OnStartup(StartupEventArgs e)
    {
        // Geliştirme: panelleri ekran dışında açıp PNG'ye kaydeder (kullanıcının ekranına dokunmadan test).
        if (e.Args.Length == 2 && e.Args[0] == "--snapshot") { _ = Snapshot.Run(e.Args[1]); return; }
        // Geliştirme: panelleri gerçek ekranda (odak almadan) açıp bulanıklıkla birlikte ekran görüntüsünü kaydeder.
        if (e.Args.Length == 2 && e.Args[0] == "--live") { _ = Snapshot.Live(e.Args[1]); return; }
        if (e.Args.Length == 2 && e.Args[0] == "--diag")
        {
            try { File.WriteAllText(e.Args[1], SystemTweaks.Diagnose()); } catch (Exception ex) { File.WriteAllText(e.Args[1], ex.ToString()); }
            Shutdown(); return;
        }
        // Geliştirme: ekranda bir şey göstermeden yeni parçaları dener, sonucu dosyaya yazar:  --selftest <dosya>
        if (e.Args.Length == 2 && e.Args[0] == "--selftest") { _ = SelfTest.Run(e.Args[1]); return; }
        if (e.Args.Length == 2 && e.Args[0] == "--switchtest") { _ = Snapshot.SwitchTest(e.Args[1]); return; }
        // Geliştirme: README görselleri (gerçek arayüz, verilen duvar kağıdının üstünde; ekranda hiçbir şey görünmez)
        // Geliştirme: menüdeki duvar kağıdı seçimini dener:  --wallpaper <dosya adı>
        if (e.Args.Length == 2 && e.Args[0] == "--wallpaper")
        {
            try { Wallpapers.Apply(e.Args[1]); } catch (Exception ex) { Log(ex); Shutdown(1); return; }
            Shutdown(0); return;
        }
        // Geliştirme: yeni bildirim olayı geliyor mu?  --notiftest <dosya>
        if (e.Args.Length == 2 && e.Args[0] == "--notiftest")
        {
            var log = e.Args[1];
            void W(string m) => File.AppendAllText(log, $"{DateTime.Now:HH:mm:ss.fff} {m}" + Environment.NewLine);
            try
            {
                var l = global::Windows.UI.Notifications.Management.UserNotificationListener.Current;
                W("erişim " + l.GetAccessStatus());
                l.NotificationChanged += (_, a) => W($"OLAY {a.ChangeKind} {a.UserNotificationId}");
                W("abone olundu");
            }
            catch (Exception ex) { W("HATA " + ex.GetType().Name + " " + ex.Message); }
            var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
            t.Tick += (_, _) => Shutdown();
            t.Start();
            return;
        }
        // Geliştirme: söz aramasını dener:  --lyrics <sanatçı> <şarkı> <saniye> <dosya>
        if (e.Args.Length == 5 && e.Args[0] == "--lyrics")
        {
            var (ct0, ca0) = NowPlayingView.CleanUp(e.Args[2], e.Args[1]);
            var r = Task.Run(() => Lyrics.GetAsync(ca0, ct0, "", TimeSpan.FromSeconds(int.Parse(e.Args[3])), CancellationToken.None)).GetAwaiter().GetResult();
            File.WriteAllText(e.Args[4], r == null ? "yok" : $"synced={r.Synced.Count} plain={r.Plain.Count}\n" + string.Join("\n", r.Synced.Take(4).Select(l => $"{l.At} {l.Text}")));
            Shutdown(); return;
        }
        // Geliştirme: bir widget'ı PNG olarak kaydeder:  --widgetsnap <tür> <dosya> [demo]
        if (e.Args.Length >= 3 && e.Args[0] == "--widgetsnap")
        {
            Config = Config.Load();
            if (e.Args.Length > 3) Showcase.Active = true;
            Widgets.RefreshWallpaper();
            var ww = new WidgetWindow(new WidgetConfig { Type = e.Args[1], X = 40, Y = 60 }, false);
            ww.Show();
            Dispatcher.BeginInvoke(async () =>
            {
                try
                {
                    await Task.Delay(5000);
                    double sc = ShellWindow.Scale(ww);
                    var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(ww.ActualWidth * sc), (int)(ww.ActualHeight * sc), 96 * sc, 96 * sc, System.Windows.Media.PixelFormats.Pbgra32);
                    rtb.Render(ww);
                    var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
                    using var f = File.Create(e.Args[2]);
                    enc.Save(f);
                }
                catch (Exception ex) { File.WriteAllText(e.Args[2] + ".txt", ex.ToString()); }
                Shutdown();
            });
            return;
        }
        // Geliştirme: Dock camının kendi kendini çekmediğini dener:  --glasstest <klasör>
        if (e.Args.Length == 2 && e.Args[0] == "--glasstest")
        {
            Config = Config.Load();
            Directory.CreateDirectory(e.Args[1]);
            double ic = Math.Clamp(Config.IconSize, 24, 96);
            Resources["IconSize"] = ic; Resources["ItemWidth"] = ic + 8; Resources["DockHeight"] = ic + 17; Resources["SeparatorHeight"] = ic * 0.75;
            AppBar.Disabled = true;
            var dock = new DockWindow();
            dock.Show();
            Dispatcher.BeginInvoke(async () =>
            {
                try { await Task.Delay(2500); await dock.GlassTest(e.Args[1]); }
                catch (Exception ex) { File.WriteAllText(Path.Combine(e.Args[1], "error.txt"), ex.ToString()); }
                Shutdown();
            });
            return;
        }
        // Geliştirme: Genie efektini gerçek bir pencereyle (kendi açtığı Not Defteri) dener, fareye dokunmaz:  --genietest <klasör>
        if (e.Args.Length == 2 && e.Args[0] == "--genietest")
        {
            Config = new Config();
            double ic2 = Config.IconSize;
            Resources["IconSize"] = ic2; Resources["ItemWidth"] = ic2 + 8; Resources["DockHeight"] = ic2 + 17; Resources["SeparatorHeight"] = ic2 * 0.75;
            AppBar.Disabled = true;
            Foreground.Start();
            var d2 = new DockWindow();
            d2.Show();
            Dispatcher.BeginInvoke(async () =>
            {
                try { await Task.Delay(2500); await SelfTest.GenieLive(e.Args[1]); }
                catch (Exception ex) { File.WriteAllText(Path.Combine(e.Args[1], "genie-hata.txt"), ex.ToString()); }
                Shutdown();
            });
            return;
        }
        // Geliştirme: Enerji Tasarrufu anahtarını dener:  --energysaver on|off  (çıkış kodu 0 = istenen duruma geçti)
        if (e.Args.Length == 2 && e.Args[0] == "--energysaver")
        {
            bool ok = PowerControl.SetEnergySaver(e.Args[1] == "on");
            Shutdown(ok ? 0 : 1); return;
        }
        // Mac tarzı kilit ekranını menüye tıklamadan aç/kapat:  --lockscreen on|off
        if (e.Args.Length == 2 && e.Args[0] == "--lockscreen")
        {
            Config = Config.Load();
            Dispatcher.BeginInvoke(async () =>
            {
                string? error = null;
                try { error = e.Args[1] == "on" ? await LockScreenStyle.EnableAsync() : await LockScreenStyle.DisableAsync(); }
                catch (Exception ex) { error = ex.ToString(); }
                if (error != null) Log(error);
                Shutdown(error == null ? 0 : 1);
            });
            return;
        }
        // Geliştirme: arama dizinini sorgulayıp sonuçları dosyaya yazar
        if (e.Args.Length == 3 && e.Args[0] == "--searchdump")
        {
            Config = Config.Load();
            try
            {
                SearchIndex.EnsureLoaded().Wait();
                File.WriteAllText(e.Args[2], string.Join("\n", SearchIndex.Query(e.Args[1]).Select(r => $"{r.Kind} | {r.Name} | {Path.GetFileName(r.Launch)}")));
            }
            catch (Exception ex) { File.WriteAllText(e.Args[2], ex.ToString()); }
            Shutdown(); return;
        }
        // Geliştirme: Hızlı Bakış'ı bir Gezgin görünümünde dener:  --looktest <SHELLDLL_DefView tanıtıcısı> <dosya>
        if (e.Args.Length == 3 && e.Args[0] == "--looktest")
        {
            Config = new Config();
            Dispatcher.BeginInvoke(async () =>
            {
                string res;
                try { res = (await QuickLook.Try((IntPtr)long.Parse(e.Args[1]))).ToString(); } catch (Exception ex) { res = ex.ToString(); }
                File.WriteAllText(e.Args[2], res); Shutdown();
            });
            return;
        }
        // Geliştirme: Dinamik Ada'nın bütün hâllerini ekranda göstermeden çizer:  --island <klasör> <duvar kağıdı>
        if (e.Args.Length == 3 && e.Args[0] == "--island") { _ = Showcase.RunIsland(e.Args[1], e.Args[2]); return; }
        if (e.Args.Length == 3 && e.Args[0] == "--showcase") { _ = Showcase.Run(e.Args[1], e.Args[2]); return; }

        // Kurulum/kaldırma: çalışan kopyayı kapatır, görev çubuğunu geri getirir (--uninstall: otomatik başlatmayı da siler)
        if (e.Args.Length >= 1 && e.Args[0] == "--quit")
        {
            QuitOthers();
            if (e.Args.Contains("--uninstall")) { try { AutoStart = false; } catch { } MacNotifications.Restore(); }
            Shutdown(); return;
        }

        mutex = new Mutex(true, @"Local\MacStyle.SingleInstance", out bool created);
        if (!created) { Shutdown(); return; }
        // Kurulum/güncelleme "kapan" dediğinde düzgünce kapan (görev çubuğu geri gelsin). Bekleme olay tabanlı, polling yok.
        quitSignal = new EventWaitHandle(false, EventResetMode.AutoReset, QuitSignalName);
        ThreadPool.RegisterWaitForSingleObject(quitSignal, (_, _) => Dispatcher.BeginInvoke(Quit), null, Timeout.Infinite, true);

        base.OnStartup(e);
        DispatcherUnhandledException += (_, a) => { Log(a.Exception); a.Handled = true; };
        AppDomain.CurrentDomain.UnhandledException += (_, a) => { Log(a.ExceptionObject as Exception); TaskbarHider.Restore(); };
        AppDomain.CurrentDomain.ProcessExit += (_, _) => TaskbarHider.Restore();
        SessionEnding += (_, _) => Cleanup();

        Config = Config.Load();
        double icon = Math.Clamp(Config.IconSize, 24, 96);
        Resources["IconSize"] = icon;
        Resources["ItemWidth"] = icon + 8;
        Resources["DockHeight"] = icon + 17;
        Resources["SeparatorHeight"] = icon * 0.75;

        if (Config.HideWindowsTaskbar) TaskbarHider.Hide();

        Foreground.Start();
        AppSwitcher.Start();
        // Windows'un pencere yapıştırması ve masaüstü ızgarası artık kendiliğinden kapatılmaz (menüden kapatılabilir).
        // Eski sürüm kapattıysa: MacStyle'dan çıkınca geri gelsin diye kaydet.
        try
        {
            if (Config.MacTweaksApplied) { Config.SnapOff |= !SystemTweaks.SnapEnabled; Config.MacTweaksApplied = false; Config.Save(); }
            if (Config.SnapOff && SystemTweaks.SnapEnabled) SystemTweaks.SnapEnabled = false;
        }
        catch (Exception ex) { Log(ex); }

        // Tüm sağ tık / sistem menüleri: başka bir yere (masaüstü, başka uygulama) tıklanınca kapansın.
        EventManager.RegisterClassHandler(typeof(System.Windows.Controls.ContextMenu), System.Windows.Controls.ContextMenu.OpenedEvent,
            new RoutedEventHandler((s, _) =>
            {
                var m = (System.Windows.Controls.ContextMenu)s;
                var stop = OutsideClick.Add(OutsideClick.IsOwn, () => m.IsOpen = false);
                RoutedEventHandler? closed = null;
                closed = (_, _) => { stop(); m.Closed -= closed; };
                m.Closed += closed;
            }));
        MenuGlass.Register(); // sağ tık menüleri Liquid Glass
        if (PerfOn) WatchSlowOperations();
        DebugStats.Start();
        if (PerfOn) { using var pr = System.Diagnostics.Process.GetCurrentProcess(); Perf($"mem start: gc={GC.GetTotalMemory(true) / 1048576}MB private={pr.PrivateMemorySize64 / 1048576}MB"); }
        RefreshEnergySaver();
        Perf("bar ctor");
        bar = new MenuBarWindow();
        Perf("bar show");
        bar.Show();
        Perf("dock ctor");
        dock = new DockWindow();
        Perf("dock show");
        dock.Show();
        Perf("dock shown");
        if (PerfOn) { using var pr = System.Diagnostics.Process.GetCurrentProcess(); Perf($"mem bar+dock: gc={GC.GetTotalMemory(true) / 1048576}MB private={pr.PrivateMemorySize64 / 1048576}MB"); }
        Widgets.Start();
        DesktopMenu.Start();
        HotCorners.Start();
        Focus.Start();
        DynamicWallpaper.Start();
        DynamicIsland.Start();
        WarmUp();
    }

    internal static void WarmUp(double delaySeconds = 3)
    {
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(delaySeconds) };
        t.Tick += (_, _) => { t.Stop(); _ = PowerControl.CurrentMode; if (!Config.LowPower) MenuBarWindow.Instance?.PrewarmPanels(); Updater.Start(); LockScreenMod.Preload(); MacNotifications.Start(); };
        t.Start();
    }

    public void Quit()
    {
        Cleanup();
        Shutdown();
    }

    public void SetTaskbarHidden(bool hide)
    {
        Config.HideWindowsTaskbar = hide;
        Config.Save();
        if (hide) TaskbarHider.Hide(); else TaskbarHider.Restore();
    }

    public static void SetLowPower(bool on)
    {
        Config.LowPower = on;
        Config.Save();
        RefreshAppearance();
    }

    void Cleanup()
    {
        if (cleanedUp) return;
        cleanedUp = true;
        PopupPanel.Quitting = true;
        Foreground.Stop();
        HotCorners.Stop();
        DynamicIsland.Stop();
        bar?.Close();
        dock?.Close();
        AppSwitcher.Stop();
        DesktopMenu.Stop();
        MacNotifications.Stop();
        try { if (Config is { SnapOff: true }) SystemTweaks.SnapEnabled = true; } catch (Exception ex) { Log(ex); }
        TaskbarHider.Restore();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Cleanup();
        mutex?.Dispose();
        base.OnExit(e);
    }

    const string QuitSignalName = @"Local\MacStyle.Quit";
    static EventWaitHandle? quitSignal;

    /// <summary>Çalışan MacStyle'a "kapan" der, kapanmazsa sonlandırır; sonra görev çubuğunu geri getirir.</summary>
    static void QuitOthers()
    {
        using var me = System.Diagnostics.Process.GetCurrentProcess();
        var others = System.Diagnostics.Process.GetProcessesByName("MacStyle")
            .Where(p => p.Id != me.Id && p.SessionId == me.SessionId).ToList();
        if (others.Count > 0 && EventWaitHandle.TryOpenExisting(QuitSignalName, out var signal))
            using (signal) signal.Set();
        foreach (var p in others)
        {
            try { if (!p.WaitForExit(4000)) { p.Kill(); p.WaitForExit(2000); } } catch { }
            p.Dispose();
        }
        try { TaskbarHider.ForceRestore(); } catch (Exception ex) { Log(ex); }
    }

    // ---------------------------------------------------------------- Otomatik başlatma
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static bool AutoStart
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k?.GetValue("MacStyle") is string;
        }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) k.SetValue("MacStyle", $"\"{Environment.ProcessPath}\"");
            else k.DeleteValue("MacStyle", false);
        }
    }

    public static void Log(string message)
    {
        try
        {
            Directory.CreateDirectory(Config.Dir);
            File.AppendAllText(Path.Combine(Config.Dir, "error.log"), $"[{DateTime.Now:u}] {message}\n\n");
        }
        catch { }
    }

    public static void Log(Exception? ex)
    {
        if (ex == null) return;
        try
        {
            Directory.CreateDirectory(Config.Dir);
            File.AppendAllText(Path.Combine(Config.Dir, "error.log"), $"[{DateTime.Now:u}] {ex}\n\n");
        }
        catch { }
    }
}
