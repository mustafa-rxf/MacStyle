using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Path = System.Windows.Shapes.Path;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using static MacStyle.Native;

namespace MacStyle;

/// <summary>
/// macOS tarzı masaüstü widget'ları. Duvar kağıdının üstünde, pencerelerin arkasında dururlar; sürüklenerek
/// istenen yere taşınır, konumları kaydedilir. Hiçbiri kendi zamanlayıcısını çalıştırmaz: saat/takvim menü
/// çubuğunun dakika olayıyla, pil Windows güç bildirimiyle güncellenir.
/// </summary>
internal static class Widgets
{
    public static readonly (string Type, string Name)[] Types =
    {
        ("Clock", "Saat"), ("Calendar", "Takvim"), ("Battery", "Pil"), ("Notes", "Notlar"),
        ("Music", "Şimdi Çalıyor (sözler)"), ("Weather", "Hava Durumu"), ("System", "Sistem (CPU/RAM/Disk)"),
    };

    static readonly List<WidgetWindow> windows = new();
    static Backdrop? wallpaper;
    public static Backdrop? Wallpaper => wallpaper;

    public static void Start()
    {
        RefreshWallpaper();
        foreach (var c in App.Config.Widgets.ToList()) Open(c, animate: false);
        App.EnergySaverChanged += RefreshWallpaper;
    }

    internal static void RefreshWallpaper()
    {
        wallpaper = App.UseTranslucency ? Backdrop.FromWallpaper() : null;
        foreach (var w in windows) w.ApplyGlass();
        MenuBarWindow.Instance?.ApplyBackdrop();
    }

    static string stamp = "";

    /// <summary>
    /// Bazı duvar kağıdı değişiklikleri (slayt gösterisi, Windows temaları) bildirim göndermez: dakikada bir
    /// dosyanın tarihine bakılır, değiştiyse camlar yenilenir.
    /// </summary>
    public static void CheckWallpaper()
    {
        try
        {
            var f = new FileInfo(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Themes\TranscodedWallpaper"));
            string now = f.Exists ? f.LastWriteTimeUtc.Ticks + ":" + f.Length : "";
            bool changed = stamp != "" && now != stamp;
            stamp = now == "" ? "-" : now;
            if (!changed) return;
            RefreshWallpaper();
            DockWindow.Instance?.OnWallpaperChanged();
        }
        catch (Exception ex) { App.Log(ex); }
    }

    public static void Add(string type)
    {
        if (wallpaper == null && App.UseTranslucency) RefreshWallpaper();
        var size = WidgetWindow.SizeOf(type);
        // Sağ üstten başlayıp aşağı doğru boş yer bul
        double x = SystemParameters.PrimaryScreenWidth - size.Width - 28, y = MenuBarWindow.BarHeight + 24;
        foreach (var w in windows.OrderBy(w => w.Top))
            if (Math.Abs(w.Left + w.Width - (x + size.Width)) < 200 && y < w.Top + w.Height + 16 && y + size.Height > w.Top - 16)
                y = w.Top + w.Height + 16;
        var cfg = new WidgetConfig { Type = type, X = x, Y = y };
        App.Config.Widgets.Add(cfg);
        App.Config.Save();
        Open(cfg, animate: true);
    }

    static void Open(WidgetConfig cfg, bool animate)
    {
        var w = new WidgetWindow(cfg, animate);
        windows.Add(w);
        w.Closed += (_, _) => windows.Remove(w);
        w.Show();
    }

    public static void Remove(WidgetWindow w)
    {
        App.Config.Widgets.Remove(w.Config);
        App.Config.Save();
        w.Close();
    }

    public static void CloseAll()
    {
        foreach (var w in windows.ToArray()) w.Close();
    }
}

internal sealed class WidgetWindow : Window
{
    public WidgetConfig Config { get; }
    readonly Border surface;
    readonly Grid root;
    IntPtr hwnd;
    const double Radius = 26;

    public static Size SizeOf(string type) => type switch
    {
        "Calendar" => new Size(330, 166),
        "Notes" => new Size(210, 210),
        "Music" => new Size(330, 340),
        _ => new Size(166, 166),
    };

    /// <summary>Yazı alanı olan widget'lar odak alabilmeli.</summary>
    static bool NeedsFocus(string type) => type is "Notes" or "Weather";

