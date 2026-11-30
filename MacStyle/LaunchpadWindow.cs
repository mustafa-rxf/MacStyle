using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using static MacStyle.Native;

namespace MacStyle;

/// <summary>
/// macOS Launchpad: tüm uygulamalar tam ekranda, bulanık duvar kağıdının üstünde ızgara halinde.
/// Sayfalar fare tekerleği / ok tuşları / noktalarla değişir, yazınca anında filtrelenir.
/// Pencere bir kez oluşturulur, kapanınca sadece gizlenir. Kapalıyken hiçbir iş yapmaz.
/// </summary>
internal sealed class LaunchpadWindow : Window
{
    static LaunchpadWindow? instance;

    /// <summary>Açıksa kapatır, kapalıysa açar.</summary>
    public static void Toggle()
    {
        instance ??= new LaunchpadWindow();
        if (instance.IsVisible && !instance.closing && !instance.prewarming) instance.Dismiss();
        else _ = instance.OpenAsync();
    }

    /// <summary>
    /// Açılıştan sonra boştayken bir kez: pencereyi ekran dışında oluşturur, ızgarayı kurar ve simgeleri
    /// arka planda yükler. Böylece ilk açılışta simgeler hazırdır ve animasyon takılmaz.
    /// </summary>
    public static async void Prewarm()
    {
        try
        {
            instance ??= new LaunchpadWindow();
            var w = instance;
            if (w.IsVisible || w.hwnd != IntPtr.Zero) return;
            await SearchIndex.EnsureLoaded();
            w.ComputeGrid();
            w.prewarming = true;
            w.ShowActivated = false;
            w.Left = -30000; w.Top = -30000;
            w.Show();
            w.Build();
            w.Hide();
            w.prewarming = false;
        }
        catch (Exception ex) { App.Log(ex); }
    }

