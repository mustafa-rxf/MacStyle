using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using static MacStyle.Native;

namespace MacStyle;

/// <summary>
/// Mission Control (Win+Tab, Alt+F3): ana ekrandaki bütün pencereler küçülüp kart olarak yan yana dizilir, tıklanan öne gelir.
/// Görüntüler Windows'un kendi canlı önizlemesidir (kopya alınmaz). Üstte masaüstleri, altta küçültülmüş pencereler durur.
/// Ok tuşları gezer, Enter açar, Delete ya da orta tuş kapatır. Kapalıyken hiçbir iş yapmaz.
/// </summary>
internal sealed class MissionControl : Window
{
    static MissionControl? current;
    /// <summary>Açıkken Windows bizi de tam ekran uygulama sayar; kısayol yine bize gelsin diye kanca buna bakar.</summary>
    public static bool IsOpen => current != null;

    public static void Toggle()
    {
        if (current is { } c) { c.Dismiss(null); return; }
        if (App.IsFullscreen) return;
        try
        {
            var w = new MissionControl();
            current = w;
            w.Show();
        }
        catch (Exception ex) { App.Log(ex); current?.Close(); current = null; }
    }

    internal sealed class Tile
    {
        public required IntPtr Window; public required string Title; public ImageSource? Icon;
        public Rect Real, From, To; public IntPtr Thumb; public Border Card = new(), Slot = new(); public FrameworkElement? CloseButton;
    }

    const double Head = 36, Pad = 7, LabelSpace = 48; // kartın başlığı, kenar payı, Arrange'in pencere başına ayırdığı yükseklik
    static readonly Brush CardFill = Frozen(0xB81B1B21), CardHot = Frozen(0xE0303038), CardRim = Frozen(0x2EFFFFFF), Soft = Frozen(0xB3FFFFFF), Hover = Frozen(0x33FFFFFF), Bar = Frozen(0x8C1B1B21);
    static Brush Frozen(uint c) { var b = new SolidColorBrush(Color.FromArgb((byte)(c >> 24), (byte)(c >> 16), (byte)(c >> 8), (byte)c)); b.Freeze(); return b; }

