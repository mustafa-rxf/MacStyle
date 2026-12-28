using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Media.Control;
using static MacStyle.Native;

namespace MacStyle;

/// <summary>
/// Dinamik Ada: menü çubuğunun ortasında siyah bir hap. Çalan şarkıyı, sayacı ve inen dosyayı küçük halde gösterir; tıklayınca
/// büyür. Bildirim, odak, şarj ve biten indirmelerde kısa süre genişleyip geri küçülür. Tam ekran uygulamalarda gizlenir.
/// </summary>
internal static class DynamicIsland
{
    static IslandWindow? window;

    public static void Start()
    {
        if (!App.Config.DynamicIsland || window != null || MenuBarWindow.Instance is not { } bar) return;
        window = new IslandWindow { Owner = bar }; // sahibi menü çubuğu: hep onun üstünde durur
        window.Show();
    }

    public static void Stop() { window?.Close(); window = null; }
    public static void Refresh() { if (App.Config.DynamicIsland) Start(); else Stop(); }
    public static void Place() => window?.Place();

    /// <summary>Bildirimi adada gösterir. false: ada kapalı ya da gizli, balon gösterilsin.</summary>
    public static bool Notify(NotificationItem n)
    {
        if (window is not { IsVisible: true }) return false;
        window.Notification(n);
        return true;
    }
}

/// <summary>Windows'un medya oturumu (Spotify, tarayıcı…): olay tabanlı, yoklama yok.</summary>
internal sealed class IslandMedia
{
    readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
    GlobalSystemMediaTransportControlsSessionManager? manager;
    GlobalSystemMediaTransportControlsSession? session;
    bool closed;

    public string Title = "", Artist = "";
    public ImageSource? Art;
    public bool Playing;
    public DateTime StoppedAt = DateTime.MinValue;
    public TimeSpan Duration;
    TimeSpan position;
    DateTime positionAt = DateTime.UtcNow;
    public event Action? Changed;

    public bool Has => Title.Length > 0;
    public TimeSpan Position
    {
        get
        {
            var p = Playing ? position + (DateTime.UtcNow - positionAt) : position;
            return p < TimeSpan.Zero ? TimeSpan.Zero : Duration > TimeSpan.Zero && p > Duration ? Duration : p;
        }
    }

    public async void Start()
    {
        try
        {
            manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            if (closed) return;
            manager.CurrentSessionChanged += OnSession;
            Attach(manager.GetCurrentSession());
        }
        catch (Exception ex) { App.Log(ex); }
    }

    public void Stop()
    {
        closed = true;
        if (manager != null) manager.CurrentSessionChanged -= OnSession;
        Detach();
    }

    public void Demo(string title, string artist, ImageSource? art, TimeSpan at, TimeSpan total)
    {
        Title = title; Artist = artist; Art = art; Playing = true; position = at; positionAt = DateTime.UtcNow; Duration = total;
        Changed?.Invoke();
    }

    void OnSession(GlobalSystemMediaTransportControlsSessionManager m, CurrentSessionChangedEventArgs _) =>
        ui.BeginInvoke(() => { if (!closed) Attach(m.GetCurrentSession()); });
    void OnMedia(GlobalSystemMediaTransportControlsSession s, MediaPropertiesChangedEventArgs e) => ui.BeginInvoke(() => { if (s == session) _ = ReadMedia(); });
    void OnPlayback(GlobalSystemMediaTransportControlsSession s, PlaybackInfoChangedEventArgs _) => ui.BeginInvoke(() => { if (s == session) ReadPlayback(); });
    void OnTimeline(GlobalSystemMediaTransportControlsSession s, TimelinePropertiesChangedEventArgs _) => ui.BeginInvoke(() => { if (s == session) ReadTimeline(); });

    void Attach(GlobalSystemMediaTransportControlsSession? s)
    {
        Detach();
        session = s;
        if (s == null) { Title = Artist = ""; Art = null; Playing = false; Changed?.Invoke(); return; }
        s.MediaPropertiesChanged += OnMedia;
        s.PlaybackInfoChanged += OnPlayback;
        s.TimelinePropertiesChanged += OnTimeline;
        _ = ReadMedia();
        ReadPlayback();
    }

    void Detach()
    {
        if (session == null) return;
        session.MediaPropertiesChanged -= OnMedia;
        session.PlaybackInfoChanged -= OnPlayback;
        session.TimelinePropertiesChanged -= OnTimeline;
        session = null;
    }