    public WidgetWindow(WidgetConfig cfg, bool animate)
    {
        Config = cfg;
        var size = SizeOf(cfg.Type);
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Width = size.Width; Height = size.Height;
        Left = Math.Clamp(cfg.X, 0, SystemParameters.PrimaryScreenWidth - size.Width);
        Top = Math.Clamp(cfg.Y, MenuBarWindow.BarHeight, SystemParameters.PrimaryScreenHeight - size.Height);
        FontFamily = (FontFamily)Application.Current.Resources["UiFont"];
        SetResourceReference(ForegroundProperty, "PanelFg");
        UseLayoutRounding = true;

        root = new Grid();
        surface = new Border { CornerRadius = new CornerRadius(Radius) };
        var rim = new Border
        {
            CornerRadius = new CornerRadius(Radius), BorderThickness = new Thickness(1.2),
            BorderBrush = (Brush)Application.Current.Resources["GlassEdge"], Opacity = 0.7, IsHitTestVisible = false,
        };
        var view = new WidgetView(cfg, live: false);
        root.Children.Add(surface);
        root.Children.Add(rim);
        root.Children.Add(view);
        Content = root;
        Backdrop.Bind(this, surface, () => Widgets.Wallpaper);

        var menu = new ContextMenu();
        foreach (var item in view.MenuItems()) menu.Items.Add(item);
        if (menu.Items.Count > 0) menu.Items.Add(new Separator());
        var remove = new MenuItem { Header = "Widget'ı Kaldır" };
        remove.Click += (_, _) => Widgets.Remove(this);
        menu.Items.Add(remove);
        ContextMenu = menu;

        // Sürükleyerek taşı (yazı alanları hariç)
        MouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject d && WidgetView.FindParent<TextBox>(d) != null) return;
            try { DragMove(); } catch { }
            Config.X = Left; Config.Y = Top;
            App.Config.Save();
        };

        SourceInitialized += (_, _) =>
        {
            hwnd = new WindowInteropHelper(this).Handle;
            ShellWindow.Prepare(hwnd, rounded: true, noActivate: !NeedsFocus(cfg.Type));
            HwndSource.FromHwnd(hwnd)!.AddHook(WndProc);
            SetWindowPos(hwnd, new IntPtr(1) /*HWND_BOTTOM*/, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE);
            ApplyGlass();
        };

        if (animate)
        {
            root.Opacity = 0;
            var s = new ScaleTransform(0.85, 0.85);
            root.RenderTransform = s; root.RenderTransformOrigin = new Point(0.5, 0.5);
            Loaded += (_, _) =>
            {
                var d = TimeSpan.FromMilliseconds(320);
                var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.4 };
                root.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(200)));
                s.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, d) { EasingFunction = ease });
                s.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, d) { EasingFunction = ease });
            };
        }
    }

    public void ApplyGlass()
    {
        var bd = Widgets.Wallpaper;
        bool on = App.UseTranslucency && bd != null;
        GlassPalette.Apply(this, bd?.IsDark ?? true, on);
        if (on && IsLoaded) surface.Background = bd!.BrushFor(surface);
        else if (!on) surface.SetResourceReference(Border.BackgroundProperty, "PanelTint");
    }

    // Her zaman pencerelerin arkasında (masaüstü katmanında) kal
    IntPtr WndProc(IntPtr h, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_WINDOWPOSCHANGING = 0x46;
        if (msg == WM_WINDOWPOSCHANGING)
        {
            var wp = Marshal.PtrToStructure<WINDOWPOS>(lParam);
            wp.hwndInsertAfter = new IntPtr(1);
            wp.flags &= ~0x4u; // SWP_NOZORDER kaldır
            Marshal.StructureToPtr(wp, lParam, false);
        }
        return IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WINDOWPOS { public IntPtr hwnd, hwndInsertAfter; public int x, y, cx, cy; public uint flags; }
}

/// <summary>
/// Bir widget'ın içeriği. Masaüstü widget penceresinde ve Bildirim Merkezi'nde aynı şekilde kullanılır.
/// Kendi zamanlayıcısı yoktur: dakika olayıyla (saat, takvim, hava, sistem) ve güç bildirimiyle (pil) güncellenir.
/// <paramref name="live"/> açıksa (Bildirim Merkezi) Sistem widget'ı sadece görünürken 2 sn'de bir tazelenir.
/// </summary>
internal sealed class WidgetView : Grid
{
    public WidgetConfig Config { get; }
    readonly bool live;
    Action? refresh;
    Func<IEnumerable<MenuItem>>? menuItems;
    bool subscribed;