    readonly List<Tile> tiles = new(); // en üstteki pencere ilk
    readonly Canvas canvas = new() { Opacity = 0 };
    readonly Grid shade = new() { Opacity = 0 };
    readonly StackPanel minimized = new() { Orientation = Orientation.Horizontal };
    readonly StackPanel desktops = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 18, 0, 0), Opacity = 0 };
    readonly Border shelf;
    Tile? selected, pressed, dragged;
    Point pressedAt;
    (List<(Guid Id, string Name)> All, int Current) desks;
    readonly List<(Border Box, int Index)> drops = new(); // bırakılabilecek masaüstleri; -1: yeni
    IntPtr hwnd;
    double scale = 1;
    bool closing;
    DateTime openedAt = DateTime.UtcNow;

    MissionControl()
    {
        Title = "Mission Control";
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true; ShowActivated = false;
        Left = 0; Top = 0; Width = SystemParameters.PrimaryScreenWidth; Height = SystemParameters.PrimaryScreenHeight;
        FontFamily = (FontFamily)Application.Current.Resources["UiFont"]; FontSize = 12.5; Foreground = Brushes.White;
        var wall = Wallpapers.Screen();
        Background = wall != null ? new ImageBrush(wall) { Stretch = Stretch.UniformToFill } : new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x22));

        // Açılırken duvar kağıdı bulanıklaşıp koyulaşır: kartlar öne çıkar, yazılar beyaz resimde de okunur
        if (wall != null) shade.Children.Add(new Border { Background = new ImageBrush(Blurred(wall)) { Stretch = Stretch.UniformToFill } });
        shade.Children.Add(new Border { Background = Frozen(0x73000000) });
        shelf = new Border { Child = minimized, Background = Bar, BorderBrush = CardRim, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(22), Padding = new Thickness(8, 6, 8, 6), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 22), Opacity = 0 };

        var root = new Grid { Background = Brushes.Transparent };
        root.Children.Add(shade); root.Children.Add(canvas); root.Children.Add(desktops); root.Children.Add(shelf);
        Content = root;

        SourceInitialized += (_, _) =>
        {
            hwnd = new WindowInteropHelper(this).Handle;
            ShellWindow.Prepare(hwnd, rounded: false, noActivate: false);
            Showcase.Cloak(hwnd); // ilk kare hazır olana dek görünmesin
            scale = ShellWindow.Scale(this);
            Collect();
        };
        ContentRendered += (_, _) =>
        {
            foreach (var t in Enumerable.Reverse(tiles)) Register(t); // sonra eklenen üstte çizilir
            Step(0);
            if (!Showcase.Active) { int off = 0; DwmSetWindowAttribute(hwnd, 13 /*CLOAK*/, ref off, 4); ForceForeground(hwnd); Activate(); }
            openedAt = DateTime.UtcNow;
            Animate(0, 1, 300, () => Fade(canvas, 1, 150));
            Fade(shade, 1, 260); Fade(shelf, 1, 260); Fade(desktops, 1, 260);
            if (tiles.Count == 0) Fade(canvas, 1, 200);
        };
        root.MouseLeftButtonUp += (_, _) => Dismiss(null);
        root.MouseRightButtonUp += (_, _) => Dismiss(null);
        PreviewKeyDown += OnKey;
        Deactivated += (_, _) => { if (!closing && (DateTime.UtcNow - openedAt).TotalMilliseconds > 500) Dismiss(null); };
        Closed += (_, _) => { foreach (var t in tiles) Unregister(t); CompositionTarget.Rendering -= OnFrame; if (current == this) current = null; };
    }

    static void Fade(UIElement e, double to, int ms) => e.BeginAnimation(OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)));

    static (BitmapSource Of, BitmapSource Image)? blurred;
    /// <summary>Duvar kağıdının bulanık hâli: 160 piksele küçültülüp yumuşatılır, büyütülünce buzlu cam gibi durur. Bir kez hesaplanır.</summary>
    static BitmapSource Blurred(BitmapSource wall)
    {
        if (blurred is { } b && b.Of == wall) return b.Image;
        double k = 160.0 / wall.PixelWidth;
        var small = new FormatConvertedBitmap(new TransformedBitmap(wall, new ScaleTransform(k, k)), PixelFormats.Bgr32, null, 0);
        int w = small.PixelWidth, h = small.PixelHeight;
        var px = new byte[w * h * 4]; small.CopyPixels(px, w * 4, 0);
        for (int pass = 0; pass < 3; pass++) { px = Box(px, w, h, 4, 1, 0); px = Box(px, w, h, 4, 0, 1); }
        var img = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, px, w * 4); img.Freeze();
        blurred = (wall, img);
        return img;
    }

    static byte[] Box(byte[] src, int w, int h, int r, int dx, int dy)
    {
        var o = new byte[src.Length];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                for (int c = 0; c < 3; c++)
                {
                    int sum = 0;
                    for (int i = -r; i <= r; i++) sum += src[(Math.Clamp(y + i * dy, 0, h - 1) * w + Math.Clamp(x + i * dx, 0, w - 1)) * 4 + c];
                    o[(y * w + x) * 4 + c] = (byte)(sum / (2 * r + 1));
                }
        return o;
    }

    void Collect()
    {
        int sw = GetSystemMetrics(SM_CXSCREEN), sh = GetSystemMetrics(SM_CYSCREEN);
        var cache = new Dictionary<uint, (string?, string?)>();
        EnumWindows((h, _) =>
        {
            if (!WindowTracker.IsTaskbarWindow(h) || WindowTracker.IsOwn(h) || ClassName(h) is "Progman" or "WorkerW") return true;
            var (id, exe) = WindowTracker.Identify(h, cache);
            var icon = id == null ? null : IconLoader.ForApp(id, exe, null, h, (int)(64 * scale));
            if (IsIconic(h)) { if (minimized.Children.Count < 14) minimized.Children.Add(MinimizedIcon(h, icon)); return true; }
            if (!GetWindowRect(h, out var r)) return true;
            int vw = Math.Min(r.Right, sw) - Math.Max(r.Left, 0), vh = Math.Min(r.Bottom, sh) - Math.Max(r.Top, 0);
            if (vw < 80 || vh < 60) return true; // başka ekranda
            tiles.Add(new Tile { Window = h, Title = WindowTitle(h), Icon = icon, Real = new Rect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top) });
            return true;
        }, IntPtr.Zero);
        desks = ReadDesktops();
        shelf.Visibility = minimized.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Desktops();
        Layout();
    }

    /// <summary>Kartları yerleştirir. Çağıran, animasyonun başlangıcını (From) sonradan değiştirebilir.</summary>
    void Layout()
    {
        canvas.Children.Clear();
        double w = GetSystemMetrics(SM_CXSCREEN), h = GetSystemMetrics(SM_CYSCREEN), top = 122, bottom = shelf.Visibility == Visibility.Visible ? 112 : 36;
        foreach (var t in tiles) t.From = t.Real;
        Arrange(tiles, new Rect(48 * scale, top * scale, w - 96 * scale, h - (top + bottom) * scale), 34 * scale, LabelSpace * scale);
        foreach (var t in tiles) { t.To.Offset(0, Head * scale); AddCard(t); }
        if (tiles.Count > 0) return;
        var none = new TextBlock { Text = minimized.Children.Count > 0 ? "Açık pencerelerin hepsi küçültülmüş" : "Açık pencere yok", FontSize = 20, Opacity = 0.8 };
        none.Measure(new Size(2000, 200));
        Canvas.SetLeft(none, (Width - none.DesiredSize.Width) / 2); Canvas.SetTop(none, Height * 0.46);
        canvas.Children.Add(none);
    }

    /// <summary>
    /// Pencereleri satırlara dizer: birbirlerine göre boyutları korunur, hepsi sığan en büyük ölçek seçilir.
    /// Ekrandaki yerleri gözetilir (soldaki solda, üstteki üstte kalır).
    /// </summary>
    internal static void Arrange(List<Tile> all, Rect area, double gap, double label)
    {
        if (all.Count == 0) return;
        var byY = all.OrderBy(t => t.From.Y + t.From.Height / 2).ToList();
        double best = 0; List<List<Tile>> rows = new();
        for (int n = 1; n <= all.Count; n++)
        {
            var split = Enumerable.Range(0, n).Select(i => byY.Skip(all.Count * i / n).Take(all.Count * (i + 1) / n - all.Count * i / n).ToList()).Where(r => r.Count > 0).ToList();
            double k = Math.Min(1, split.Min(r => (area.Width - gap * (r.Count - 1)) / r.Sum(t => t.From.Width)));
            k = Math.Min(k, (area.Height - (gap * 0.4) * (split.Count - 1) - label * split.Count) / split.Sum(r => r.Max(t => t.From.Height)));
            if (k > best) { best = k; rows = split; }
        }
        best = Math.Max(0.02, Math.Min(best, 0.86));
        double total = rows.Sum(r => r.Max(t => t.From.Height) * best + label) + gap * 0.4 * (rows.Count - 1);
        double y = area.Y + Math.Max(0, (area.Height - total) / 2);
        foreach (var r in rows)
        {
            double h = r.Max(t => t.From.Height) * best, x = area.X + (area.Width - r.Sum(t => t.From.Width * best) - gap * (r.Count - 1)) / 2;
            foreach (var t in r.OrderBy(t => t.From.X + t.From.Width / 2))
            {
                t.To = new Rect(x, y + (h - t.From.Height * best) / 2, t.From.Width * best, t.From.Height * best);
                x += t.To.Width + gap;
            }
            y += h + label + gap * 0.4;
        }
    }

    // ---------------------------------------------------------------- Kartlar
    static TextBlock Glyph(string g, double size) => new() { Text = g, FontFamily = (FontFamily)Application.Current.Resources["IconFont"], FontSize = size, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

    void AddCard(Tile t)
    {
        // Canlı önizleme pencere içeriğinin üstüne çizilir; kartın başlığı onun üstünde, kenarı çevresinde kalır
        var r = new Rect(t.To.X / scale, t.To.Y / scale, t.To.Width / scale, t.To.Height / scale);
        var head = new Grid { Height = Head - Pad / 2, VerticalAlignment = VerticalAlignment.Top };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (t.Icon != null)
        {
            var icon = new Image { Source = t.Icon, Width = 19, Height = 19, Margin = new Thickness(5, 0, 8, 0) };
            RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
            head.Children.Add(icon);
        }
        var title = new TextBlock { Text = t.Title, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(title, 1); head.Children.Add(title);
        var close = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Background = Brushes.Transparent, Child = Glyph("\uE711", 10), Opacity = 0, Margin = new Thickness(4, 0, 1, 0), ToolTip = "Kapat" };
        close.MouseEnter += (_, _) => close.Background = Hover;
        close.MouseLeave += (_, _) => close.Background = Brushes.Transparent;
        close.MouseLeftButtonUp += (_, e) => { e.Handled = true; CloseWindow(t); };
        System.Windows.Automation.AutomationProperties.SetName(close, "Kapat: " + t.Title);
        Grid.SetColumn(close, 2); head.Children.Add(close);
        t.CloseButton = close;

        t.Slot = new Border { Margin = new Thickness(0, Head - 1, 0, 0), Background = Frozen(0x40000000) };
        var body = new Grid(); body.Children.Add(t.Slot); body.Children.Add(head);
        t.Card = new Border
        {
            Width = r.Width + 2 * Pad + 2, Height = r.Height + Head + Pad + 2, CornerRadius = new CornerRadius(13), Padding = new Thickness(Pad, 1, Pad, Pad),
            Background = CardFill, BorderThickness = new Thickness(1), BorderBrush = CardRim, Child = body, Cursor = Cursors.Hand,
        };
        Canvas.SetLeft(t.Card, r.X - Pad - 1); Canvas.SetTop(t.Card, r.Y - Head - 1);
        t.Card.MouseEnter += (_, _) => Select(t);
        t.Card.MouseLeave += (_, _) => { if (selected == t) Select(null); };
        t.Card.MouseLeftButtonDown += (_, e) => { pressed = t; pressedAt = e.GetPosition(this); };
        t.Card.MouseMove += (_, e) => Drag(t, e.GetPosition(this), e.LeftButton == MouseButtonState.Pressed);
        t.Card.LostMouseCapture += (_, _) => { if (dragged == t) EndDrag(); };
        t.Card.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (dragged == t) Drop(t, e.GetPosition(this));
            else if (pressed == t) Dismiss(t);
            pressed = null;
        };
        t.Card.MouseUp += (_, e) => { if (e.ChangedButton == MouseButton.Middle) { e.Handled = true; CloseWindow(t); } };
        System.Windows.Automation.AutomationProperties.SetName(t.Card, t.Title);
        canvas.Children.Add(t.Card);
    }

    void Select(Tile? t)
    {
        if (closing || selected == t) return;
        if (selected is { } old) { old.Card.Background = CardFill; old.Card.BorderBrush = CardRim; old.CloseButton!.Opacity = 0; }
        selected = t;
        if (t != null) { t.Card.Background = CardHot; t.Card.BorderBrush = Brushes.White; t.CloseButton!.Opacity = 1; }
    }

    void OnKey(object s, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        e.Handled = true;
        switch (key)
        {
            case Key.Escape: case Key.F3: Dismiss(null); break;
            case Key.Enter: case Key.Space: Dismiss(selected); break;
            case Key.Delete: if (selected is { } t) CloseWindow(t); break;
            case Key.Left: Move(-1, 0); break;
            case Key.Right: Move(1, 0); break;
            case Key.Up: Move(0, -1); break;
            case Key.Down: Move(0, 1); break;
            default: e.Handled = false; break;
        }
    }

    void Move(int dx, int dy) { if (tiles.Count > 0) Select(selected == null ? tiles[0] : Next(tiles, selected, dx, dy) ?? selected); }

    /// <summary>Verilen yöndeki en yakın kart; yana kayma iki kat uzak sayılır.</summary>
    internal static Tile? Next(List<Tile> all, Tile from, int dx, int dy)
    {
        static Point Mid(Rect r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);
        var a = Mid(from.To);
        return all.Where(t => t != from).Select(t => (t, v: Mid(t.To) - a))
            .Select(p => (p.t, along: p.v.X * dx + p.v.Y * dy, side: Math.Abs(p.v.X * dy) + Math.Abs(p.v.Y * dx)))
            .Where(p => p.along > 1 && (dy == 0 || p.along > from.To.Height * 0.3) && (dx == 0 || p.side < from.To.Height))
            .OrderBy(p => p.along + 2 * p.side).Select(p => p.t).FirstOrDefault();
    }

    /// <summary>Pencereye kapanmasını söyler. Kapanırsa kalanlar yeniden dizilir; kaydetmeyi sorarsa o pencereye geçilir.</summary>
    async void CloseWindow(Tile t)
    {
        try
        {
            if (closing || !PostMessage(t.Window, 0x0010 /*WM_CLOSE*/, IntPtr.Zero, IntPtr.Zero)) return;
            openedAt = DateTime.UtcNow; // kapanan pencere yüzünden odak bir an değişirse ekran kapanmasın
            for (int i = 0; i < 16 && IsWindow(t.Window) && IsWindowVisible(t.Window); i++) await Task.Delay(50);
            if (closing || !tiles.Contains(t)) return;
            if (IsWindow(t.Window) && IsWindowVisible(t.Window)) { Dismiss(t); return; }
            Rebuild();
        }
        catch (Exception ex) { App.Log(ex); }
    }

    /// <summary>Pencereler ya da masaüstleri değişti: baştan toplar, kalan kartlar eski yerlerinden yenisine kayar.</summary>
    void Rebuild()
    {
        if (closing) return;
        openedAt = DateTime.UtcNow;
        Select(null); pressed = dragged = null;
        var was = tiles.ToDictionary(x => x.Window, x => x.To);
        foreach (var t in tiles) Unregister(t);
        tiles.Clear(); minimized.Children.Clear();
        canvas.BeginAnimation(OpacityProperty, null); canvas.Opacity = 0;
        Collect();
        foreach (var t in Enumerable.Reverse(tiles)) Register(t);
        foreach (var t in tiles) t.From = was.TryGetValue(t.Window, out var r) ? r : t.To;
        Step(0);
        Animate(0, 1, 220, () => { foreach (var x in tiles) x.From = x.Real; Fade(canvas, 1, 120); });
        ForceForeground(hwnd); Activate();
    }

    // ---------------------------------------------------------------- Sürükleyip başka masaüstüne bırakma
    void Drag(Tile t, Point p, bool down)
    {
        if (closing || !down || pressed != t || !VirtualDesktops.Works) return;
        if (dragged == null)
        {
            if ((p - pressedAt).Length < 7) return;
            dragged = t;
            t.Card.CaptureMouse();
            Unregister(t); Register(t); // diğerlerinin üstünde çizilsin
            t.Card.Opacity = 0.3;
        }
        // Görüntü küçülüp imlecin hemen altında gezer: üstünde durulan masaüstü görünür kalsın
        double k = Math.Min(1, 160 * scale / Math.Max(t.To.Width, t.To.Height)), w = t.To.Width * k, h = t.To.Height * k, x = p.X * scale - w / 2, y = p.Y * scale + 14 * scale;
        Draw(t, new Rect(x, y, w, h), 225);
        int over = Over(p);
        foreach (var d in drops) Mark(d.Box, d.Index == over && over != desks.Current, d.Index == desks.Current);
    }

    static void Mark(Border b, bool hot, bool on) { b.BorderBrush = hot || on ? Brushes.White : CardRim; b.BorderThickness = new Thickness(hot ? 3 : on ? 2 : 1); }

    /// <summary>İmlecin üstünde durduğu masaüstü; -1: yeni, -2: hiçbiri.</summary>
    int Over(Point p)
    {
        foreach (var (box, i) in drops)
        {
            var r = new Rect(box.TranslatePoint(new Point(), this), box.RenderSize); r.Inflate(9, 22);
            if (r.Contains(p)) return i;
        }
        return -2;
    }

    void EndDrag()
    {
        if (dragged is not { } t) return;
        dragged = null;
        t.Card.ReleaseMouseCapture(); t.Card.Opacity = 1;
        foreach (var d in drops) Mark(d.Box, false, d.Index == desks.Current);
        if (!closing) Step(1);
    }

    async void Drop(Tile t, Point p)
    {
        try
        {
            int to = Over(p);
            EndDrag();
            if (to == -2 || to == desks.Current) return;
            openedAt = DateTime.UtcNow;
            if (to == -1) { if (!await AddDesktop()) return; to = desks.All.Count - 1; }
            if (!VirtualDesktops.Move(t.Window, desks.All[to].Id)) return;
            await Task.Delay(120);
            Rebuild();
        }
        catch (Exception ex) { App.Log(ex); }
    }

    /// <summary>Yeni masaüstü açar; kayıt defterine yazılmasını bekler.</summary>
    async Task<bool> AddDesktop()
    {
        int had = desks.All.Count;
        if (!VirtualDesktops.Add()) return false;
        for (int i = 0; i < 20 && (desks = ReadDesktops()).All.Count <= had; i++) await Task.Delay(50);
        return desks.All.Count > had;
    }

    async void NewDesktop()
    {
        if (closing) return;
        if (!VirtualDesktops.Works) { Leave(() => Chord((byte)'D')); return; }
        try { if (await AddDesktop()) Rebuild(); } catch (Exception ex) { App.Log(ex); }
    }

    /// <summary>Masaüstünü siler; pencereleri yanındakine geçer. İçinde bulunduğumuz silinirse Windows yanındakine geçirir.</summary>
    async void RemoveDesktop(int i)
    {
        try
        {
            if (closing || desks.All.Count < 2) return;
            if (!VirtualDesktops.Works) { Leave(() => Chord(0x73 /*F4*/)); return; }
            int had = desks.All.Count;
            openedAt = DateTime.UtcNow.AddSeconds(1);
            if (!VirtualDesktops.Remove(desks.All[i].Id, desks.All[i > 0 ? i - 1 : 1].Id)) return;
            for (int k = 0; k < 20 && ReadDesktops().All.Count >= had; k++) await Task.Delay(50);
            await Task.Delay(i == desks.Current ? 350 : 120);
            Rebuild();
        }
        catch (Exception ex) { App.Log(ex); }
    }

    FrameworkElement MinimizedIcon(IntPtr h, ImageSource? icon)
    {
        var img = new Image { Source = icon, Width = 44, Height = 44 };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        var b = new Border { Child = img, Padding = new Thickness(7), CornerRadius = new CornerRadius(15), Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = WindowTitle(h) };
        System.Windows.Automation.AutomationProperties.SetName(b, WindowTitle(h));
        b.MouseEnter += (_, _) => b.Background = Hover;
        b.MouseLeave += (_, _) => b.Background = Brushes.Transparent;
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; closing = true; Close(); if (!Genie.Restore(h)) ActivateWindow(h); };
        return b;
    }

    // ---------------------------------------------------------------- Masaüstleri
    /// <summary>Windows'un sanal masaüstleri: kaç tane var, hangisindeyiz, adları. Hiç eklenmemişse tek masaüstü.</summary>
    internal static (List<(Guid Id, string Name)> All, int Current) ReadDesktops()
    {
        const string root = @"Software\Microsoft\Windows\CurrentVersion\Explorer\";
        using var main = Registry.CurrentUser.OpenSubKey(root + "VirtualDesktops");
        using var session = Registry.CurrentUser.OpenSubKey(root + $@"SessionInfo\{System.Diagnostics.Process.GetCurrentProcess().SessionId}\VirtualDesktops");
        return ParseDesktops(main?.GetValue("VirtualDesktopIDs") as byte[], (session?.GetValue("CurrentVirtualDesktop") ?? main?.GetValue("CurrentVirtualDesktop")) as byte[],
            id => { using var k = main?.OpenSubKey($@"Desktops\{id:B}"); return k?.GetValue("Name") as string; });
    }

    internal static (List<(Guid Id, string Name)> All, int Current) ParseDesktops(byte[]? ids, byte[]? now, Func<Guid, string?> name)
    {
        var names = new List<(Guid Id, string Name)>(); int at = 0;
        for (int i = 0; ids != null && i + 16 <= ids.Length; i += 16)
        {
            if (now is { Length: 16 } && ids.AsSpan(i, 16).SequenceEqual(now)) at = names.Count;
            var id = new Guid(ids.AsSpan(i, 16));
            names.Add((id, name(id) is { Length: > 0 } n ? n : $"Masaüstü {names.Count + 1}"));
        }
        if (names.Count == 0) names.Add((Guid.Empty, "Masaüstü 1"));
        return (names, at);
    }

    void Desktops()
    {
        var (names, at) = desks;
        desktops.Children.Clear(); drops.Clear();
        var apps = names.Count > 1 ? Elsewhere() : new();
        var wall = Wallpapers.Screen();
        Brush pic = wall != null ? new ImageBrush(wall) { Stretch = Stretch.UniformToFill } : CardFill;
        const int max = 9;
        for (int i = 0; i < Math.Min(names.Count, max); i++)
        {
            int n = i;
            desktops.Children.Add(DesktopItem(n, names[i].Name, pic, apps.TryGetValue(names[i].Id, out var icons) ? Row(icons) : null, i == at, names.Count > 1 && (VirtualDesktops.Works || i == at), () => Leave(() => { for (int k = 0; k < Math.Abs(n - at); k++) Chord(n > at ? (byte)0x27 : (byte)0x25); })));
        }
        desktops.Children.Add(DesktopItem(-1, "Yeni", CardFill, Glyph("\uE710", 16), false, false, NewDesktop));
    }

    /// <summary>Diğer masaüstlerindeki uygulamaların simgeleri (her masaüstü için en çok dört).</summary>
    Dictionary<Guid, List<ImageSource>> Elsewhere()
    {
        var found = new Dictionary<Guid, List<ImageSource>>(); var seen = new HashSet<(Guid, string)>();
        var cache = new Dictionary<uint, (string?, string?)>();
        EnumWindows((h, _) =>
        {
            if (WindowTracker.IsTaskbarWindow(h) || !WindowTracker.IsTaskbarWindow(h, elsewhere: true) || WindowTracker.IsOwn(h)) return true;
            var desk = VirtualDesktops.Of(h);
            if (desk == Guid.Empty || WindowTracker.Identify(h, cache) is not { id: { } id } who || !seen.Add((desk, id))) return true;
            if (!found.TryGetValue(desk, out var list)) found[desk] = list = new();
            if (list.Count < 4 && IconLoader.ForApp(id, who.exe, null, h, (int)(32 * scale)) is { } icon) list.Add(icon);
            return true;
        }, IntPtr.Zero);
        return found;
    }

    static UIElement Row(List<ImageSource> icons)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        foreach (var i in icons)
        {
            var img = new Image { Source = i, Width = 18, Height = 18, Margin = new Thickness(2, 0, 2, 0) };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            sp.Children.Add(img);
        }
        return sp;
    }

    FrameworkElement DesktopItem(int index, string name, Brush fill, UIElement? child, bool on, bool removable, Action click)
    {
        var box = new Border { Width = 96, Height = 60, CornerRadius = new CornerRadius(10), Background = fill, Child = child, BorderThickness = new Thickness(on ? 2 : 1), BorderBrush = on ? Brushes.White : CardRim };
        var label = new TextBlock { Text = name, FontSize = 11.5, FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal, Foreground = on ? Brushes.White : Soft, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 96, Margin = new Thickness(0, 5, 0, 0) };
        var sp = new StackPanel { Margin = new Thickness(8, 0, 8, 0), Background = Brushes.Transparent, Cursor = Cursors.Hand };
        var top = new Grid(); top.Children.Add(box);
        if (removable)
        {
            var x = new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Background = CardHot, BorderBrush = CardRim, BorderThickness = new Thickness(1), Child = Glyph("\uE711", 8), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 4, 0), Opacity = 0, ToolTip = "Masaüstünü sil (pencereler yandakine geçer)" };
            x.MouseLeftButtonUp += (_, e) => { e.Handled = true; RemoveDesktop(index); };
            sp.MouseEnter += (_, _) => x.Opacity = 1;
            sp.MouseLeave += (_, _) => x.Opacity = 0;
            top.Children.Add(x);
        }
        drops.Add((box, index));
        sp.Children.Add(top); sp.Children.Add(label);
        System.Windows.Automation.AutomationProperties.SetName(box, name);
        sp.MouseEnter += (_, _) => { if (!on) box.BorderBrush = Soft; };
        sp.MouseLeave += (_, _) => { if (!on) box.BorderBrush = CardRim; };
        sp.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
        return sp;
    }

    /// <summary>Ekranı kapatır, sonra masaüstünü değiştirir (Windows geçişi kendi animasyonuyla yapar).</summary>
    void Leave(Action then)
    {
        if (closing) return;
        closing = true;
        Close();
        Application.Current.Dispatcher.BeginInvoke(then, DispatcherPriority.Background);
    }

    /// <summary>Win+Ctrl+tuş: Windows'un masaüstü kısayolları.</summary>
    static void Chord(byte key)
    {
        const uint up = 2; uint ext = key is 0x25 or 0x27 ? 1u : 0;
        keybd_event(0x5B, 0, 0, UIntPtr.Zero); keybd_event(0x11, 0, 0, UIntPtr.Zero);
        keybd_event(key, 0, ext, UIntPtr.Zero); keybd_event(key, 0, ext | up, UIntPtr.Zero);
        keybd_event(0x11, 0, up, UIntPtr.Zero); keybd_event(0x5B, 0, up, UIntPtr.Zero);
    }

    // ---------------------------------------------------------------- Önizlemeler ve animasyon
    void Register(Tile t) { if (WindowPreview.DwmRegisterThumbnail(hwnd, t.Window, out var th) == 0) t.Thumb = th; }
    static void Unregister(Tile t) { if (t.Thumb != IntPtr.Zero) WindowPreview.DwmUnregisterThumbnail(t.Thumb); t.Thumb = IntPtr.Zero; }

    static void Draw(Tile t, Rect r, byte opacity)
    {
        if (t.Thumb == IntPtr.Zero) return;
        var p = new WindowPreview.THUMB { Flags = 0x1 | 0x4 | 0x8, Opacity = opacity, Visible = true, Dest = new RECT { Left = (int)Math.Round(r.X), Top = (int)Math.Round(r.Y), Right = (int)Math.Round(r.Right), Bottom = (int)Math.Round(r.Bottom) } };
        WindowPreview.DwmUpdateThumbnailProperties(t.Thumb, ref p);
    }

    void Step(double k)
    {
        foreach (var t in tiles)
        {
            double x = t.From.X + (t.To.X - t.From.X) * k, y = t.From.Y + (t.To.Y - t.From.Y) * k;
            double w = t.From.Width + (t.To.Width - t.From.Width) * k, h = t.From.Height + (t.To.Height - t.From.Height) * k;
            Draw(t, new Rect(x, y, Math.Max(0, w), Math.Max(0, h)), 255);
        }
    }

    double from, to; int ms; Action? then;
    TimeSpan started;
    void Animate(double a, double b, int duration, Action done)
    {
        from = a; to = b; ms = duration; then = done; started = TimeSpan.MinValue;
        CompositionTarget.Rendering -= OnFrame;
        CompositionTarget.Rendering += OnFrame;
    }

    void OnFrame(object? s, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (started == TimeSpan.MinValue) started = now;
        double t = Math.Min(1, (now - started).TotalMilliseconds / ms);
        Step(from + (to - from) * (1 - Math.Pow(1 - t, 3)));
        if (t < 1) return;
        CompositionTarget.Rendering -= OnFrame;
        then?.Invoke();
    }

    void Dismiss(Tile? chosen)
    {
        if (closing) return;
        closing = true;
        EndDrag();
        foreach (var t in tiles) t.From = t.Real;
        canvas.BeginAnimation(OpacityProperty, null); canvas.Opacity = 0;
        if (chosen != null)
        {
            // Seçilen pencere geri dönerken diğerlerinin üstünde olsun; gerçek pencere de şimdiden öne gelsin
            if (chosen.Thumb != IntPtr.Zero) { Unregister(chosen); Register(chosen); }
            ActivateWindow(chosen.Window);
        }
        Fade(shade, 0, 200); Fade(shelf, 0, 120); Fade(desktops, 0, 120);
        Animate(1, 0, 230, Close);
    }

    /// <summary>Geliştirme: pencere önizlemesi olmadan (DWM çizimi RenderTargetBitmap'e girmez) yerleşimi gösterir.</summary>
    internal static MissionControl ForShowcase()
    {
        var w = new MissionControl();
        w.Show();
        foreach (var t in w.tiles) { t.Slot.Child = new Image { Source = t.Icon, Width = 64 }; t.Slot.Background = Frozen(0x55FFFFFF); }
        return w;
    }
}
