using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace MacStyle;

/// <summary>
/// macOS tarzı bildirim balonu: sağ üstte, menü çubuğunun altında kayarak gelir, 5 sn sonra kayıp gider
/// (fare üstündeyken bekler). Tıklayınca uygulama açılır; ✕ ile kapanır (bildirim Bildirim Merkezi'nde kalır).
/// Odak almaz, yazdığınız yeri bölmez.
/// </summary>
internal sealed class NotificationBanner : Window
{
    const double W = 356, Gap = 10, Margin = 12, Radius = 18;
    static readonly List<NotificationBanner> open = new();

    readonly NotificationItem item;
    readonly Border surface = new() { CornerRadius = new CornerRadius(Radius) };
    readonly Grid root = new();
    readonly TranslateTransform slide = new(W + 40, 0);
    readonly DispatcherTimer life = new() { Interval = TimeSpan.FromSeconds(5) };
    readonly Border close;
    Backdrop? backdrop;
    bool leaving;
    // Arkadaki pencere değişince (ör. o sırada bir uygulama açıldı) cam yeniden çekilir: hemen ve uygulama
    // çizimini bitirsin diye biraz sonra. Ekran kopyası katmanlı pencereleri (balonun kendisini) içermez.
    readonly DispatcherTimer glassRefresh = new() { Interval = TimeSpan.FromMilliseconds(120) };
    int glassStep;

    public static void Show(NotificationItem n)
    {
        if (Showcase.Active) return;
        var b = new NotificationBanner(n);
        open.Insert(0, b);
        while (open.Count > 3) open[^1].Dismiss(); // en fazla 3 balon
        b.Show();
        Layout();
    }

    public static void DismissAll()
    {
        foreach (var b in open.ToList()) b.Dismiss();
    }