    async Task ReadMedia()
    {
        var s = session;
        if (s == null) return;
        try
        {
            var p = await s.TryGetMediaPropertiesAsync();
            if (s != session || closed) return;
            (Title, Artist) = NowPlayingView.CleanUp(p.Title ?? "", p.Artist ?? "");
            ImageSource? art = null;
            if (p.Thumbnail != null)
            {
                using var ras = await p.Thumbnail.OpenReadAsync();
                using var stream = ras.AsStreamForRead();
                var ms = new MemoryStream();
                await stream.CopyToAsync(ms);
                ms.Position = 0;
                var b = new BitmapImage();
                b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.DecodePixelWidth = 128; b.StreamSource = ms; b.EndInit(); b.Freeze();
                art = b;
            }
            if (s != session || closed) return;
            Art = art;
        }
        catch (Exception ex) { App.Log(ex); }
        ReadTimeline();
    }

    void ReadPlayback()
    {
        try
        {
            bool on = session?.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            SetPlaying(on);
        }
        catch (Exception ex) { App.Log(ex); }
        ReadTimeline();
    }

    void SetPlaying(bool on)
    {
        if (on == Playing) return;
        position = Position; positionAt = DateTime.UtcNow;
        Playing = on;
        if (!on) StoppedAt = DateTime.UtcNow;
    }

    void ReadTimeline()
    {
        try
        {
            if (session?.GetTimelineProperties() is { } t)
            {
                position = t.Position; Duration = t.EndTime - t.StartTime;
                var at = t.LastUpdatedTime.UtcDateTime;
                positionAt = !Playing || at.Year < 2000 || at > DateTime.UtcNow ? DateTime.UtcNow : at;
            }
        }
        catch (Exception ex) { App.Log(ex); }
        Changed?.Invoke();
    }

    public void Toggle()
    {
        if (session == null) return;
        SetPlaying(!Playing); // düğme hemen tepki versin
        Changed?.Invoke();
        _ = Playing ? session.TryPlayAsync() : session.TryPauseAsync();
    }
    public void Next() { if (session != null) _ = session.TrySkipNextAsync(); }
    public void Previous() { if (session != null) _ = session.TrySkipPreviousAsync(); }
}

/// <summary>İndirilenler klasöründe tarayıcının yarım dosyalarını izler (olay tabanlı).</summary>
internal sealed class IslandDownloads
{
    static readonly string[] Partial = { ".crdownload", ".part", ".opdownload", ".partial" };
    readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
    readonly Dictionary<string, (long Size, DateTime Grew)> active = new(StringComparer.OrdinalIgnoreCase);
    FileSystemWatcher? watcher;
    public event Action? Changed;
    public event Action<string>? Finished;

    public static bool IsPartial(string path) => Partial.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);
    /// <summary>Yarım dosyanın gösterilecek adı; tarayıcı henüz gerçek adı vermediyse genel bir ad.</summary>
    public static string NameOf(string path)
    {
        string n = Path.GetFileNameWithoutExtension(path);
        return n.Length == 0 || !n.Contains('.') ? "Dosya iniyor" : n;
    }

    public void Start(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return;
            watcher = new FileSystemWatcher(folder) { NotifyFilter = NotifyFilters.FileName };
            watcher.Created += (_, e) => ui.BeginInvoke(() => { if (IsPartial(e.FullPath)) Add(e.FullPath); });
            watcher.Deleted += (_, e) => ui.BeginInvoke(() => { if (active.Remove(e.FullPath)) Changed?.Invoke(); });
            watcher.Renamed += (_, e) => ui.BeginInvoke(() =>
            {
                bool was = active.Remove(e.OldFullPath);
                if (IsPartial(e.FullPath)) Add(e.FullPath);
                else if (was || IsPartial(e.OldFullPath)) { Changed?.Invoke(); Finished?.Invoke(e.FullPath); }
            });
            watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) { App.Log(ex); }
    }

    public void Stop() { watcher?.Dispose(); watcher = null; active.Clear(); }
    void Add(string path) { active[path] = (0, DateTime.UtcNow); Changed?.Invoke(); }

    /// <summary>İnmekte olan dosya (en son büyüyen). Bir dakikadır büyümeyen, duraklatılmış sayılır ve gösterilmez.</summary>
    public (string Name, long Size)? Current
    {
        get
        {
            var now = DateTime.UtcNow;
            foreach (var p in active.Keys.ToList())
            {
                long size = 0;
                try { size = new FileInfo(p).Length; } catch { }
                if (size != active[p].Size) active[p] = (size, now);
            }
            var live = active.Where(a => now - a.Value.Grew < TimeSpan.FromMinutes(1)).OrderByDescending(a => a.Value.Grew).ToList();
            return live.Count == 0 ? null : (live.Count > 1 ? $"{live.Count} dosya iniyor" : NameOf(live[0].Key), live.Sum(a => a.Value.Size));
        }
    }
    public bool Any => active.Count > 0;
}

