using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace MacStyle;

/// <summary>
/// Sol üstteki logo menüsü: büyük renkli simgeler, altta güç düğmeleri. Duvar kağıdı, widget ve MacStyle ayarları
/// ayrı menüler yerine aynı panelin içinde sayfa olarak açılır.
/// </summary>
internal sealed class MainMenuWindow : Window
{
    readonly StackPanel page = new();
    readonly ScrollViewer scroll;

    public MainMenuWindow()
    {
        Title = "MacStyle Menü";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Width = 424;
        SizeToContent = SizeToContent.Height;
        FontFamily = (FontFamily)Application.Current.Resources["UiFont"];
        FontSize = 13;
        UseLayoutRounding = true;
        SetResourceReference(ForegroundProperty, "PanelFg");

        scroll = new ScrollViewer { Content = page, Margin = new Thickness(16, 16, 10, 16), MaxHeight = SystemParameters.PrimaryScreenHeight * 0.74, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        var root = new Grid { Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)) };
        root.Children.Add(scroll);
        Content = root;
        PopupPanel.Attach(this, root, PopupPanel.Anchor.MenuBarLeft);
        PopupPanel.OnOpen(this, () => { });
        IsVisibleChanged += (_, _) => { if (!IsVisible) Home(); }; // bir sonraki açılış hep ana sayfadan
        Home();
    }

    /// <summary>Paneli kapatır, sonra işi yapar (açılan pencere panelin arkasında kalmasın).</summary>
    void Do(Action action)
    {
        PopupPanel.HideNow(this);
        Dispatcher.BeginInvoke(() => { try { action(); } catch (Exception ex) { App.Log(ex); } }, DispatcherPriority.Background);
    }

    void Show(params UIElement[] items)
    {
        page.Children.Clear();
        foreach (var i in items) page.Children.Add(i);
        scroll.ScrollToTop();
    }

    // ---------------------------------------------------------------- Ana sayfa
    void Home()
    {
        var bar = MenuBarWindow.Instance;
        var tiles = Tiles(4,
            Tile("gear", "Ayarlar", 0xFF9AA0AA, 0xFF5B616B, () => Do(() => MenuBarWindow.Open("ms-settings:"))),
            Tile("image", "Duvar Kağıdı", 0xFF5AC8FA, 0xFF0A6CFF, WallpaperPage),
            Tile("gauge", "Hızlandırma", 0xFF6EE07A, 0xFF1FA83C, () => Do(() => bar?.OpenSpeed())),
            Tile("desktop", "Masaüstü", 0xFF7C8CFF, 0xFF4338CA, () => Do(() => Native.SendWinKey('D'))),
            Tile("mission", "Mission Control", 0xFFC58BFF, 0xFF7C2BE8, () => Do(MissionControl.Toggle)),
            Tile("activity", "Görev Yöneticisi", 0xFF4ADEC8, 0xFF0B8C86, () => Do(() => MenuBarWindow.Open("taskmgr.exe"))),
            Tile("battery", "Pil ve Güç", 0xFFFFD35A, 0xFFF08A00, () => Do(() => MenuBarWindow.Open("ms-settings:batterysaver"))),
            Tile("widgets", "Widget'lar", 0xFFFF9BB8, 0xFFE8306E, WidgetPage),
            Tile("clipboard", "Pano", 0xFFFFC46B, 0xFFE0701A, () => Do(() => bar?.OpenClipboard())),
            Tile("moon", "Odak", 0xFF8E8BFF, 0xFF4B45D6, FocusPage),
            Tile("corners", "Sıcak Köşeler", 0xFF7FD6FF, 0xFF2C6BE0, CornersPage),
            Tile("\uE790", "MacStyle", 0xFFFF9A5A, 0xFFE8392B, SettingsPage));

        var power = new Border { Style = (Style)Application.Current.Resources["Tile"], CornerRadius = new CornerRadius(18), Padding = new Thickness(4, 12, 4, 10), Margin = new Thickness(0, 12, 6, 0) };
        power.Child = Tiles(5,
            Round("moon", "Uyku", 0xFF8E8BFF, 0xFF4B45D6, () => Do(MenuBarWindow.Sleep)),
            Round("lock", "Kilitle", 0xFF9AA0AA, 0xFF555B66, () => Do(() => Native.LockWorkStation())),
            Round("power", "Kapat", 0xFFFF7A6E, 0xFFE0262B, () => Do(() => MenuBarWindow.Confirm("Bilgisayarınızı şimdi kapatmak istiyor musunuz?",
                "Açık uygulamalar kapatılacak.", "Kapat", () => MenuBarWindow.Run("shutdown.exe", "/s /t 0")))),
            Round("restart", "Yeniden Başlat", 0xFFFFC04D, 0xFFF07F00, () => Do(() => MenuBarWindow.Confirm("Bilgisayarınızı şimdi yeniden başlatmak istiyor musunuz?",
                "Açık uygulamalar kapatılacak.", "Yeniden Başlat", () => MenuBarWindow.Run("shutdown.exe", "/r /t 0")))),
            Round("logout", "Oturumu Kapat", 0xFF5AC8FA, 0xFF0A6CFF, () => Do(() => MenuBarWindow.Confirm("Tüm uygulamalardan çıkıp oturumu kapatmak istiyor musunuz?",
                "", "Oturumu Kapat", () => MenuBarWindow.Run("shutdown.exe", "/l")))));

        var about = Link("laptop", Environment.MachineName, "Bu bilgisayar hakkında", () => Do(() => MenuBarWindow.Open("ms-settings:about")));
        about.Margin = new Thickness(0, 0, 6, 10);
        var island = SpeedWindow.Group(Toggle("Dinamik Ada", null, App.Config.DynamicIsland, SetIsland));
        island.Margin = new Thickness(0, 12, 6, 0);
        Show(about, tiles, island, power);
    }

    static void SetIsland(bool on)
    {
        App.Config.DynamicIsland = on; App.Config.Save();
        DynamicIsland.Refresh();
        MenuBarWindow.Instance?.FitCenter();
    }

    static UniformPanel Tiles(int columns, params UIElement[] items)
    {
        var g = new UniformPanel { Columns = columns, Margin = new Thickness(0, 0, 6, 0) };
        int rows = (items.Length + columns - 1) / columns;
        for (int n = 0; n < items.Length; n++)
        {
            g.Children.Add(items[n]);
            // Renkler kutunun yerine göre: sol üstten sağ alta maviden mora tek bir geçiş
            if (App.Config.MenuColors && items[n] is Button { Content: StackPanel sp } && sp.Children[0] is Border box)
                box.Background = Shade((n / columns + n % columns) / Math.Max(1.0, rows + columns - 2));
        }
        return g;
    }

    static LinearGradientBrush Shade(double t)
    {
        // gök mavisi → çivit → menekşe
        (double R, double G, double B)[] top = { (98, 190, 250), (124, 146, 255), (184, 138, 250) }, bottom = { (38, 122, 232), (76, 84, 222), (128, 74, 214) };
        Color Mix((double R, double G, double B)[] c)
        {
            int i = t < 0.5 ? 0 : 1; double k = (t - i * 0.5) * 2;
            return Color.FromRgb((byte)(c[i].R + (c[i + 1].R - c[i].R) * k), (byte)(c[i].G + (c[i + 1].G - c[i].G) * k), (byte)(c[i].B + (c[i + 1].B - c[i].B) * k));
        }
        return new(Mix(top), Mix(bottom), 90);
    }
    sealed class UniformPanel : System.Windows.Controls.Primitives.UniformGrid { }

    static Color Argb(uint c) => Color.FromArgb((byte)(c >> 24), (byte)(c >> 16), (byte)(c >> 8), (byte)c);
    static TextBlock Glyph(string g, double size) => new()
    {
        Text = g, FontFamily = (FontFamily)Application.Current.Resources["IconFont"], FontSize = size,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>MacStyle'ın kendi simgesi; adı yoksa simge yazı tipindeki karakter.</summary>
    static FrameworkElement Symbol(string name, double size) =>
        Icons.Has(name) ? new IconView { Kind = name, Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } : Glyph(name, size * 0.86);

    /// <summary>Simge kutusunun zemini: sade cam ya da (ayar açıksa) kendi rengi.</summary>
    static LinearGradientBrush Fill(uint top, uint bottom) => App.Config.MenuColors ? new(Argb(top), Argb(bottom), 90) : new(Argb(0x40FFFFFF), Argb(0x20FFFFFF), 90);

    static LinearGradientBrush Rim() => new(Color.FromArgb(0x90, 255, 255, 255), Color.FromArgb(0x10, 255, 255, 255), 90);

    /// <summary>Renkli daire içinde beyaz simge (güç düğmeleri, odak modları).</summary>
    internal static Border Circle(string icon, double size, uint top, uint bottom)
    {
        var i = Symbol(icon, size * 0.54);
        System.Windows.Documents.TextElement.SetForeground(i, Brushes.White);
        return new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Child = i, HorizontalAlignment = HorizontalAlignment.Center,
            Background = Fill(top, bottom), BorderThickness = new Thickness(1), BorderBrush = Rim(),
        };
    }

    static Button Plain(UIElement content, string name, Action click, Thickness padding)
    {
        var b = new Button { Style = (Style)Application.Current.Resources["PlainButton"], Content = content, Padding = padding };
        System.Windows.Automation.AutomationProperties.SetName(b, name);
        b.Click += (_, _) => { try { click(); } catch (Exception ex) { App.Log(ex); } };
        return b;
    }

    /// <summary>Büyük, renkli, macOS uygulama simgesi gibi kutu ve altında adı.</summary>
    static Button Tile(string glyph, string name, uint top, uint bottom, Action click)
    {
        var icon = Symbol(glyph, 32);
        System.Windows.Documents.TextElement.SetForeground(icon, Brushes.White);
        var box = new Border
        {
            Width = 58, Height = 58, CornerRadius = new CornerRadius(15), Child = icon, HorizontalAlignment = HorizontalAlignment.Center,
            Background = Fill(top, bottom),
            BorderThickness = new Thickness(1), BorderBrush = Rim(),
        };
        var sp = new StackPanel();
        sp.Children.Add(box);
        sp.Children.Add(new TextBlock { Text = name, FontSize = 11.5, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 7, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
        return Plain(sp, name, click, new Thickness(0, 9, 0, 8));
    }

    static Button Round(string icon, string name, uint top, uint bottom, Action click)
    {
        var box = Circle(icon, 44, top, bottom);
        var label = new TextBlock { Text = name, FontSize = 10.5, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 0), Height = 28 };
        var sp = new StackPanel();
        sp.Children.Add(box);
        sp.Children.Add(label);
        return Plain(sp, name, click, new Thickness(0, 4, 0, 0));
    }

    static Button Link(string glyph, string title, string? desc, Action click)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var icon = Symbol(glyph, 22); icon.Margin = new Thickness(2, 0, 12, 0);
        g.Children.Add(icon);
        var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        sp.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 13.5, TextTrimming = TextTrimming.CharacterEllipsis });
        if (desc != null) sp.Children.Add(SpeedWindow.Text(desc, 11.5, "PanelSub"));
        Grid.SetColumn(sp, 1); g.Children.Add(sp);
        var arrow = Glyph("\uE76C", 10); arrow.Opacity = 0.6; Grid.SetColumn(arrow, 2); g.Children.Add(arrow);
        return Plain(g, title, click, new Thickness(8, 6, 8, 6));
    }

    UIElement Header(string title, Action? back = null)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        var arrow = Glyph("\uE76B", 13); arrow.Margin = new Thickness(0, 1, 10, 0);
        sp.Children.Add(arrow);
        sp.Children.Add(new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeights.SemiBold });
        var b = Plain(sp, "Geri", back ?? Home, new Thickness(8, 5, 12, 6));
        b.HorizontalAlignment = HorizontalAlignment.Left;
        b.Margin = new Thickness(0, 0, 0, 10);
        return b;
    }

    // ---------------------------------------------------------------- Duvar kağıtları
    void WallpaperPage()
    {
        var grid = new UniformPanel { Columns = 2, Margin = new Thickness(0, 0, 6, 0) };
        string? current = Wallpapers.CurrentName;
        var c = App.Config;
        foreach (var (file, name) in Wallpapers.Available)
        {
            bool on = string.Equals(Path.GetFileName(file), current, StringComparison.OrdinalIgnoreCase);
            var pic = new Border { Height = 96, CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(on ? 3 : 1) };
            pic.SetResourceReference(Border.BackgroundProperty, "Subtle");
            pic.SetResourceReference(Border.BorderBrushProperty, on ? "PanelFg" : "TileEdge");
            _ = LoadThumb(pic, file);
            var sp = new StackPanel();
            sp.Children.Add(pic);
            sp.Children.Add(new TextBlock { Text = name, FontSize = 12, FontWeight = on ? FontWeights.Bold : FontWeights.Normal, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 5, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
            grid.Children.Add(Plain(sp, name, () => { if (c.DynamicWallpaper) DynamicWallpaper.Set(false); Wallpapers.Apply(file); WallpaperPage(); }, new Thickness(5)));
        }
        var own = SpeedWindow.Group(
            Toggle("Dinamik duvar kağıdı", "Kıyı Dalgası sabah, akşam ve gece kendiliğinden değişir.", c.DynamicWallpaper, on => { DynamicWallpaper.Set(on); WallpaperPage(); }),
            Link("image", "Kendi resmini seç…", "Bilgisayarındaki bir resmi arka plan yap", () => Do(Wallpapers.Browse)),
            Link("\uE771", "Windows arka plan ayarları…", null, () => Do(() => MenuBarWindow.Open("ms-settings:personalization-background"))));
        own.Margin = new Thickness(0, 10, 6, 0);
        double at = scroll.VerticalOffset;
        Show(Header("Duvar Kağıdı"), own, grid);
        own.Margin = new Thickness(0, 0, 6, 8);
        scroll.ScrollToVerticalOffset(at);
    }

    static readonly Dictionary<string, BitmapSource> thumbs = new();

    /// <summary>Küçük resim arka planda çözülür: sayfa beklemeden açılır.</summary>
    static async Task LoadThumb(Border target, string file)
    {
        try
        {
            if (!thumbs.TryGetValue(file, out var img))
                thumbs[file] = img = await Task.Run(() =>
                {
                    var b = new BitmapImage();
                    b.BeginInit(); b.UriSource = new Uri(file); b.DecodePixelWidth = 320; b.CacheOption = BitmapCacheOption.OnLoad; b.EndInit(); b.Freeze();
                    return (BitmapSource)b;
                });
            target.Background = new ImageBrush(img) { Stretch = Stretch.UniformToFill };
        }
        catch (Exception ex) { App.Log(ex); }
    }

    // ---------------------------------------------------------------- Widget'lar
    void WidgetPage()
    {
        (string Glyph, uint Top, uint Bottom) Look(string type) => type switch
        {
            "Clock" => ("clock", 0xFF6B7280, 0xFF1F2430), "Calendar" => ("calendar", 0xFFFF7A6E, 0xFFE0262B),
            "Battery" => ("battery", 0xFF6EE07A, 0xFF1FA83C), "Notes" => ("note", 0xFFFFDE6A, 0xFFF0A400),
            "Music" => ("music", 0xFFFF7FA8, 0xFFE8204E), "Weather" => ("sun", 0xFF6EC8FF, 0xFF1370E8),
            _ => ("chip", 0xFFA58BFF, 0xFF5A34D6),
        };
        Show(Header("Masaüstüne Widget Ekle"), Tiles(3, Widgets.Types.Select(t =>
        {
            var l = Look(t.Type);
            return (UIElement)Tile(l.Glyph, t.Name.Split(" (")[0], l.Top, l.Bottom, () => Do(() => Widgets.Add(t.Type)));
        }).ToArray()));
    }

    // ---------------------------------------------------------------- Odak ve sıcak köşeler
    void FocusPage()
    {
        var host = new StackPanel { Margin = new Thickness(0, 0, 6, 0) };
        MacStyle.Focus.Fill(host);
        Show(Header("Odak"), host);
    }

    void CornersPage()
    {
        var note = SpeedWindow.Caption("Fareyi ekranın köşesine götürünce seçtiğin iş yapılır.");
        note.Margin = new Thickness(6, 0, 6, 8); note.TextWrapping = TextWrapping.Wrap;
        Show(Header("Sıcak Köşeler"), note, SpeedWindow.Group(HotCorners.Corners.Select((name, i) => (UIElement)Link("corners", name, HotCorners.NameOf(HotCorners.Get(i)), () => CornerPage(i))).ToArray()));
    }

    void CornerPage(int corner)
    {
        Show(Header(HotCorners.Corners[corner] + " köşe", CornersPage), SpeedWindow.Group(HotCorners.Actions.Select(a =>
            (UIElement)Toggle(a.Name, null, HotCorners.Get(corner) == a.Key, _ => { HotCorners.Set(corner, a.Key); CornersPage(); })).ToArray()));
    }

    // ---------------------------------------------------------------- MacStyle ayarları
    static Grid Toggle(string title, string? desc, bool on, Action<bool> set) => SpeedWindow.Row(title, desc, SpeedWindow.Switch(title, on, set));

    static void Save(Action change) { change(); App.Config.Save(); }

    void SettingsPage()
    {
        var app = (App)Application.Current;
        var bar = MenuBarWindow.Instance;
        var c = App.Config;
        var look = SpeedWindow.Group(
            Toggle("Liquid Glass", "Paneller, menüler ve Dock cam gibi olur.", c.Translucent, on => { Save(() => c.Translucent = on); App.RefreshAppearance(); }),
            Toggle("Eski PC modu", "Daha az efekt, daha hızlı.", c.LowPower, App.SetLowPower),
            Toggle("Renkli simgeler", "Kapalıyken bu menünün kutuları sade cam olur.", c.MenuColors, on => Save(() => c.MenuColors = on)),
            Toggle("Dinamik Ada", "Şarkı, sayaç, indirme ve bildirimler üst ortada.", c.DynamicIsland, SetIsland),
            Toggle("Genie efekti", "Küçülen pencere bükülerek Dock'a akar.", c.Genie, on => { Save(() => c.Genie = on); DesktopMenu.Refresh(); }),
            Toggle("Hızlı Bakış", "Dosya seçiliyken Boşluk tuşu önizler.", c.QuickLook, on => { Save(() => c.QuickLook = on); AppSwitcher.Refresh(); }),
            Toggle("Pano geçmişi (Alt+V)", "Sadece bellekte durur, diske yazılmaz.", c.ClipboardHistory, on => { Save(() => c.ClipboardHistory = on); bar?.RefreshClipboard(); }),
            Toggle("Dock'ta pencere önizlemesi", null, c.WindowPreviews, on => Save(() => c.WindowPreviews = on)),
            Toggle("Program simgeleri menü çubuğunda", null, c.ShowTrayIcons, on => { Save(() => c.ShowTrayIcons = on); bar?.ResetTray(); }),
            Toggle("Program simgeleri tek renk", null, c.MonoTrayIcons, on => { Save(() => c.MonoTrayIcons = on); bar?.ResetTray(); }),
            Toggle("Mac tarzı bildirimler", null, c.MacNotifications, on => { Save(() => c.MacNotifications = on); if (on) MacNotifications.Start(); else { MacNotifications.Stop(); if (MacStyle.Focus.On) MacNotifications.Quiet(true); } }),
            Toggle("Win+Tab'da Mission Control", "Kapalıyken Windows'un kendi görünümü açılır.", c.MacWinTab, on => { Save(() => c.MacWinTab = on); AppSwitcher.Refresh(); }),
            Toggle("Mac tarzı Alt+Tab", null, c.MacAltTab, on => { Save(() => c.MacAltTab = on); AppSwitcher.Refresh(); }),
            Toggle("Mac tarzı sağ tık menüsü", null, c.MacDesktopMenu, on => { Save(() => c.MacDesktopMenu = on); DesktopMenu.Refresh(); }));
        var windows = SpeedWindow.Group(
            Toggle("Oturum açılınca başlat", null, App.AutoStart, on => App.AutoStart = on),
            Toggle("Windows görev çubuğunu gizle", null, c.HideWindowsTaskbar, app.SetTaskbarHidden),
            Toggle("Pencereleri ekrana yapıştır", null, SystemTweaks.SnapEnabled, on => { SystemTweaks.SnapEnabled = on; Save(() => c.SnapOff = !on); }),
            Toggle("Masaüstü simgelerini hizala", null, SystemTweaks.DesktopGrid, SystemTweaks.SetDesktopGrid));
        var more = new List<UIElement> { Link("\uE72E", "Kilit ekranı", null, LockPage) };
        if (Updater.Installed)
        {
            more.Add(Toggle("Otomatik güncelle", null, c.AutoUpdate, on => Save(() => c.AutoUpdate = on)));
            more.Add(Link("\uE895", Updater.Pending is { } p ? $"Güncellemeyi kur ({p.Version.ToString(3)})" : "Güncellemeleri denetle", null, () => Do(MenuBarWindow.UpdateNow)));
        }
        more.Add(Link("\uE8A5", "Ayar dosyasını aç", null, () => Do(() => MenuBarWindow.Open(Config.FilePath))));
        more.Add(Link("\uE7E8", "MacStyle'dan çık", $"Sürüm {Updater.Current.ToString(3)}{(Updater.Installed ? "" : " (geliştirme)")}", () => Do(app.Quit)));
        Show(Header("MacStyle Ayarları"), look, SpeedWindow.Caption("Windows"), windows, SpeedWindow.Caption("Diğer"), SpeedWindow.Group(more.ToArray()));
    }

    void LockPage()
    {
        var c = App.Config;
        var items = new List<UIElement> { Toggle("Mac tarzı kilit ekranı", "Kilit ekranı masaüstü arka planını gösterir.", LockScreenStyle.Enabled, SetLock) };
        if (LockScreenStyle.Enabled)
        {
            foreach (var (key, name) in new[] { ("sonoma", "Sonoma"), ("tahoe", "Tahoe (büyük, kalın)"), ("minimal", "Minimal (küçük saat)"), ("vertical", "Dikey (saat ve dakika alt alta)") })
                items.Add(Link(c.LockTheme == key ? "\uE73E" : "\uE823", name, null, () => { Save(() => c.LockTheme = key); LockScreenMod.WriteSettings(); LockPage(); }));
            items.Add(Toggle("Dakika değişince saat animasyonu", null, c.LockAnimate, on => { Save(() => c.LockAnimate = on); LockScreenMod.WriteSettings(); }));
        }
        Show(Header("Kilit Ekranı", SettingsPage), SpeedWindow.Group(items.ToArray()), SpeedWindow.Caption("Windhawk modları"), SpeedWindow.Group(
            Link("\uE8C8", "Mac kilit ekranı modu", "Windows 10 ve 11: kodu panoya kopyalar", () => Do(MenuBarWindow.CopyLockScreenMod)),
            Link("\uE72E", "Lock Screen Clock Styler", "Windows 11: \"Minimalist Sonoma\" teması", () => Do(() => MenuBarWindow.OpenWindhawk("lock-screen-clock-styler"))),
            Link("\uE8FD", "Explorer Translucent Menus", "Windows 11: saydam sağ tık menüleri", () => Do(() => MenuBarWindow.OpenWindhawk("explorer-translucent-menus"))),
            Link("\uE896", "Windhawk'ı indir…", null, () => Do(() => MenuBarWindow.Open("https://windhawk.net")))));
    }

    async void SetLock(bool on)
    {
        try
        {
            var error = on ? await LockScreenStyle.EnableAsync() : await LockScreenStyle.DisableAsync();
            if (error != null) { Do(() => MenuBarWindow.Notify(error)); return; }
            if (on) LockScreenMod.Preload(); // bir sonraki kilitte hazır olsun
            if (IsVisible) LockPage();
        }
        catch (Exception ex) { App.Log(ex); }
    }

    /// <summary>Geliştirme: README görselleri ve kontrol için sayfa açar.</summary>
    internal void ShowPage(string name) { if (name == "wallpapers") WallpaperPage(); else if (name == "widgets") WidgetPage(); else if (name == "settings") SettingsPage(); else if (name == "focus") FocusPage(); else if (name == "corners") CornersPage(); else Home(); }
}