    /// <summary>Balonları yukarıdan aşağı dizer (yenisi en üstte, eskiler yumuşakça aşağı kayar).</summary>
    static void Layout()
    {
        // Pencerenin çevresinde gölge/✕ için 8 px saydam boşluk var
        double top = MenuBarWindow.BarHeight;
        foreach (var b in open)
        {
            if (b.leaving) continue;
            if (!b.IsLoaded || Math.Abs(b.Top - top) < 0.5) b.Top = top;
            else b.BeginAnimation(TopProperty, new DoubleAnimation(top, TimeSpan.FromMilliseconds(260)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            top += (b.ActualHeight > 0 ? b.ActualHeight : 100) - 16 + Gap;
        }
    }

    NotificationBanner(NotificationItem n)
    {
        item = n;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Width = W;
        SizeToContent = SizeToContent.Height;
        Left = SystemParameters.PrimaryScreenWidth - W - Margin;
        Top = MenuBarWindow.BarHeight;
        FontFamily = (FontFamily)Application.Current.Resources["UiFont"];
        SetResourceReference(ForegroundProperty, "PanelFg");
        UseLayoutRounding = true;

        var rim = new Border
        {
            CornerRadius = new CornerRadius(Radius), BorderThickness = new Thickness(1.2), Opacity = 0.7, IsHitTestVisible = false,
            BorderBrush = (Brush)Application.Current.Resources["GlassEdge"],
        };

        // İçerik: simge | uygulama adı + zaman / başlık / metin
        var grid = new Grid { Margin = new Thickness(14, 12, 14, 12) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(42) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var icon = new Border
        {
            Width = 34, Height = 34, CornerRadius = new CornerRadius(8), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0),
            Child = n.Icon != null ? new Image { Source = n.Icon, Stretch = Stretch.Uniform } : null,
        };
        grid.Children.Add(icon);
        var text = new StackPanel { Margin = new Thickness(6, 0, 0, 0) };
        Grid.SetColumn(text, 1);
        var head = new Grid();
        var app = Text(n.App, 12, FontWeights.SemiBold, "PanelSub");
        var time = Text("şimdi", 11.5, FontWeights.Normal, "PanelSub");
        time.HorizontalAlignment = HorizontalAlignment.Right;
        app.Margin = new Thickness(0, 0, 44, 0);
        head.Children.Add(app); head.Children.Add(time);
        text.Children.Add(head);
        if (n.Title.Length > 0 && n.Title != n.App) text.Children.Add(Text(n.Title, 13.5, FontWeights.SemiBold, "PanelFg", 1));
        if (n.Body.Length > 0) text.Children.Add(Text(n.Body, 13, FontWeights.Normal, "PanelFg", 3));
        grid.Children.Add(text);

        // macOS gibi: fare üstündeyken sol üst köşede ✕
        var x = new TextBlock { Text = "", FontFamily = (FontFamily)Application.Current.Resources["IconFont"], FontSize = 9,
                                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        x.SetResourceReference(TextBlock.ForegroundProperty, "PanelFg");
        close = new Border
        {
            Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Child = x, Opacity = 0, Cursor = Cursors.Hand,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(-6, -6, 0, 0),
        };
        close.SetResourceReference(Border.BackgroundProperty, "Subtle");

        var card = new Grid { Margin = new Thickness(8) }; // ✕ taşabilsin diye çevrede boşluk
        card.Children.Add(surface);
        card.Children.Add(rim);
        card.Children.Add(grid);
        card.Children.Add(close);
        card.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 3, Opacity = 0.28, Direction = 270 };
        root.Children.Add(card);
        root.RenderTransform = slide;
        root.Opacity = 0;
        Content = root;
        Width = W + 16;
        Left = SystemParameters.PrimaryScreenWidth - Width - Margin + 8;
        Backdrop.Bind(this, surface, () => backdrop);

        MouseEnter += (_, _) => { life.Stop(); Fade(close, 1); };
        MouseLeave += (_, _) => { if (!leaving) { life.Interval = TimeSpan.FromSeconds(3); life.Start(); } Fade(close, 0); };
        close.MouseLeftButtonUp += (_, e) => { e.Handled = true; Dismiss(); };
        MouseLeftButtonUp += (_, e) =>
        {
            if (e.Handled || leaving) return;
            if (item.Aumid != null) Launcher.Start(@"shell:AppsFolder\" + item.Aumid);
            NotificationFeed.Remove(item.Id);
            Dismiss();
        };
        life.Tick += (_, _) => Dismiss();
        glassRefresh.Tick += (_, _) =>
        {
            if (++glassStep >= 3) glassRefresh.Stop(); else glassRefresh.Interval = TimeSpan.FromMilliseconds(glassStep == 1 ? 400 : 900);
            if (!leaving) CaptureGlass();
        };
        Action<IntPtr> onForeground = _ => RefreshGlassSoon();
        App.Foreground.Changed += onForeground;
        Closed += (_, _) => { App.Foreground.Changed -= onForeground; glassRefresh.Stop(); };

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            ShellWindow.Prepare(hwnd, rounded: false, noActivate: true);
        };
        Loaded += (_, _) =>
        {
            CaptureGlass();
            RefreshGlassSoon(); // bildirim bir uygulama açılırken geldiyse açılan pencere birazdan çizilir
            var d = TimeSpan.FromMilliseconds(420);
            slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, d) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            root.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(220)));
            life.Start();
        };
    }

    /// <summary>Arkadaki ekranı (balon daha görünmezken) kopyalar: cam arkadaki pencerenin renklerini alır.</summary>
    void CaptureGlass()
    {
        double s = ShellWindow.Scale(this);
        bool on = App.UseTranslucency;
        if (on)
        {
            // Balon ekrandayken yeniden çekilirse kopyada kendisi olmasın (yoksa cam kendi üstüne binip parlıyor)
            var hwnd = new WindowInteropHelper(this).Handle;
            bool exclude = hwnd != IntPtr.Zero && root.Opacity > 0.01;
            if (exclude && !SetWindowDisplayAffinity(hwnd, 0x11 /*WDA_EXCLUDEFROMCAPTURE*/)) return; // eski Windows: tazeleme yok
            if (exclude) DwmFlush();
            try
            {
                int m = (int)(30 * s);
                backdrop = Backdrop.Capture((int)(Left * s) - m, (int)(Top * s) - m, (int)(ActualWidth * s) + 2 * m, (int)(Math.Max(ActualHeight, 120) * s) + 2 * m);
            }
            finally { if (exclude) SetWindowDisplayAffinity(hwnd, 0); }
        }
        GlassPalette.Apply(this, backdrop?.IsDark ?? true, on && backdrop != null);
        if (on && backdrop != null) surface.Background = backdrop.BrushFor(surface);
        else surface.SetResourceReference(Border.BackgroundProperty, "PanelTint");
    }

    void RefreshGlassSoon()
    {
        if (!App.UseTranslucency || leaving) return;
        glassStep = 0;
        glassRefresh.Stop();
        glassRefresh.Interval = TimeSpan.FromMilliseconds(120);
        glassRefresh.Start();
    }

    void Dismiss()
    {
        if (leaving) return;
        leaving = true;
        life.Stop();
        open.Remove(this);
        Layout();
        var d = TimeSpan.FromMilliseconds(260);
        var a = new DoubleAnimation(W + 40, d) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
        a.Completed += (_, _) => Close();
        slide.BeginAnimation(TranslateTransform.XProperty, a);
        root.BeginAnimation(OpacityProperty, new DoubleAnimation(0, d));
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")] static extern int DwmFlush();

    static void Fade(UIElement e, double to) => e.BeginAnimation(OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(140)));

    static TextBlock Text(string s, double size, FontWeight weight, string fg, int maxLines = 1)
    {
        var t = new TextBlock { Text = s, FontSize = size, FontWeight = weight, TextTrimming = TextTrimming.CharacterEllipsis };
        if (maxLines > 1) { t.TextWrapping = TextWrapping.Wrap; t.MaxHeight = size * 1.36 * maxLines; }
        t.SetResourceReference(TextBlock.ForegroundProperty, fg);
        return t;
    }
}
