using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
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
    readonly DispatcherTimer poll = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
    readonly List<(NotificationItem Item, TextBlock Time)> shown = new();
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
        clear.Click += (_, _) => { NotificationFeed.Clear(); _ = ReloadAsync(); };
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

        root.Children.Add(content);
        Content = root;
        PopupPanel.Attach(this, root);

        poll.Tick += async (_, _) => await ReloadAsync();
        IsVisibleChanged += (_, e) => { if (!(bool)e.NewValue) poll.Stop(); };
        PopupPanel.OnOpen(this, async () =>
        {
            access = await NotificationFeed.EnsureAccessAsync();
            await ReloadAsync();
            if (access == NotificationFeed.Access.Allowed && IsVisible) poll.Start();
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
                list.Children.Clear();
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

            var items = await NotificationFeed.ReadAsync();
            // Liste değişmediyse sadece "5 dk önce" yazılarını tazele
            if (items.Select(i => i.Id).SequenceEqual(shown.Select(s => s.Item.Id)))
            {
                foreach (var (item, time) in shown) time.Text = Ago(item.Time);
                return;
            }
            list.Children.Clear();
            shown.Clear();
            foreach (var item in items.Take(40)) list.Children.Add(Card(item));
            clear.Visibility = items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            status.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            status.Text = "Bildirim yok";
        }
        catch (Exception ex) { App.Log(ex); }
        finally { reading = false; }
    }

    Border Card(NotificationItem item)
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

        // Üzerine gelince sol üstte kapatma düğmesi
        var close = new Border
        {
            Width = 20, Height = 20, CornerRadius = new CornerRadius(10), HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(-16, -14, 0, 0), Visibility = Visibility.Hidden,
            Cursor = Cursors.Hand, ToolTip = "Kapat",
            Child = new TextBlock { Text = "", FontFamily = (FontFamily)Application.Current.Resources["IconFont"], FontSize = 8,
                                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        close.SetResourceReference(Border.BackgroundProperty, "PanelSolid");
        close.SetResourceReference(Border.BorderBrushProperty, "TileEdge");
        close.BorderThickness = new Thickness(1);
        Grid.SetColumnSpan(close, 2);
        grid.Children.Add(close);

        var card = new Border { Child = grid, Margin = new Thickness(0, 0, 0, 8), Padding = new Thickness(12, 10, 12, 10), CornerRadius = new CornerRadius(18), Cursor = Cursors.Hand };
        card.SetResourceReference(StyleProperty, "Tile");
        card.Padding = new Thickness(12, 10, 12, 10);
        card.CornerRadius = new CornerRadius(18);
        card.MouseEnter += (_, _) => close.Visibility = Visibility.Visible;
        card.MouseLeave += (_, _) => close.Visibility = Visibility.Hidden;
        close.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            NotificationFeed.Remove(item.Id);
            _ = ReloadAsync();
        };
        // Karta tıklayınca uygulamayı aç (macOS gibi bildirim de kalkar)
        card.MouseLeftButtonUp += (_, e) =>
        {
            if (e.Handled) return;
            if (item.Aumid != null) Launcher.Start(@"shell:AppsFolder\" + item.Aumid);
            NotificationFeed.Remove(item.Id);
            Close();
        };
        shown.Add((item, time));
        return card;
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
