using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace MacStyle;

/// <summary>
/// macOS Bildirim Merkezi: saate tıklayınca sağda açılır. Üstte Windows bildirimleri (kartlar), altta widget'lar
/// (takvim, hava durumu, sistem). Bildirim listesi sadece panel açıkken 2 sn'de bir okunur; kapalıyken iş yapmaz.
/// </summary>
internal sealed class NotificationCenterWindow : Window
{
    const double PanelWidth = 360, Gap = 10;
    static readonly CultureInfo Tr = new("tr-TR");

    readonly Grid root = new();
    readonly StackPanel list = new();
    readonly ScrollViewer scroller;
    readonly TextBlock status;
    readonly Button permission, clear;
    /// <summary>Ekrandaki kartlar (bildirim kimliğine göre). Liste baştan kurulmaz; sadece değişenler eklenip çıkarılır.</summary>
    readonly Dictionary<uint, Shown> shown = new();
    sealed class Shown
    {
        public required NotificationItem Item;
        public required FrameworkElement Wrapper;
        public required TextBlock Time;
        public bool Leaving;
    }
    readonly List<FrameworkElement> widgets = new();
    static readonly IEasingFunction EaseOut = new QuinticEase { EasingMode = EasingMode.EaseOut };
    static readonly IEasingFunction EaseInOut = new CubicEase { EasingMode = EasingMode.EaseInOut };
    const double CardWidth = PanelWidth - 2 * Gap;
    NotificationFeed.Access access = NotificationFeed.Access.Denied;
    bool reading;