/// <summary>Geri sayım. Bitiş saatine göre işler: bilgisayar uyuyup uyansa da doğru kalır.</summary>
internal sealed class IslandTimer
{
    DateTime end;
    TimeSpan? paused;
    public bool On { get; private set; }
    public bool Paused => paused != null;
    public TimeSpan Total { get; private set; }
    public TimeSpan Left => !On ? TimeSpan.Zero : paused ?? (end > DateTime.UtcNow ? end - DateTime.UtcNow : TimeSpan.Zero);

    public void Start(TimeSpan t) { Total = t; end = DateTime.UtcNow + t; paused = null; On = true; }
    public void Add(TimeSpan t) { Total += t; if (paused is { } p) paused = p + t; else end += t; }
    public void TogglePause() { if (paused is { } p) { end = DateTime.UtcNow + p; paused = null; } else paused = Left; }
    public void Cancel() { On = false; paused = null; }
    public static string Format(TimeSpan t)
    {
        t = TimeSpan.FromSeconds(Math.Ceiling(t.TotalSeconds));
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }
}

internal sealed class IslandWindow : Window
{
    const double Wide = 420, Tall = 360, TopGap = 3, Bar = 33, Card = 360;
    static readonly Brush Soft = Frozen(0x99FFFFFF), Faint = Frozen(0x26FFFFFF), Dim = Frozen(0xC8FFFFFF);

    // Ada düz siyah, içi beyaz; tek renk çalan şarkının kapağından gelir
    static readonly Brush Body = Brushes.Black, Rim = Frozen(0x24FFFFFF);

    readonly Border pill, bubble;
    readonly Grid host = new() { ClipToBounds = true };
    readonly IconView bubbleIcon = new() { Width = 18, Height = 18, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    readonly DispatcherTimer tick = new() { Interval = TimeSpan.FromSeconds(1) }, leave = new() { Interval = TimeSpan.FromSeconds(2.5) }, alertLife = new();

    internal readonly IslandMedia Media = new();
    internal readonly IslandTimer Timer = new();
    internal readonly IslandDownloads Downloads = new();

    sealed record Alert(Func<FrameworkElement> Build, double Width, double Seconds, Action? Click);
    readonly Queue<Alert> alerts = new();
    Alert? alert;
    bool open, over;
    string shown = "";
    double width, height;
    Action? live;      // görünen içeriğin saniyelik güncellemesi
    Action? stopOutside;
    string? focusKey;
    bool? plugged;
    (string, string, ImageSource?, bool, TimeSpan) lastMedia;

    public IslandWindow()
    {
        Title = "MacStyle Dinamik Ada";
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false; ShowActivated = false; Topmost = true;
        Width = Wide; Height = Tall;
        FontFamily = (FontFamily)Application.Current.Resources["UiFont"]; FontSize = 12.5; Foreground = Brushes.White;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

        pill = new Border { Background = Body, BorderBrush = Rim, BorderThickness = new Thickness(1), Child = host, VerticalAlignment = VerticalAlignment.Top, Cursor = Cursors.Hand };
        pill.SizeChanged += (_, e) => pill.CornerRadius = new CornerRadius(Math.Min(e.NewSize.Height / 2, 28));
        bubble = new Border { Background = Body, BorderBrush = Rim, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(Bar / 2), Width = Bar, Height = Bar, Margin = new Thickness(5, 0, 0, 0), Child = bubbleIcon, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed, Cursor = Cursors.Hand };
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, TopGap, 0, 0) };
        row.Children.Add(pill); row.Children.Add(bubble);
        Content = row;