    public WidgetView(WidgetConfig cfg, bool live)
    {
        Config = cfg;
        this.live = live;
        Children.Add(BuildContent());

        Action minute = () => refresh?.Invoke();
        Action power = () => { if (cfg.Type == "Battery") refresh?.Invoke(); };
        Loaded += (_, _) =>
        {
            if (subscribed) return;
            subscribed = true;
            App.MinuteTick += minute;
            App.PowerChanged += power;
        };
        Unloaded += (_, _) =>
        {
            if (!subscribed) return;
            subscribed = false;
            App.MinuteTick -= minute;
            App.PowerChanged -= power;
        };
    }

    /// <summary>Widget'a özel sağ tık komutları (ör. hava durumunda şehir değiştirme).</summary>
    public IEnumerable<MenuItem> MenuItems() => menuItems?.Invoke() ?? Enumerable.Empty<MenuItem>();

    IntPtr WindowHandle() => Window.GetWindow(this) is { } w ? new WindowInteropHelper(w).Handle : IntPtr.Zero;

    internal static T? FindParent<T>(DependencyObject d) where T : DependencyObject
    {
        while (d != null && d is not T) d = d is Visual || d is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return d as T;
    }

    // ---------------------------------------------------------------- İçerikler
    UIElement MusicContent()
    {
        var v = new NowPlayingView(Config);
        menuItems = () =>
        {
            var lyrics = new MenuItem { Header = "Sözleri Göster", IsCheckable = true, IsChecked = Config.ShowLyrics };
            lyrics.Click += (_, _) => v.SetLyricsEnabled(lyrics.IsChecked);
            return new[] { lyrics };
        };
        return v;
    }

    UIElement BuildContent() => Config.Type switch
    {
        "Calendar" => CalendarContent(),
        "Battery" => BatteryContent(),
        "Notes" => NotesContent(),
        "Music" => MusicContent(),
        "Weather" => WeatherContent(),
        "System" => SystemContent(),
        _ => ClockContent(),
    };

    static TextBlock Text(string s, double size, FontWeight? weight = null, string fg = "PanelFg")
    {
        var t = new TextBlock { Text = s, FontSize = size, FontWeight = weight ?? FontWeights.Normal };
        t.SetResourceReference(TextBlock.ForegroundProperty, fg);
        return t;
    }