    public NotificationCenterWindow()
    {
        Title = "Bildirim Merkezi";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Width = PanelWidth;
        SizeToContent = SizeToContent.Height;
        MaxHeight = SystemParameters.PrimaryScreenHeight - MenuBarWindow.BarHeight - 20;
        FontFamily = (FontFamily)Application.Current.Resources["UiFont"];
        FontSize = 13;
        SetResourceReference(ForegroundProperty, "PanelFg");
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

        var content = new StackPanel { Margin = new Thickness(Gap) };

        // Başlık: "Bildirimler" + Temizle
        var header = new Grid { Margin = new Thickness(6, 2, 2, 8) };
        header.Children.Add(new TextBlock { Text = "Bildirimler", FontSize = 15, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center });
        clear = SmallButton("Temizle");
        clear.HorizontalAlignment = HorizontalAlignment.Right;
        clear.Visibility = Visibility.Collapsed;
        clear.Click += (_, _) => ClearAll();
        header.Children.Add(clear);
        content.Children.Add(header);

        status = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, 0, 6, 10), TextAlignment = TextAlignment.Center };
        status.SetResourceReference(TextBlock.ForegroundProperty, "PanelSub");
        content.Children.Add(status);
        permission = SmallButton("Bildirim erişimine izin ver…");
        permission.HorizontalAlignment = HorizontalAlignment.Center;
        permission.Margin = new Thickness(0, -4, 0, 10);
        permission.Visibility = Visibility.Collapsed;
        permission.Click += (_, _) => { Launcher.Start("ms-settings:privacy-notifications"); Close(); };
        content.Children.Add(permission);

        // Bildirimler kaydırılabilir; widget'lara her zaman yer kalsın
        scroller = new ScrollViewer
        {
            Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            MaxHeight = Math.Max(140, SystemParameters.PrimaryScreenHeight - MenuBarWindow.BarHeight - 480),
            Focusable = false,
        };
        content.Children.Add(scroller);

        // Widget'lar
        var calendar = WidgetTile("Calendar", double.NaN);
        calendar.Margin = new Thickness(0, 4, 0, Gap);
        calendar.Cursor = Cursors.Hand;
        calendar.ToolTip = "Takvimi aç";
        calendar.MouseLeftButtonUp += (_, _) => MenuBarWindow.Instance?.OpenCalendar();
        content.Children.Add(calendar);
        widgets.Add(calendar);
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Gap) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        var weather = WidgetTile("Weather", double.NaN);
        var system = WidgetTile("System", double.NaN);
        Grid.SetColumn(system, 2);
        row.Children.Add(weather);
        row.Children.Add(system);
        content.Children.Add(row);
        widgets.Add(row);

        root.Children.Add(content);
        Content = root;
        PopupPanel.Attach(this, root);

        // Açıkken bildirim gelir/silinirse liste tazelenir (Windows'un bildirim sayacı dinlenir; yoklama yok)
        Action onChange = () => { if (IsVisible && access == NotificationFeed.Access.Allowed) _ = ReloadAsync(); };
        NotificationFeed.Changed += onChange;
        Closed += (_, _) => NotificationFeed.Changed -= onChange;
        PopupPanel.OnOpen(this, async () =>
        {
            // macOS gibi: kartlar ve widget'lar sağdan sırayla kayarak gelir
            int i = 0;
            foreach (var s in shown.Values.Where(s => !s.Leaving)) SlideIn(s.Wrapper, i++ * 35);
            foreach (var w in widgets) SlideIn(w, i++ * 35);
            access = await NotificationFeed.EnsureAccessAsync();
            await ReloadAsync();
        });
    }

    static Button SmallButton(string text)
    {
        var b = new Button { Content = new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold }, Padding = new Thickness(10, 4, 10, 4) };
        b.SetResourceReference(StyleProperty, "PlainButton");
        return b;
    }

    static Border WidgetTile(string type, double width)
    {
        var view = new WidgetView(new WidgetConfig { Type = type }, live: true);
        var tile = new Border { Height = 166, Width = width, Padding = new Thickness(0), CornerRadius = new CornerRadius(22), Child = view };
        tile.SetResourceReference(StyleProperty, "Tile");
        var items = view.MenuItems().ToList();
        if (items.Count > 0)
        {
            var menu = new ContextMenu();
            foreach (var i in items) menu.Items.Add(i);
            tile.ContextMenu = menu;
        }
        return tile;
    }

    async Task ReloadAsync()
    {
        if (reading) return;
        reading = true;
        try
        {
            if (access != NotificationFeed.Access.Allowed)
            {
                foreach (var sh in shown.Values) list.Children.Remove(sh.Wrapper);
                shown.Clear();
                clear.Visibility = Visibility.Collapsed;
                status.Visibility = Visibility.Visible;
                status.Text = access == NotificationFeed.Access.Denied
                    ? "MacStyle'ın bildirimlerinizi görmesine izin verilmemiş."
                    : "Bu Windows sürümü bildirimlerin okunmasına izin vermiyor.";
                permission.Visibility = access == NotificationFeed.Access.Denied ? Visibility.Visible : Visibility.Collapsed;
                return;
            }
            permission.Visibility = Visibility.Collapsed;

            var items = (await NotificationFeed.ReadAsync()).Take(40).ToList();
            var ids = items.Select(x => x.Id).ToHashSet();
            // Gidenler: kayarak çıkar
            foreach (var sh in shown.Values.ToList())
                if (!ids.Contains(sh.Item.Id) && !sh.Leaving) Remove(sh, 0);
            // Gelenler: en yenisi en üstte, kayarak girer
            int index = 0;
            foreach (var item in items)
            {
                if (shown.TryGetValue(item.Id, out var existing))
                {
                    existing.Time.Text = Ago(item.Time); // "5 dk önce" yazısı tazelenir
                    index = list.Children.IndexOf(existing.Wrapper) + 1;
                    continue;
                }
                var added = Card(item);
                shown[item.Id] = added;
                list.Children.Insert(Math.Min(index, list.Children.Count), added.Wrapper);
                index++;
                AnimateIn(added.Wrapper);
            }
            UpdateEmpty();
        }
        catch (Exception ex) { App.Log(ex); }
        finally { reading = false; }
    }

    void UpdateEmpty()
    {
        bool any = shown.Values.Any(x => !x.Leaving);
        clear.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        status.Text = "Bildirim yok";
        var target = any ? Visibility.Collapsed : Visibility.Visible;
        if (status.Visibility == target) return;
        status.Visibility = target;
        if (target == Visibility.Visible)
            status.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(250)) { BeginTime = TimeSpan.FromMilliseconds(150) });
    }

    // ---------------------------------------------------------------- Animasyonlar
    // Cam arka plan animasyon boyunca her karede yeniden hesaplanmaz (takılmanın sebebi buydu);
    // son boyuta göre bir kez hazırlanır, bitince bir kez tazelenir.

    void AnimateHeight(FrameworkElement el, double from, double to, int ms, int delay, Action? done = null)
    {
        Backdrop.Suspend(this);
        Backdrop.PrepareResize(this, to - from);
        el.ClipToBounds = true;
        var a = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms))
        {
            EasingFunction = EaseInOut, FillBehavior = FillBehavior.HoldEnd, BeginTime = TimeSpan.FromMilliseconds(delay),
        };
        a.Completed += (_, _) =>
        {
            el.BeginAnimation(HeightProperty, null);
            el.Height = double.NaN;
            el.ClipToBounds = false;
            Backdrop.Resume(this);
            done?.Invoke();
        };
        el.Height = from; // gecikme süresince eski boyda kalsın
        el.BeginAnimation(HeightProperty, a);
    }

    static double NaturalHeight(FrameworkElement el)
    {
        el.Measure(new Size(CardWidth, double.PositiveInfinity));
        return el.DesiredSize.Height;
    }

    static TranslateTransform Move(FrameworkElement el)
    {
        if (el.RenderTransform is TranslateTransform t && !t.IsFrozen) return t;
        t = new TranslateTransform();
        el.RenderTransform = t;
        return t;
    }

    /// <summary>Yeni bildirim: yer açılır, kart sağdan kayıp belirir.</summary>
    void AnimateIn(FrameworkElement wrapper)
    {
        if (!IsVisible) return; // panel kapalıyken eklenen: açılışta zaten kayarak gelir
        double h = NaturalHeight(wrapper);
        wrapper.Opacity = 0;
        AnimateHeight(wrapper, 0, h, 260, 0);
        var move = Move(wrapper);
        move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(48, 0, TimeSpan.FromMilliseconds(420)) { EasingFunction = EaseOut, BeginTime = TimeSpan.FromMilliseconds(60) });
        wrapper.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)) { BeginTime = TimeSpan.FromMilliseconds(60) });
    }

    /// <summary>Panel açılırken: sağdan kısa bir kayma ve belirme (yükseklik değişmez, cam hesaplanmaz).</summary>
    static void SlideIn(FrameworkElement el, int delay)
    {
        var move = Move(el);
        var d = TimeSpan.FromMilliseconds(delay);
        el.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(280)) { BeginTime = d, FillBehavior = FillBehavior.Stop });
        el.Opacity = 1;
        move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(36, 0, TimeSpan.FromMilliseconds(460)) { EasingFunction = EaseOut, BeginTime = d });
    }

    /// <summary>Kart kapanır: sağa kayıp solar, sonra yeri yumuşakça kapanır.</summary>
    void Remove(Shown sh, int delay)
    {
        if (sh.Leaving) return;
        sh.Leaving = true;
        var w = sh.Wrapper;
        w.IsHitTestVisible = false;
        if (!IsVisible)
        {
            list.Children.Remove(w);
            shown.Remove(sh.Item.Id);
            return;
        }
        var d = TimeSpan.FromMilliseconds(delay);
        var slide = new DoubleAnimation(0, CardWidth * 0.6, TimeSpan.FromMilliseconds(230))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }, BeginTime = d,
        };
        Move(w).BeginAnimation(TranslateTransform.XProperty, slide);
        w.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(200)) { BeginTime = d });
        AnimateHeight(w, w.ActualHeight, 0, 220, delay + 170, () =>
        {
            list.Children.Remove(w);
            if (shown.TryGetValue(sh.Item.Id, out var cur) && cur == sh) shown.Remove(sh.Item.Id);
        });
        UpdateEmpty();
    }

    /// <summary>Temizle: kartlar yukarıdan aşağı sırayla kayarak çıkar.</summary>
    void ClearAll()
    {
        int i = 0;
        foreach (var w in list.Children.OfType<FrameworkElement>().ToList())
            if (shown.Values.FirstOrDefault(x => x.Wrapper == w) is { Leaving: false } sh) Remove(sh, i++ * 45);
        NotificationFeed.Clear();
    }

    Shown Card(NotificationItem item)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());

        var iconHost = new Grid { Width = 30, Height = 30, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2, 0, 0) };
        if (item.Icon != null)
        {
            var img = new Image { Source = item.Icon };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            iconHost.Children.Add(img);
        }
        else
        {
            var bg = new Border { CornerRadius = new CornerRadius(8) };
            bg.SetResourceReference(Border.BackgroundProperty, "Subtle");
            iconHost.Children.Add(bg);
            iconHost.Children.Add(new TextBlock
            {
                Text = "", FontFamily = (FontFamily)Application.Current.Resources["IconFont"], FontSize = 14,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            });
        }
        grid.Children.Add(iconHost);

        var text = new StackPanel();
        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition());
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.Children.Add(new TextBlock { Text = item.Title, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        var time = new TextBlock { Text = Ago(item.Time), FontSize = 11.5, Margin = new Thickness(8, 1, 0, 0) };
        time.SetResourceReference(TextBlock.ForegroundProperty, "PanelSub");
        Grid.SetColumn(time, 1);
        top.Children.Add(time);
        text.Children.Add(top);
        if (item.Body.Length > 0)
            text.Children.Add(new TextBlock
            {
                Text = item.Body, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis,
                MaxHeight = 52, Margin = new Thickness(0, 1, 0, 0),
            });
        if (item.App.Length > 0 && item.App != item.Title)
        {
            var app = new TextBlock { Text = item.App, FontSize = 11, Margin = new Thickness(0, 3, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
            app.SetResourceReference(TextBlock.ForegroundProperty, "PanelSub");
            text.Children.Add(app);
        }
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        // Üzerine gelince sol üstte kapatma düğmesi (yumuşakça belirir)
        var close = new Border
        {
            Width = 20, Height = 20, CornerRadius = new CornerRadius(10), HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(-16, -14, 0, 0), Opacity = 0, IsHitTestVisible = false,
            Cursor = Cursors.Hand, ToolTip = "Kapat",
            Child = new TextBlock { Text = "", FontFamily = (FontFamily)Application.Current.Resources["IconFont"], FontSize = 8,
                                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        close.SetResourceReference(Border.BackgroundProperty, "PanelSolid");
        close.SetResourceReference(Border.BorderBrushProperty, "TileEdge");
        close.BorderThickness = new Thickness(1);
        Grid.SetColumnSpan(close, 2);
        grid.Children.Add(close);

        var card = new Border { Child = grid, Padding = new Thickness(12, 10, 12, 10), CornerRadius = new CornerRadius(18), Cursor = Cursors.Hand };
        card.SetResourceReference(StyleProperty, "Tile");
        card.Padding = new Thickness(12, 10, 12, 10);
        card.CornerRadius = new CornerRadius(18);
        // Kartın altındaki boşluk sarmalayıcıda: kart kapanırken boşluk da birlikte toplanır
        var wrapper = new Grid { Children = { card } };
        card.Margin = new Thickness(0, 0, 0, 8);
        var sh = new Shown { Item = item, Wrapper = wrapper, Time = time };

        void Fade(double to)
        {
            close.IsHitTestVisible = to > 0;
            close.BeginAnimation(OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(to > 0 ? 140 : 200)));
        }
        card.MouseEnter += (_, _) => Fade(1);
        card.MouseLeave += (_, _) => Fade(0);
        // Hafif basma tepkisi
        var scale = new ScaleTransform(1, 1);
        card.RenderTransform = scale;
        card.RenderTransformOrigin = new Point(0.5, 0.5);
        void Press(double to)
        {
            var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(110)) { EasingFunction = EaseOut };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, a);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, a);
        }
        card.PreviewMouseLeftButtonDown += (_, _) => Press(0.98);
        card.MouseLeave += (_, _) => Press(1);
        close.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            Remove(sh, 0);                      // önce ekranda kaldır (anında tepki)
            NotificationFeed.Remove(item.Id);   // sonra Windows'tan
        };
        // Karta tıklayınca uygulamayı aç (macOS gibi bildirim de kalkar)
        card.MouseLeftButtonUp += (_, e) =>
        {
            Press(1);
            if (e.Handled) return;
            if (item.Aumid != null) Launcher.Start(@"shell:AppsFolder\" + item.Aumid);
            NotificationFeed.Remove(item.Id);
            Close();
        };
        return sh;
    }

    static string Ago(DateTimeOffset t)
    {
        var local = t.LocalDateTime;
        var d = DateTime.Now - local;
        if (d.TotalMinutes < 1) return "şimdi";
        if (d.TotalMinutes < 60) return $"{(int)d.TotalMinutes} dk önce";
        if (local.Date == DateTime.Today) return local.ToString("HH:mm", Tr);
        if (local.Date == DateTime.Today.AddDays(-1)) return "Dün " + local.ToString("HH:mm", Tr);
        return local.ToString("d MMM HH:mm", Tr);
    }
}