        pill.MouseEnter += (_, _) => { over = true; leave.Stop(); alertLife.Stop(); Resize(); };
        pill.MouseLeave += (_, _) =>
        {
            over = false; Resize();
            if (alert != null) { alertLife.Interval = TimeSpan.FromSeconds(2); alertLife.Start(); }
            else if (open) leave.Start();
        };
        pill.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            if (alert is { } a) { if (a.Click != null) Do(a.Click); NextAlert(); }
            else SetOpen(!open);
        };
        bubble.MouseLeftButtonDown += (_, e) => { e.Handled = true; SetOpen(true); };
        leave.Tick += (_, _) => { leave.Stop(); if (!over) SetOpen(false); };
        alertLife.Tick += (_, _) => NextAlert();
        tick.Tick += (_, _) => OnTick();
        Media.Changed += () =>
        {
            // Konum bildirimi sık gelir: görünen bir şey değişmediyse yeniden kurma
            var now = (Media.Title, Media.Artist, Media.Art, Media.Playing, Media.Duration);
            if (now == lastMedia || alert != null) { lastMedia = now; live?.Invoke(); return; }
            lastMedia = now;
            Update(true);
        };
        Downloads.Changed += () => Update();
        Downloads.Finished += OnDownloaded;

        SourceInitialized += (_, _) => ShellWindow.Prepare(new WindowInteropHelper(this).Handle, rounded: false);
        Loaded += (_, _) =>
        {
            Place(); Update();
            if (Showcase.Active) return;
            focusKey = App.Config.FocusMode; plugged = Plugged(out _);
            Media.Start();
            Downloads.Start(DownloadsWindow.Folder);
            MacStyle.Focus.Changed += OnFocus;
            App.PowerChanged += OnPower;
            App.MinuteTick += OnMinute;
            App.FullscreenChanged += OnFullscreen;
            if (App.IsFullscreen) Dispatcher.BeginInvoke(Hide);
        };
        Closed += (_, _) =>
        {
            tick.Stop(); leave.Stop(); alertLife.Stop(); stopOutside?.Invoke(); stopOutside = null;
            Media.Stop(); Downloads.Stop();
            MacStyle.Focus.Changed -= OnFocus;
            App.PowerChanged -= OnPower;
            App.MinuteTick -= OnMinute;
            App.FullscreenChanged -= OnFullscreen;
        };
    }

    public void Place() { Left = Math.Round((SystemParameters.PrimaryScreenWidth - Wide) / 2); Top = 0; }
    static Brush Frozen(uint argb) { var b = new SolidColorBrush(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb)); b.Freeze(); return b; }
    static void Do(Action a) { try { a(); } catch (Exception ex) { App.Log(ex); } }

    // ---------------------------------------------------------------- Olaylar
    void OnFullscreen(bool fs) { if (fs) { SetOpen(false); Hide(); } else { Show(); Update(true); } }

    void OnMinute() => live?.Invoke();

    void OnFocus()
    {
        if (App.Config.FocusMode == focusKey) return;
        var old = MacStyle.Focus.Modes.FirstOrDefault(m => m.Key == focusKey);
        focusKey = App.Config.FocusMode;
        if ((MacStyle.Focus.Current ?? old) is { } mode) Push(FocusAlert(mode, MacStyle.Focus.On));
    }

    static bool? Plugged(out int percent)
    {
        percent = 0;
        if (!GetSystemPowerStatus(out var st) || (st.BatteryFlag & 128) != 0 || st.BatteryLifePercent > 100) return null; // masaüstü: pil yok
        percent = st.BatteryLifePercent;
        return st.ACLineStatus == 1;
    }

    void OnPower()
    {
        var now = Plugged(out int pct);
        bool started = now == true && plugged == false;
        plugged = now;
        if (started) Push(ChargeAlert(pct));
    }

    void OnDownloaded(string path) => Push(Banner(Tinted("download", Dim, 24), Path.GetFileName(path), "İndirildi, göstermek için tıkla", null,
        () => System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{path}\"")));

    public void Notification(NotificationItem n)
    {
        FrameworkElement icon = n.Icon != null ? new Image { Source = n.Icon, Width = 34, Height = 34 } : Tinted("bell", Dim, 24);
        Push(Banner(icon, n.Title.Length > 0 ? n.Title : n.App, n.Body, n.Title.Length > 0 && n.Title != n.App ? n.App : null, () =>
        {
            if (n.Aumid != null) Launcher.Start(@"shell:AppsFolder\" + n.Aumid);
            NotificationFeed.Remove(n.Id);
        }));
    }

    void OnTick()
    {
        if (Timer.On && !Timer.Paused && Timer.Left <= TimeSpan.Zero)
        {
            var total = Timer.Total;
            Timer.Cancel();
            System.Media.SystemSounds.Exclamation.Play();
            Push(Banner(Tinted("timer", Dim, 24), "Süre doldu", $"{Spoken(total)} bitti", null, null, 12));
            return;
        }
        Update();
        live?.Invoke();
    }

    static string Spoken(TimeSpan t) => t.TotalMinutes >= 1 ? $"{(int)t.TotalMinutes} dakika" : $"{(int)t.TotalSeconds} saniye";

    // ---------------------------------------------------------------- Kısa uyarılar
    void Push(Alert a) { alerts.Enqueue(a); if (alert == null) NextAlert(); }

    void NextAlert()
    {
        alertLife.Stop();
        alert = alerts.Count > 0 ? alerts.Dequeue() : null;
        if (alert != null) { alertLife.Interval = TimeSpan.FromSeconds(alert.Seconds); if (!over) alertLife.Start(); }
        else if (open && !over) leave.Start();
        Update(true);
    }

    Alert Banner(FrameworkElement icon, string title, string body, string? app, Action? click, double seconds = 5) => new(() =>
    {
        var g = new Grid { Margin = new Thickness(18, 14, 18, 14) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        if (icon.Parent is Panel p) p.Children.Remove(icon);
        icon.VerticalAlignment = VerticalAlignment.Center; icon.Margin = new Thickness(0, 0, 13, 0);
        g.Children.Add(icon);
        var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        if (app != null) sp.Children.Add(Label(app, 11, Soft));
        sp.Children.Add(Label(title, 13.5, Brushes.White, true));
        if (body.Length > 0)
        {
            var t = Label(body, 12.5, Soft);
            t.TextWrapping = TextWrapping.Wrap; t.MaxHeight = 52;
            sp.Children.Add(t);
        }
        Grid.SetColumn(sp, 1); g.Children.Add(sp);
        return g;
    }, Card, seconds, click);

    internal static FrameworkElement Sides(FrameworkElement left, FrameworkElement right, double margin = 8)
    {
        var g = new Grid { Height = Bar - 2, Margin = new Thickness(margin, 0, margin, 0) };
        left.HorizontalAlignment = HorizontalAlignment.Left; right.HorizontalAlignment = HorizontalAlignment.Right;
        left.VerticalAlignment = right.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(left); g.Children.Add(right);
        return g;
    }

    Alert FocusAlert(MacStyle.Focus.Mode m, bool on)
    {
        return new(() =>
        {
            var left = new StackPanel { Orientation = Orientation.Horizontal };
            left.Children.Add(Tinted(m.Icon, Dim, 18));
            var name = Label(m.Name, 13.5, Brushes.White, true); name.Margin = new Thickness(9, 0, 0, 0);
            left.Children.Add(name);
            return Sides(left, Label(on ? "Açık" : "Kapalı", 13.5, Soft), 14);
        }, 280, 3, () => MenuBarWindow.Instance?.OpenFocus());
    }

    Alert ChargeAlert(int pct) => new(() =>
    {
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        left.Children.Add(Tinted("bolt", Dim, 18));
        var name = Label("Şarj oluyor", 13.5, Brushes.White, true); name.Margin = new Thickness(8, 0, 0, 0);
        left.Children.Add(name);
        return Sides(left, Label($"%{pct}", 13.5, Brushes.White, true), 14);
    }, 260, 3, () => MenuBarWindow.Instance?.OpenBattery());

    // ---------------------------------------------------------------- Durum
    void SetOpen(bool on)
    {
        if (open == on) return;
        open = on;
        leave.Stop();
        stopOutside?.Invoke(); stopOutside = null;
        if (on && !Showcase.Active)
        {
            var me = new WindowInteropHelper(this).Handle;
            stopOutside = OutsideClick.Add(h => h == me, () => SetOpen(false));
        }
        Update(true);
    }

    bool ShowMusic => Media.Has && (Media.Playing || DateTime.UtcNow - Media.StoppedAt < TimeSpan.FromSeconds(20));

    /// <summary>O anki duruma uygun görünümü seçer; değişmediyse dokunmaz.</summary>
    void Update(bool rebuild = false)
    {
        var download = Downloads.Any ? Downloads.Current : null;
        var kinds = new List<string>();
        if (download != null) kinds.Add("download");
        if (Timer.On) kinds.Add("timer");
        if (ShowMusic) kinds.Add("music");
        string next = alert != null ? "alert" : open ? "card:" + string.Join(",", kinds) + Media.Has + Timer.Paused : kinds.Count > 0 ? kinds[0] : "idle";

        // Saniyelik zamanlayıcı sadece gösterecek bir şey varken çalışır
        bool need = Timer.On || Downloads.Any || open && Media.Playing || ShowMusic && !Media.Playing;
        if (need != tick.IsEnabled) { if (need) tick.Start(); else tick.Stop(); }

        bool two = alert == null && !open && kinds.Count > 1;
        bubble.Visibility = two ? Visibility.Visible : Visibility.Collapsed;
        if (two) { bubbleIcon.Kind = kinds[1]; bubbleIcon.Foreground = Dim; }

        if (next == shown && !rebuild) return;
        bool same = next == shown && alert == null;
        shown = next;
        live = null;
        var (view, w) = alert != null ? (alert.Build(), alert.Width) : open ? (BuildCard(), Card) : next switch
        {
            "download" => BuildDownload(),
            "timer" => BuildTimer(),
            "music" => BuildMusic(),
            _ => BuildIdle(),
        };
        Swap(view, w, same);
    }

    void Swap(FrameworkElement view, double w, bool instant)
    {
        view.Width = w - 2 - view.Margin.Left - view.Margin.Right;
        view.HorizontalAlignment = HorizontalAlignment.Center;
        view.VerticalAlignment = VerticalAlignment.Top;
        view.Measure(new Size(w - 2, double.PositiveInfinity));
        width = w; height = Math.Max(Bar, Math.Ceiling(view.DesiredSize.Height) + 2);
        if (instant) host.Children.Clear();
        else
        {
            foreach (var old in host.Children.OfType<FrameworkElement>().ToList())
            {
                old.IsHitTestVisible = false;
                var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(110));
                fade.Completed += (_, _) => host.Children.Remove(old);
                old.BeginAnimation(OpacityProperty, fade);
            }
            view.Opacity = 0;
            view.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(220)) { BeginTime = TimeSpan.FromMilliseconds(90) });
        }
        host.Children.Add(view);
        Resize();
    }

    /// <summary>Hapı yaylanarak yeni boyutuna götürür; küçükken üstüne gelince azıcık şişer.</summary>
    void Resize()
    {
        bool small = height <= Bar;
        double w = width + (over && small ? 16 : 0), h = height + (over && small ? 3 : 0);
        void Go(DependencyProperty p, double from, double to)
        {
            if (double.IsNaN(from) || from <= 0) { pill.SetValue(p, to); return; }
            pill.BeginAnimation(p, new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(App.Config.LowPower ? 160 : 400))
            { EasingFunction = App.Config.LowPower ? new CubicEase() : new BackEase { Amplitude = to > from ? 0.32 : 0.12 } });
        }
        Go(WidthProperty, pill.ActualWidth, w);
        Go(HeightProperty, pill.ActualHeight, h);
    }

    // ---------------------------------------------------------------- Küçük görünümler
    /// <summary>Boşta: saat ve yanında soluk tarih.</summary>
    (FrameworkElement, double) BuildIdle()
    {
        var date = Label("", 13, Soft);
        var t = Label("", 14.5, Brushes.White, true);
        live = () =>
        {
            var now = DateTime.Now;
            t.Text = now.ToString("HH:mm");
            date.Text = now.ToString("d MMM");
        };
        live();
        return (Sides(t, date, 15), 136);
    }

    /// <summary>İki simgenin arasında ad: uzunsa … ile kısalır.</summary>
    static FrameworkElement Named(FrameworkElement left, string name, FrameworkElement right, double margin)
    {
        var g = (Grid)Sides(left, right, margin);
        var t = Label(name, 13, Brushes.White, true);
        t.Margin = new Thickness(32, 0, 34, 0);
        g.Children.Add(t);
        return g;
    }

    (FrameworkElement, double) BuildMusic() => (Named(Cover(23, 6.5), Media.Title, new Equalizer(Media.Playing, Accent()), 9), 230);

    (FrameworkElement, double) BuildTimer()
    {
        var t = Label("", 15, Brushes.White, true);
        live = () => t.Text = IslandTimer.Format(Timer.Left);
        live();
        return (Sides(Tinted("timer", Dim, 19), t, 14), 150);
    }

    (FrameworkElement, double) BuildDownload()
    {
        var t = Label("", 13.5, Brushes.White, true);
        live = () => t.Text = SizeText(Downloads.Current?.Size ?? 0);
        live();
        return (Sides(Tinted("download", Dim, 19), t, 14), 170);
    }

    static string SizeText(long b) => b < 1048576 ? $"{b / 1024.0:0} KB" : b < 1073741824 ? $"{b / 1048576.0:0.0} MB" : $"{b / 1073741824.0:0.00} GB";

    // ---------------------------------------------------------------- Büyük görünüm
    FrameworkElement BuildCard()
    {
        var sp = new StackPanel { Margin = new Thickness(18, 16, 18, 16) };
        void Gap() { if (sp.Children.Count > 0) sp.Children.Add(new Border { Height = 1, Background = Faint, Margin = new Thickness(0, 13, 0, 13) }); }

        if (Media.Has) sp.Children.Add(MusicPart());
        if (Downloads.Current is { } d)
        {
            Gap();
            var size = Label("", 13, Brushes.White, true);
            var name = Label(d.Name, 13, Brushes.White, true); name.MaxWidth = 210; name.Margin = new Thickness(10, 0, 0, 0);
            var left = new StackPanel { Orientation = Orientation.Horizontal };
            left.Children.Add(Tinted("download", Dim, 18)); left.Children.Add(name);
            live += () => size.Text = SizeText(Downloads.Current?.Size ?? 0);
            sp.Children.Add(Line(left, size));
        }
        if (Timer.On)
        {
            Gap();
            var t = Label("", 26, Brushes.White, true);
            live += () => t.Text = IslandTimer.Format(Timer.Left);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            buttons.Children.Add(Chip("+1 dk", () => { Timer.Add(TimeSpan.FromMinutes(1)); live?.Invoke(); }));
            buttons.Children.Add(Chip(Timer.Paused ? "Sürdür" : "Duraklat", () => { Timer.TogglePause(); Update(true); }));
            buttons.Children.Add(Chip("Bitir", () => { Timer.Cancel(); Update(true); }));
            sp.Children.Add(Line(t, buttons));
        }
        else
        {
            if (!Media.Has && sp.Children.Count == 0)
            {
                var now = Label("", 26, Brushes.White, true); var date = Label("", 12.5, Soft);
                live += () => { var n = DateTime.Now; now.Text = n.ToString("HH:mm"); date.Text = n.ToString("d MMMM dddd"); };
                sp.Children.Add(Line(now, date));
            }
            Gap();
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (int m in new[] { 1, 5, 10, 25, 45 }) row.Children.Add(Chip($"{m} dk", () => { Timer.Start(TimeSpan.FromMinutes(m)); Update(true); }));
            sp.Children.Add(Line(Tinted("timer", Dim, 18), row));
        }
        live?.Invoke();
        return sp;
    }

    FrameworkElement MusicPart()
    {
        var all = new StackPanel();
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(Cover(52, 11));
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 10, 0) };
        names.Children.Add(Label(Media.Title, 14, Brushes.White, true));
        if (Media.Artist.Length > 0) names.Children.Add(Label(Media.Artist, 12.5, Soft));
        Grid.SetColumn(names, 1); head.Children.Add(names);
        var eq = new Equalizer(Media.Playing, Accent()) { VerticalAlignment = VerticalAlignment.Center }; Grid.SetColumn(eq, 2); head.Children.Add(eq);
        all.Children.Add(head);

        if (Media.Duration > TimeSpan.Zero)
        {
            var g = new Grid { Margin = new Thickness(0, 13, 0, 0) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
            var a = Label("", 11, Soft); var b = Label("", 11, Soft); b.HorizontalAlignment = HorizontalAlignment.Right;
            var fill = new Border { Background = Brushes.White, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left };
            var track = new Grid { Height = 4, VerticalAlignment = VerticalAlignment.Center };
            track.Children.Add(new Border { Background = Faint, CornerRadius = new CornerRadius(2) }); track.Children.Add(fill);
            Grid.SetColumn(track, 1); Grid.SetColumn(b, 2);
            g.Children.Add(a); g.Children.Add(track); g.Children.Add(b);
            void Move()
            {
                var p = Media.Position;
                a.Text = $"{(int)p.TotalMinutes}:{p.Seconds:00}";
                var left = Media.Duration - p;
                b.Text = $"-{(int)left.TotalMinutes}:{left.Seconds:00}";
                fill.Width = Math.Max(0, track.ActualWidth * p.TotalSeconds / Math.Max(1, Media.Duration.TotalSeconds));
            }
            track.SizeChanged += (_, _) => Move();
            live += Move;
            all.Children.Add(g);
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, -4) };
        buttons.Children.Add(Press(new IconView { Kind = "prev", Width = 22, Height = 22 }, "Önceki", Media.Previous, 46, 36));
        buttons.Children.Add(Press(new IconView { Kind = Media.Playing ? "pause" : "play", Width = 26, Height = 26 }, Media.Playing ? "Duraklat" : "Çal", Media.Toggle, 54, 36));
        buttons.Children.Add(Press(new IconView { Kind = "next", Width = 22, Height = 22 }, "Sonraki", Media.Next, 46, 36));
        all.Children.Add(buttons);
        return all;
    }

    // ---------------------------------------------------------------- Yapı taşları
    static TextBlock Label(string s, double size, Brush fg, bool bold = false) => new()
    { Text = s, FontSize = size, Foreground = fg, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };

    static IconView Tinted(string kind, Brush fg, double size) => new() { Kind = kind, Foreground = fg, Width = size, Height = size, Line = 2.3, VerticalAlignment = VerticalAlignment.Center };

    static Grid Line(FrameworkElement left, FrameworkElement right)
    {
        var g = new Grid();
        left.HorizontalAlignment = HorizontalAlignment.Left; right.HorizontalAlignment = HorizontalAlignment.Right;
        left.VerticalAlignment = right.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(left); g.Children.Add(right);
        return g;
    }

    ImageSource? accentOf;
    Brush accent = Brushes.White;
    /// <summary>Kapağın baskın renginin açık tonu; kapak yoksa ya da renksizse beyaz.</summary>
    Brush Accent()
    {
        if (Media.Art == accentOf) return accent;
        accentOf = Media.Art; accent = Brushes.White;
        if (Media.Art is not BitmapSource art) return accent;
        var small = new FormatConvertedBitmap(new TransformedBitmap(art, new ScaleTransform(16.0 / art.PixelWidth, 16.0 / art.PixelHeight)), PixelFormats.Bgra32, null, 0);
        var px = new byte[small.PixelWidth * small.PixelHeight * 4];
        small.CopyPixels(px, small.PixelWidth * 4, 0);
        double r = 0, g = 0, b = 0, sum = 0;
        for (int i = 0; i < px.Length; i += 4)
        {
            double max = Math.Max(px[i], Math.Max(px[i + 1], px[i + 2])), min = Math.Min(px[i], Math.Min(px[i + 1], px[i + 2])), w = 0.02 + (max - min) / 255 * max / 255;
            b += px[i] * w; g += px[i + 1] * w; r += px[i + 2] * w; sum += w;
        }
        r /= sum; g /= sum; b /= sum;
        double top = Math.Max(1, Math.Max(r, Math.Max(g, b)));
        byte Light(double v) => (byte)(255 * (0.3 + 0.7 * v / top)); // siyahta seçilsin, bağırmasın
        accent = new SolidColorBrush(Color.FromRgb(Light(r), Light(g), Light(b))); accent.Freeze();
        return accent;
    }

    FrameworkElement Cover(double size, double radius)
    {
        var b = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(radius), VerticalAlignment = VerticalAlignment.Center };
        if (Media.Art != null) { b.Background = new ImageBrush(Media.Art) { Stretch = Stretch.UniformToFill }; RenderOptions.SetBitmapScalingMode(b, BitmapScalingMode.HighQuality); }
        else { b.Background = size > 30 ? Faint : Brushes.Transparent; b.Child = new IconView { Kind = "music", Width = size > 30 ? 26 : 14, Height = size > 30 ? 26 : 14, Foreground = Dim }; }
        return b;
    }

    static readonly ControlTemplate flat = Flat();
    static ControlTemplate Flat()
    {
        var back = new FrameworkElementFactory(typeof(Border));
        back.SetValue(Border.CornerRadiusProperty, new CornerRadius(13));
        back.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        var inner = new FrameworkElementFactory(typeof(ContentPresenter));
        inner.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        inner.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        back.AppendChild(inner);
        return new ControlTemplate(typeof(Button)) { VisualTree = back };
    }

    /// <summary>Basıldığı anda çalışan düğme (odak almayan pencerede WPF ilk tıklamada Click üretmeyebiliyor).</summary>
    static Button Press(object content, string name, Action action, double w, double h)
    {
        var b = new Button { Template = flat, Content = content, Width = w, Height = h, Background = Brushes.Transparent, Foreground = Brushes.White, Focusable = false, Cursor = Cursors.Hand };
        System.Windows.Automation.AutomationProperties.SetName(b, name);
        b.Click += (_, _) => Do(action);
        b.PreviewMouseLeftButtonDown += (_, e) => { e.Handled = true; b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, b)); };
        b.MouseEnter += (_, _) => b.Opacity = 0.7;
        b.MouseLeave += (_, _) => b.Opacity = 1;
        return b;
    }

    static Button Chip(string text, Action action)
    {
        var b = Press(new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold }, text, action, double.NaN, 26);
        b.Background = Faint; b.MinWidth = 48; b.Margin = new Thickness(6, 0, 0, 0);
        ((TextBlock)b.Content).Margin = new Thickness(9, 0, 9, 1);
        return b;
    }

    // ---------------------------------------------------------------- Test
    internal void Demo(string state)
    {
        switch (state)
        {
            case "card": SetOpen(true); break;
            case "close": SetOpen(false); break;
            case "timer": Timer.Start(TimeSpan.FromMinutes(25)); Update(true); break;
            case "focus": Push(FocusAlert(MacStyle.Focus.Modes[1], true)); break;
            case "charge": Push(ChargeAlert(73)); break;
            case "clear": alerts.Clear(); alert = null; Update(true); break;
        }
    }
    internal string Shown => shown;
    internal Size PillSize => new(pill.ActualWidth, pill.ActualHeight);
}

/// <summary>Çalan müzikte oynayan dört çubuk. Düşük kare hızında: eski bilgisayarda işlemciyi yormaz.</summary>
internal sealed class Equalizer : StackPanel
{
    public Equalizer(bool playing, Brush color)
    {
        Orientation = Orientation.Horizontal; Height = 14;
        double[] rest = { 5, 9, 12, 7 };
        for (int i = 0; i < 4; i++)
        {
            var scale = new ScaleTransform(1, 1);
            var bar = new Border { Width = 2.5, Height = 13, CornerRadius = new CornerRadius(1.2), Background = color, Margin = new Thickness(1, 0, 1, 0), VerticalAlignment = VerticalAlignment.Center, RenderTransform = scale, RenderTransformOrigin = new Point(0.5, 0.5) };
            Children.Add(bar);
            scale.ScaleY = playing ? rest[i] / 13 : 0.25;
            if (!playing || App.Config.LowPower || Showcase.Active) continue;
            var a = new DoubleAnimation(0.25, 1, TimeSpan.FromMilliseconds(330 + i * 90)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, BeginTime = TimeSpan.FromMilliseconds(-140 * i), EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
            Timeline.SetDesiredFrameRate(a, 15);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, a);
        }
    }
}