    const int Cols = 7, Rows = 5, PerPage = Cols * Rows;
    static readonly StringComparer NameOrder = StringComparer.Create(new CultureInfo("tr-TR"), true);
    static readonly Brush Dim = Frozen(new SolidColorBrush(Color.FromArgb(0x66, 0, 0, 0)));
    static readonly Brush DotOn = Frozen(new SolidColorBrush(Color.FromArgb(0xF2, 0xFF, 0xFF, 0xFF)));
    static readonly Brush DotOff = Frozen(new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF)));

    readonly Grid root = new();
    readonly Border background = new();
    readonly Grid content = new();
    readonly ScaleTransform zoom = new(1, 1);
    readonly TextBox search;
    readonly TextBlock placeholder;
    readonly Grid pagesHost = new() { ClipToBounds = true };
    readonly StackPanel strip = new() { Orientation = Orientation.Horizontal };
    readonly TranslateTransform stripMove = new();
    readonly StackPanel dots = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
    readonly TextBlock empty;

    /// <summary>Simgeler Launchpad boyutunda ayrıca önbelleklenir (arama penceresindekiler küçük). Arka planda dolar.</summary>
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, ImageSource?> icons = new();
    /// <summary>Simgesi henüz gelmemiş görüntüler (anahtar → bekleyen Image'ler).</summary>
    readonly Dictionary<string, List<Image>> waiting = new();
    List<List<(SearchEntry Entry, Image Image)>> pages = new();
    /// <summary>Tüm uygulamaların hazır sayfaları (arama temizlenince yeniden kurulmaz).</summary>
    List<UIElement> allGrids = new();
    List<List<(SearchEntry Entry, Image Image)>> allPages = new();
    string builtSignature = "";
    Thread? loader;
    int page;
    bool closing, prewarming;
    IntPtr hwnd;
    DateTime openedAt, lastWheel;
    double pageWidth, tileWidth, tileHeight, iconSize;

    LaunchpadWindow()
    {
        Title = "Launchpad";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        FontFamily = (FontFamily)Application.Current.Resources["UiFont"];
        Foreground = Brushes.White;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);

        root.Children.Add(background);
        root.Children.Add(new Border { Background = Dim, IsHitTestVisible = false });

        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.RowDefinitions.Add(new RowDefinition());
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.RenderTransform = zoom;
        content.RenderTransformOrigin = new Point(0.5, 0.5);

        // Arama kutusu (üstte ortada, küçük hap)
        var box = new Border
        {
            Width = 240, Height = 32, CornerRadius = new CornerRadius(9), Margin = new Thickness(0, 46, 0, 0),
            Background = Frozen(new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF))),
            BorderBrush = Frozen(new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF))), BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        var boxGrid = new Grid { Margin = new Thickness(10, 0, 10, 0) };
        boxGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        boxGrid.ColumnDefinitions.Add(new ColumnDefinition());
        boxGrid.Children.Add(new TextBlock
        {
            Text = "", FontFamily = (FontFamily)Application.Current.Resources["IconFont"], FontSize = 13,
            Opacity = 0.75, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 8, 0),
        });
        placeholder = new TextBlock { Text = "Ara", FontSize = 14, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        search = new TextBox
        {
            FontSize = 14, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Brushes.White,
            CaretBrush = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(0),
        };
        search.TextChanged += (_, _) =>
        {
            placeholder.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Build();
        };
        var field = new Grid();
        field.Children.Add(placeholder);
        field.Children.Add(search);
        Grid.SetColumn(field, 1);
        boxGrid.Children.Add(field);
        box.Child = boxGrid;
        content.Children.Add(box);

        // Sayfalar: yan yana dizilir, kaydırılarak geçilir. Şerit bir Canvas içinde: Grid'e doğrudan konursa
        // WPF onu ilk sayfa genişliğinde kırpar ve diğer sayfalar boş görünür.
        strip.RenderTransform = stripMove;
        var stripHost = new Canvas();
        stripHost.Children.Add(strip);
        pagesHost.Children.Add(stripHost);
        empty = new TextBlock
        {
            Text = "Sonuç yok", FontSize = 20, Opacity = 0.7, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed,
        };
        pagesHost.Children.Add(empty);
        Grid.SetRow(pagesHost, 1);
        content.Children.Add(pagesHost);

        dots.Margin = new Thickness(0, 0, 0, 34);
        dots.Height = 20;
        Grid.SetRow(dots, 2);
        content.Children.Add(dots);

        root.Children.Add(content);
        Content = root;

        SourceInitialized += (_, _) =>
        {
            hwnd = new WindowInteropHelper(this).Handle;
            ShellWindow.Prepare(hwnd, rounded: false, noActivate: false);
        };
        Deactivated += (_, _) =>
        {
            if (!IsVisible || closing) return;
            if ((DateTime.UtcNow - openedAt).TotalMilliseconds < 400) { Dispatcher.BeginInvoke(() => ForceForeground(hwnd)); return; }
            Dismiss();
        };
        PreviewKeyDown += OnKey;
        PreviewMouseWheel += OnWheel;
        // Boşluğa (simge olmayan yere) tıklayınca kapan
        root.MouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject d && (Find<Border>(d, b => b.Tag is SearchEntry) != null || Find<TextBox>(d) != null || Find<Ellipse>(d) != null))
                return;
            Dismiss();
        };
        Closing += (_, e) => { if (!PopupPanel.Quitting) { e.Cancel = true; Dismiss(); } };
    }

    async Task OpenAsync()
    {
        closing = false;
        ComputeGrid();
        Left = 0; Top = 0;

        // Arka plan: macOS gibi bulanık duvar kağıdı (pencereler görünmez)
        var bd = Widgets.Wallpaper ?? Backdrop.FromWallpaper();
        background.Background = bd != null
            ? new ImageBrush(bd.Image) { Stretch = Stretch.UniformToFill }
            : new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x22));

        if (search.Text.Length > 0) search.Text = "";
        else if (page != 0) { page = 0; stripMove.BeginAnimation(TranslateTransform.XProperty, null); stripMove.X = 0; BuildDots(); }
        if (allGrids.Count == 0 && SearchIndex.Apps.Count > 0) Build(); // önceden hazırlanmadıysa (hızlı açıldı)
        root.Opacity = 0;
        ShowActivated = true;
        Show();
        ForceForeground(hwnd);
        Activate();
        search.Focus();
        Keyboard.Focus(search);
        openedAt = DateTime.UtcNow;

        var dur = TimeSpan.FromMilliseconds(260);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        root.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
        zoom.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.08, 1, dur) { EasingFunction = ease });
        zoom.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.08, 1, dur) { EasingFunction = ease });

        // Yeni kurulan/kaldırılan uygulamalar: liste arka planda tazelenir, değiştiyse animasyondan sonra yeniden kurulur
        SearchIndex.RefreshInBackground();
        await SearchIndex.EnsureLoaded();
        if (IsVisible && !closing && Signature() != builtSignature)
        {
            await Task.Delay(300);
            if (IsVisible && !closing && search.Text.Length == 0) Build();
        }
    }

    /// <summary>Izgara ölçüleri ekran boyutuna göre.</summary>
    void ComputeGrid()
    {
        double screenW = SystemParameters.PrimaryScreenWidth, screenH = SystemParameters.PrimaryScreenHeight;
        Width = screenW; Height = screenH;
        double newPageWidth = Math.Min(screenW - 160, 1400);
        double gridH = screenH - 46 - 32 - 54 - 60;
        if (Math.Abs(newPageWidth - pageWidth) > 0.5 || Math.Abs(gridH - pagesHost.Height) > 0.5) builtSignature = ""; // ekran değişti: yeniden kur
        pageWidth = newPageWidth;
        tileWidth = pageWidth / Cols;
        tileHeight = gridH / Rows;
        iconSize = Math.Clamp(Math.Min(tileWidth, tileHeight) * 0.58, 48, 96);
        pagesHost.Width = pageWidth;
        pagesHost.Height = gridH;
    }

    static string Signature()
    {
        var apps = SearchIndex.Apps;
        return apps.Count + "|" + string.Join("|", apps.Select(a => a.Id ?? a.Launch));
    }

    void Dismiss()
    {
        if (!IsVisible || closing) return;
        closing = true;
        var dur = TimeSpan.FromMilliseconds(170);
        var ease = new QuadraticEase { EasingMode = EasingMode.EaseIn };
        var fade = new DoubleAnimation(root.Opacity, 0, dur) { EasingFunction = ease };
        fade.Completed += (_, _) =>
        {
            if (!closing) return; // bu arada yeniden açıldı
            closing = false;
            Hide();
            root.BeginAnimation(OpacityProperty, null);
            root.Opacity = 0;
            search.Text = "";
        };
        root.BeginAnimation(OpacityProperty, fade);
        zoom.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, 1.06, dur) { EasingFunction = ease });
        zoom.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, 1.06, dur) { EasingFunction = ease });
    }

    /// <summary>
    /// Sayfaları gösterir. Arama boşsa tüm uygulamaların sayfaları (bir kez kurulur, liste değişmedikçe
    /// yeniden kullanılır), değilse sadece sonuçların sayfaları.
    /// </summary>
    void Build()
    {
        var q = search.Text.Trim();
        var all = SearchIndex.Apps;
        if (q.Length == 0)
        {
            string sig = Signature();
            if (sig != builtSignature || allGrids.Count == 0)
            {
                waiting.Clear();
                (allGrids, allPages) = MakePages(all.OrderBy(a => a.Name, NameOrder).ToList());
                builtSignature = sig;
            }
            ShowPages(allGrids, allPages);
            empty.Visibility = Visibility.Collapsed;
        }
        else
        {
            var list = all.Select(a => (a, s: SearchIndex.Match(q, a))).Where(x => x.s > 0)
                          .OrderByDescending(x => x.s).ThenBy(x => x.a.Name, NameOrder).Select(x => x.a).ToList();
            var (grids, pg) = MakePages(list);
            ShowPages(grids, pg);
            empty.Visibility = list.Count == 0 && all.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        LoadIcons();
    }

    void ShowPages(List<UIElement> grids, List<List<(SearchEntry Entry, Image Image)>> pg)
    {
        strip.Children.Clear();
        foreach (var g in grids) strip.Children.Add(g);
        pages = pg;
        page = 0;
        stripMove.BeginAnimation(TranslateTransform.XProperty, null);
        stripMove.X = 0;
        BuildDots();
    }

    (List<UIElement>, List<List<(SearchEntry Entry, Image Image)>>) MakePages(List<SearchEntry> list)
    {
        var grids = new List<UIElement>();
        var pg = new List<List<(SearchEntry Entry, Image Image)>>();
        for (int start = 0; start < list.Count; start += PerPage)
        {
            var grid = new UniformGrid { Columns = Cols, Rows = Rows, Width = pageWidth, Height = pagesHost.Height, VerticalAlignment = VerticalAlignment.Top };
            var images = new List<(SearchEntry Entry, Image Image)>();
            foreach (var entry in list.Skip(start).Take(PerPage))
            {
                var (tile, image) = Tile(entry);
                grid.Children.Add(tile);
                images.Add((entry, image));
            }
            grids.Add(grid);
            pg.Add(images);
        }
        return (grids, pg);
    }

    (Border Tile, Image Image) Tile(SearchEntry entry)
    {
        var image = new Image { Width = iconSize, Height = iconSize, HorizontalAlignment = HorizontalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        if (icons.TryGetValue(IconKey(entry), out var cached)) image.Source = cached;
        var label = new TextBlock
        {
            Text = entry.Name, FontSize = 12.5, FontWeight = FontWeights.Medium, TextTrimming = TextTrimming.CharacterEllipsis,
            TextAlignment = TextAlignment.Center, MaxWidth = tileWidth - 12, Margin = new Thickness(0, 7, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(image);
        stack.Children.Add(label);
        // Sadece simge + ad tıklanabilir; hücredeki boşluk "boşluğa tıklama" sayılır (Launchpad kapanır)
        var tile = new Border
        {
            Background = Brushes.Transparent, Child = stack, Tag = entry, Cursor = Cursors.Hand, ToolTip = entry.Name,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(6, 4, 6, 4),
        };
        tile.MouseLeftButtonDown += (_, e) => { tile.Opacity = 0.55; e.Handled = true; };
        tile.MouseLeave += (_, _) => tile.Opacity = 1;
        tile.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            bool pressed = tile.Opacity < 1;
            tile.Opacity = 1;
            if (pressed) Run(entry);
        };
        return (tile, image);
    }

    void Run(SearchEntry entry)
    {
        Launcher.Start(entry.Launch);
        Dismiss();
    }

    static string IconKey(SearchEntry e) => e.Id ?? e.Launch;

    /// <summary>
    /// Eksik simgeler arka planda (ayrı iş parçacığında) yüklenir: önce görünen sayfa, sonra diğerleri.
    /// Arayüz hiç beklemez; gelen simge yerine yumuşakça belirir. Bir kez yüklenen simge hafızada kalır.
    /// </summary>
    void LoadIcons()
    {
        int px = (int)Math.Ceiling(iconSize * Math.Max(1, VisualTreeHelper.GetDpi(this).DpiScaleX));
        var order = new List<SearchEntry>();
        var seen = new HashSet<string>();
        for (int k = 0; k < pages.Count; k++)
        {
            int p = (page + k) % pages.Count; // görünen sayfadan başla
            foreach (var (entry, image) in pages[p])
            {
                string key = IconKey(entry);
                if (image.Source != null) continue;
                if (icons.TryGetValue(key, out var ready)) { image.Source = ready; continue; }
                if (!waiting.TryGetValue(key, out var list)) waiting[key] = list = new();
                if (!list.Contains(image)) list.Add(image);
                if (seen.Add(key)) order.Add(entry);
            }
        }
        if (order.Count == 0) return;

        var previous = loader;
        loader = new Thread(() =>
        {
            previous?.Join(); // önceki yükleme bitsin (aynı simgeyi iki kez çıkarmasın)
            foreach (var entry in order)
            {
                string key = IconKey(entry);
                if (!icons.TryGetValue(key, out var src))
                {
                    try { src = IconLoader.ForApp(key, null, entry.Launch, IntPtr.Zero, px); }
                    catch (Exception ex) { App.Log(ex); }
                    icons[key] = src;
                }
                Dispatcher.BeginInvoke(() => Deliver(key, src), DispatcherPriority.Background);
            }
        }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Launchpad simgeleri" };
        loader.SetApartmentState(ApartmentState.STA); // kabuk simge fabrikası COM (STA) ister
        loader.Start();
    }

    void Deliver(string key, ImageSource? src)
    {
        if (!waiting.Remove(key, out var images) || src == null) return;
        foreach (var image in images)
        {
            image.Source = src;
            if (IsVisible && !prewarming)
                image.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
        }
    }

    void BuildDots()
    {
        dots.Children.Clear();
        if (pages.Count < 2) return;
        for (int i = 0; i < pages.Count; i++)
        {
            int target = i;
            var dot = new Ellipse { Width = 8, Height = 8, Margin = new Thickness(5, 6, 5, 6), Fill = i == page ? DotOn : DotOff, Cursor = Cursors.Hand };
            dot.MouseLeftButtonUp += (_, e) => { e.Handled = true; GoTo(target); };
            dots.Children.Add(dot);
        }
    }

    void GoTo(int p)
    {
        p = Math.Clamp(p, 0, Math.Max(0, pages.Count - 1));
        if (p == page) return;
        page = p;
        stripMove.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(-page * pageWidth, TimeSpan.FromMilliseconds(380)) { EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut } });
        for (int i = 0; i < dots.Children.Count; i++)
            ((Ellipse)dots.Children[i]).Fill = i == page ? DotOn : DotOff;
    }

    void OnWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        // Hassas dokunmatik yüzeylerde tek hareketle birden çok sayfa atlamasın
        if ((DateTime.UtcNow - lastWheel).TotalMilliseconds < 350) return;
        lastWheel = DateTime.UtcNow;
        GoTo(page + (e.Delta < 0 ? 1 : -1));
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                if (search.Text.Length > 0) search.Text = ""; else Dismiss();
                e.Handled = true; break;
            case Key.Enter:
                if (search.Text.Trim().Length > 0 && pages.Count > 0 && pages[0].Count > 0) Run(pages[0][0].Entry);
                e.Handled = true; break;
            case Key.Right or Key.PageDown when search.Text.Length == 0:
                GoTo(page + 1); e.Handled = true; break;
            case Key.Left or Key.PageUp when search.Text.Length == 0:
                GoTo(page - 1); e.Handled = true; break;
        }
    }

    static T? Find<T>(DependencyObject? d, Func<T, bool>? match = null) where T : DependencyObject
    {
        while (d != null)
        {
            if (d is T t && (match == null || match(t))) return t;
            d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return null;
    }

    static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }

    // ---------------------------------------------------------------- Dock simgesi
    /// <summary>
    /// Dock'taki Launchpad simgesi: açık renkli yuvarlak kare üstünde renkli 3×3 ızgara (vektör, her boyutta net).
    /// Diğer uygulama simgeleri gibi kenarlarda boşluk bırakır.
    /// </summary>
    public static ImageSource DockIcon()
    {
        var g = new DrawingGroup();
        // Görünmez çerçeve: DrawingImage'in boyutu içeriğe göre kırpılmasın (kenar boşluğu korunur)
        g.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 100, 100))));
        var bg = new LinearGradientBrush(Color.FromRgb(0xFB, 0xFB, 0xFD), Color.FromRgb(0xD6, 0xD7, 0xDE), 90);
        g.Children.Add(new GeometryDrawing(bg, new Pen(new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0)), 1),
            new RectangleGeometry(new Rect(9, 9, 82, 82), 19, 19)));
        Color[] colors =
        {
            Color.FromRgb(0xFF, 0x45, 0x3A), Color.FromRgb(0xFF, 0x9F, 0x0A), Color.FromRgb(0xFF, 0xD6, 0x0A),
            Color.FromRgb(0x30, 0xD1, 0x58), Color.FromRgb(0x40, 0xC8, 0xE0), Color.FromRgb(0x0A, 0x84, 0xFF),
            Color.FromRgb(0x5E, 0x5C, 0xE6), Color.FromRgb(0xBF, 0x5A, 0xF2), Color.FromRgb(0xFF, 0x37, 0x5F),
        };
        for (int r = 0; r < 3; r++)
            for (int c = 0; c < 3; c++)
                g.Children.Add(new GeometryDrawing(new SolidColorBrush(colors[r * 3 + c]), null,
                    new RectangleGeometry(new Rect(25 + c * 18, 25 + r * 18, 14, 14), 4, 4)));
        var img = new DrawingImage(g);
        img.Freeze();
        return img;
    }
}