    UIElement ClockContent()
    {
        const double D = 132, C = D / 2;
        var canvas = new Canvas { Width = D, Height = D, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var face = new Ellipse { Width = D, Height = D };
        face.SetResourceReference(Shape.FillProperty, "Subtle");
        canvas.Children.Add(face);
        for (int i = 0; i < 12; i++)
        {
            double a = i * Math.PI / 6;
            bool major = i % 3 == 0;
            double r1 = C - (major ? 13 : 9), r2 = C - 5;
            var tick = new Line
            {
                X1 = C + r1 * Math.Sin(a), Y1 = C - r1 * Math.Cos(a), X2 = C + r2 * Math.Sin(a), Y2 = C - r2 * Math.Cos(a),
                StrokeThickness = major ? 2.6 : 1.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                Opacity = major ? 0.95 : 0.55,
            };
            tick.SetResourceReference(Shape.StrokeProperty, "PanelFg");
            canvas.Children.Add(tick);
        }
        Line Hand(double len, double thick, string brush)
        {
            var l = new Line { X1 = C, Y1 = C + 8, X2 = C, Y2 = C - len, StrokeThickness = thick,
                               StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                               RenderTransform = new RotateTransform(0, C, C) };
            l.SetResourceReference(Shape.StrokeProperty, brush);
            canvas.Children.Add(l);
            return l;
        }
        var hour = Hand(C * 0.5, 4.5, "PanelFg");
        var min = Hand(C * 0.78, 3, "PanelFg");
        var dot = new Ellipse { Width = 8, Height = 8, Fill = new SolidColorBrush(Color.FromRgb(0xFF, 0x9F, 0x0A)) };
        Canvas.SetLeft(dot, C - 4); Canvas.SetTop(dot, C - 4);
        canvas.Children.Add(dot);
        var day = Text("", 10.5, FontWeights.SemiBold, "PanelSub");
        day.HorizontalAlignment = HorizontalAlignment.Center;
        Canvas.SetTop(day, C + 20);

        var grid = new Grid();
        grid.Children.Add(canvas);
        var dayHost = new TextBlock { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                                      Margin = new Thickness(0, 0, 0, 52), FontSize = 10.5, FontWeight = FontWeights.SemiBold };
        dayHost.SetResourceReference(TextBlock.ForegroundProperty, "PanelSub");
        grid.Children.Add(dayHost);

        refresh = () =>
        {
            var now = DateTime.Now;
            double m = now.Minute + now.Second / 60.0;
            // Akrep/yelkovan yeni konuma yumuşakça döner
            Rotate((RotateTransform)hour.RenderTransform, (now.Hour % 12 + m / 60) * 30);
            Rotate((RotateTransform)min.RenderTransform, m * 6);
            dayHost.Text = now.ToString("ddd", CultureInfo.CurrentCulture).ToUpper(CultureInfo.CurrentCulture);
        };
        refresh();
        return grid;
    }

    static void Rotate(RotateTransform t, double to)
    {
        double from = t.Angle;
        if (to < from - 180) to += 360;
        var a = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(500)) { EasingFunction = new BackEase { Amplitude = 0.3, EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop };
        a.Completed += (_, _) => t.Angle = to % 360;
        t.Angle = to % 360;
        t.BeginAnimation(RotateTransform.AngleProperty, a);
    }

    UIElement CalendarContent()
    {
        var culture = CultureInfo.CurrentCulture;
        var grid = new Grid { Margin = new Thickness(18, 16, 16, 14) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());

        var left = new StackPanel();
        var dayName = new TextBlock { FontSize = 12, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x45, 0x3A)) };
        var dayNum = Text("", 52, FontWeights.Light);
        dayNum.Margin = new Thickness(-2, -6, 0, 0);
        var month = Text("", 12, FontWeights.SemiBold, "PanelSub");
        left.Children.Add(dayName); left.Children.Add(dayNum); left.Children.Add(month);
        grid.Children.Add(left);

        var cal = new UniformGrid { Columns = 7 };
        Grid.SetColumn(cal, 1);
        grid.Children.Add(cal);

        refresh = () =>
        {
            var today = DateTime.Today;
            dayName.Text = today.ToString("dddd", culture).ToUpper(culture);
            dayNum.Text = today.Day.ToString(culture);
            month.Text = culture.TextInfo.ToTitleCase(today.ToString("MMMM yyyy", culture));
            cal.Children.Clear();
            var first = culture.DateTimeFormat.FirstDayOfWeek;
            for (int i = 0; i < 7; i++)
            {
                var t = Text(culture.DateTimeFormat.GetShortestDayName((DayOfWeek)(((int)first + i) % 7)).Substring(0, 1), 9.5, FontWeights.Bold, "PanelSub");
                t.HorizontalAlignment = HorizontalAlignment.Center;
                cal.Children.Add(t);
            }
            var start = new DateTime(today.Year, today.Month, 1);
            int offset = ((int)start.DayOfWeek - (int)first + 7) % 7;
            for (int i = 0; i < offset; i++) cal.Children.Add(new Border());
            for (int d = 1; d <= DateTime.DaysInMonth(today.Year, today.Month); d++)
            {
                var cell = new Grid { Height = 17 };
                bool isToday = d == today.Day;
                if (isToday) cell.Children.Add(new Ellipse { Width = 17, Height = 17, Fill = new SolidColorBrush(Color.FromRgb(0xFF, 0x3B, 0x30)) });
                var t = Text(d.ToString(culture), 9.5, isToday ? FontWeights.Bold : FontWeights.Normal);
                if (isToday) t.Foreground = Brushes.White;
                t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center;
                cell.Children.Add(t);
                cal.Children.Add(cell);
            }
        };
        refresh();
        return grid;
    }

    UIElement BatteryContent()
    {
        const double D = 104, T = 9;
        var grid = new Grid();
        var ringHost = new Grid { Width = D, Height = D, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -14, 0, 0) };
        var track = new Ellipse { StrokeThickness = T };
        track.SetResourceReference(Shape.StrokeProperty, "Subtle");
        var arc = new Path { StrokeThickness = T, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
        var icon = new TextBlock { Text = "", FontFamily = (FontFamily)Application.Current.Resources["IconFont"], FontSize = 26,
                                   HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        icon.SetResourceReference(TextBlock.ForegroundProperty, "PanelFg");
        var bolt = new TextBlock { Text = "", FontFamily = icon.FontFamily, FontSize = 12, Margin = new Thickness(0, 40, 0, 0),
                                   HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                                   Foreground = new SolidColorBrush(Color.FromRgb(0x34, 0xC7, 0x59)) };
        ringHost.Children.Add(track); ringHost.Children.Add(arc); ringHost.Children.Add(icon); ringHost.Children.Add(bolt);
        grid.Children.Add(ringHost);
        var pct = Text("", 17, FontWeights.SemiBold);
        pct.HorizontalAlignment = HorizontalAlignment.Center; pct.VerticalAlignment = VerticalAlignment.Bottom;
        pct.Margin = new Thickness(0, 0, 0, 12);
        grid.Children.Add(pct);

        double shown = 0;
        void Draw(double frac)
        {
            frac = Math.Clamp(frac, 0.001, 0.9999);
            double r = (D - T) / 2, c = D / 2, a = frac * 2 * Math.PI;
            var fig = new PathFigure { StartPoint = new Point(c, c - r) };
            fig.Segments.Add(new ArcSegment(new Point(c + r * Math.Sin(a), c - r * Math.Cos(a)), new Size(r, r), 0, frac > 0.5, SweepDirection.Clockwise, true));
            arc.Data = new PathGeometry(new[] { fig });
        }
        refresh = () =>
        {
            if (!GetSystemPowerStatus(out var st) || st.BatteryLifePercent > 100) { pct.Text = "—"; return; }
            int p = st.BatteryLifePercent;
            bool plugged = st.ACLineStatus == 1;
            pct.Text = $"%{p}";
            bolt.Visibility = plugged ? Visibility.Visible : Visibility.Collapsed;
            arc.Stroke = new SolidColorBrush(p <= 20 && !plugged ? Color.FromRgb(0xFF, 0x3B, 0x30)
                                           : App.EnergySaver ? Color.FromRgb(0xFF, 0xCC, 0x00) : Color.FromRgb(0x34, 0xC7, 0x59));
            // Halka yeni değere doğru dolar (kısa animasyon, sonra durur)
            double from = shown, to = p / 100.0;
            shown = to;
            var start = DateTime.UtcNow;
            var timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
            timer.Tick += (_, _) =>
            {
                double t = Math.Min(1, (DateTime.UtcNow - start).TotalMilliseconds / 700);
                Draw(from + (to - from) * (1 - Math.Pow(1 - t, 3)));
                if (t >= 1) timer.Stop();
            };
            timer.Start();
        };
        Loaded += (_, _) => refresh();
        return grid;
    }

    UIElement NotesContent()
    {
        var dock = new DockPanel { Margin = new Thickness(16, 14, 14, 12) };
        var title = new TextBlock { Text = "Notlar", FontSize = 13, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 6),
                                    Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xCC, 0x00)) };
        DockPanel.SetDock(title, Dock.Top);
        dock.Children.Add(title);
        var box = new TextBox
        {
            Text = Config.Text ?? "", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Background = Brushes.Transparent,
            BorderThickness = new Thickness(0), FontSize = 13, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
        };
        box.SetResourceReference(Control.ForegroundProperty, "PanelFg");
        box.SetResourceReference(TextBoxBase.CaretBrushProperty, "PanelFg");
        var save = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        save.Tick += (_, _) => { save.Stop(); Config.Text = box.Text; App.Config.Save(); };
        box.TextChanged += (_, _) => { save.Stop(); save.Start(); };
        box.GotKeyboardFocus += (_, _) => ForceForeground(WindowHandle());
        dock.Children.Add(box);
        return dock;
    }

    // ---------------------------------------------------------------- Hava durumu
    UIElement WeatherContent()
    {
        var grid = new Grid { Margin = new Thickness(16, 13, 14, 13) };
        var info = new StackPanel();
        var place = Text("", 13, FontWeights.SemiBold);
        place.TextTrimming = TextTrimming.CharacterEllipsis;
        var temp = Text("", 40, FontWeights.Light);
        temp.Margin = new Thickness(-1, -4, 0, 0);
        info.Children.Add(place);
        info.Children.Add(temp);
        grid.Children.Add(info);

        var bottom = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
        var symbol = new TextBlock { FontFamily = new FontFamily("Segoe UI Symbol"), FontSize = 19, Margin = new Thickness(0, 0, 0, 2) };
        var cond = Text("", 12, FontWeights.SemiBold);
        cond.TextTrimming = TextTrimming.CharacterEllipsis;
        var range = Text("", 12, null, "PanelSub");
        bottom.Children.Add(symbol);
        bottom.Children.Add(cond);
        bottom.Children.Add(range);
        grid.Children.Add(bottom);

        // Şehir girişi: şehir seçilmemişse ya da "Şehri Değiştir" seçilince görünür
        var editor = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
        var hint = Text("Şehir yazıp Enter'a basın", 12, FontWeights.SemiBold, "PanelSub");
        hint.TextWrapping = TextWrapping.Wrap;
        var box = new TextBox
        {
            FontSize = 14, Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(6, 4, 6, 4), BorderThickness = new Thickness(0),
        };
        box.SetResourceReference(Control.BackgroundProperty, "Subtle");
        box.SetResourceReference(Control.ForegroundProperty, "PanelFg");
        box.SetResourceReference(TextBoxBase.CaretBrushProperty, "PanelFg");
        var error = Text("", 11, null, "PanelSub");
        error.TextWrapping = TextWrapping.Wrap;
        error.Margin = new Thickness(0, 6, 0, 0);
        editor.Children.Add(hint);
        editor.Children.Add(box);
        editor.Children.Add(error);
        grid.Children.Add(editor);

        void ShowEditor(bool on)
        {
            editor.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            info.Visibility = bottom.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
            if (on)
            {
                box.Text = App.Config.WeatherPlace ?? "";
                error.Text = "";
                Dispatcher.BeginInvoke(() => { ForceForeground(WindowHandle()); box.Focus(); Keyboard.Focus(box); box.SelectAll(); });
            }
        }
        box.GotKeyboardFocus += (_, _) => ForceForeground(WindowHandle());
        box.KeyDown += async (_, e) =>
        {
            if (e.Key == Key.Escape && App.Config.WeatherLat != null) { ShowEditor(false); e.Handled = true; return; }
            if (e.Key != Key.Enter || box.Text.Trim().Length == 0) return;
            e.Handled = true;
            error.Text = "Aranıyor…";
            var problem = await WeatherService.SetCityAsync(box.Text.Trim());
            if (problem != null) error.Text = problem;
            else ShowEditor(false);
        };
        menuItems = () =>
        {
            var change = new MenuItem { Header = "Şehri Değiştir…" };
            change.Click += (_, _) => ShowEditor(true);
            var update = new MenuItem { Header = "Şimdi Güncelle" };
            update.Click += (_, _) => WeatherService.Refresh(force: true);
            return new[] { change, update };
        };

        void Show()
        {
            if (App.Config.WeatherLat == null) { if (editor.Visibility != Visibility.Visible) ShowEditor(true); return; }
            place.Text = App.Config.WeatherPlace ?? "";
            if (WeatherService.Current is not { } w)
            {
                temp.Text = "—";
                cond.Text = WeatherService.LastError ?? "Yükleniyor…";
                symbol.Text = ""; range.Text = "";
                return;
            }
            var (sym, text, color) = WeatherService.Describe(w.Code, w.IsDay);
            temp.Text = $"{Math.Round(w.Temp):0}°";
            symbol.Text = sym;
            symbol.Foreground = new SolidColorBrush(color);
            cond.Text = text;
            range.Text = $"Y:{Math.Round(w.Max):0}°  D:{Math.Round(w.Min):0}°";
        }
        Action updated = () => Dispatcher.BeginInvoke(Show);
        Loaded += (_, _) => { WeatherService.Updated -= updated; WeatherService.Updated += updated; Show(); WeatherService.Refresh(); };
        Unloaded += (_, _) => WeatherService.Updated -= updated;
        refresh = () => WeatherService.Refresh(); // dakikada bir: veri 30 dk'dan eskiyse yeniden indirilir
        return grid;
    }

    // ---------------------------------------------------------------- Sistem (CPU / RAM / Disk)
    UIElement SystemContent()
    {
        var panel = new StackPanel { Margin = new Thickness(16, 13, 16, 12) };
        var title = Text("Sistem", 13, FontWeights.Bold);
        title.Margin = new Thickness(0, 0, 0, 6);
        panel.Children.Add(title);

        (TextBlock Value, Border Fill, Grid Track) Row(string label, Color color)
        {
            var head = new Grid { Margin = new Thickness(0, 4, 0, 3) };
            head.Children.Add(Text(label, 11.5, FontWeights.SemiBold, "PanelSub"));
            var value = Text("—", 11.5, FontWeights.SemiBold);
            value.HorizontalAlignment = HorizontalAlignment.Right;
            head.Children.Add(value);
            var track = new Grid { Height = 6 };
            var bg = new Border { CornerRadius = new CornerRadius(3) };
            bg.SetResourceReference(Border.BackgroundProperty, "Subtle");
            var fill = new Border { CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left, Width = 0, Background = new SolidColorBrush(color) };
            track.Children.Add(bg);
            track.Children.Add(fill);
            panel.Children.Add(head);
            panel.Children.Add(track);
            return (value, fill, track);
        }
        var cpu = Row("CPU", Color.FromRgb(0x0A, 0x84, 0xFF));
        var ram = Row("Bellek", Color.FromRgb(0x30, 0xD1, 0x58));
        var disk = Row("Disk", Color.FromRgb(0xFF, 0x9F, 0x0A));

        void Set((TextBlock Value, Border Fill, Grid Track) row, double? frac, string text)
        {
            row.Value.Text = text;
            double f = Math.Clamp(frac ?? 0, 0, 1);
            double w = row.Track.ActualWidth * f;
            row.Fill.BeginAnimation(WidthProperty, new DoubleAnimation(w, TimeSpan.FromMilliseconds(400)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            if (f > 0.9) row.Fill.Background = new SolidColorBrush(Color.FromRgb(0xFF, 0x45, 0x3A));
        }

        // CPU: iki ölçüm arasındaki ortalama (masaüstünde son 1 dakika, Bildirim Merkezi'nde son 2 sn)
        var sampler = new SystemStats.CpuSampler();
        refresh = () =>
        {
            if (!IsLoaded) return;
            var c = sampler.Next();
            Set(cpu, c, c is { } cv ? $"%{Math.Round(cv * 100):0}" : "—");
            if (SystemStats.Memory() is { } m)
                Set(ram, m.Used / (double)m.Total, $"{m.Used / 1073741824.0:0.0} / {m.Total / 1073741824.0:0} GB");
            if (SystemStats.SystemDisk() is { } d)
                Set(disk, d.Used / (double)d.Total, $"{d.Free / 1073741824.0:0} GB boş");
        };
        Loaded += (_, _) => Dispatcher.BeginInvoke(refresh, DispatcherPriority.Background);

        if (live)
        {
            var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
            timer.Tick += (_, _) => refresh?.Invoke();
            IsVisibleChanged += (_, e) =>
            {
                if ((bool)e.NewValue) { sampler.Next(); timer.Start(); Dispatcher.BeginInvoke(refresh, DispatcherPriority.Background); }
                else timer.Stop();
            };
        }
        return panel;
    }
}

/// <summary>Sistem kaynakları: sadece widget sorduğunda okunur (arka planda ölçüm yok).</summary>
internal static class SystemStats
{
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    [StructLayout(LayoutKind.Sequential)]
    struct MEMORYSTATUSEX
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);

    /// <summary>Son çağrıdan bu yana ortalama CPU kullanımı (0–1). İlk çağrıda null.</summary>
    public sealed class CpuSampler
    {
        long idle, total;
        public double? Next()
        {
            if (!GetSystemTimes(out var i, out var k, out var u)) return null;
            long t = k + u; // çekirdek süresi boşta süreyi de içerir
            double? r = null;
            if (total > 0 && t > total) r = 1 - (i - idle) / (double)(t - total);
            idle = i; total = t;
            return r is { } v ? Math.Clamp(v, 0, 1) : null;
        }
    }

    public static (ulong Used, ulong Total)? Memory()
    {
        var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (!GlobalMemoryStatusEx(ref m) || m.ullTotalPhys == 0) return null;
        return (m.ullTotalPhys - m.ullAvailPhys, m.ullTotalPhys);
    }

    public static (long Used, long Free, long Total)? SystemDisk()
    {
        try
        {
            var d = new DriveInfo(System.IO.Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\");
            if (!d.IsReady || d.TotalSize == 0) return null;
            return (d.TotalSize - d.AvailableFreeSpace, d.AvailableFreeSpace, d.TotalSize);
        }
        catch { return null; }
    }
}
