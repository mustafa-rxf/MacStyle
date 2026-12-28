using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace MacStyle;

/// <summary>Dock simgesinin üstünde açılan cam panel: başlık, düğmeler ve dosya ızgarası (İndirilenler, Çöp Kutusu).</summary>
internal abstract class DockStackWindow : Window
{
    protected const int Columns = 4, MaxItems = 12;
    const double TileWidth = 86, IconSize = 52;

    readonly Grid root = new();
    readonly UniformGrid grid = new() { Columns = Columns };
    readonly StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
    readonly TextBlock empty, note;

    protected DockStackWindow(string title, string emptyText)
    {
        Title = title;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Width = Columns * TileWidth + 28;
        SizeToContent = SizeToContent.Height;
        FontFamily = (FontFamily)Application.Current.Resources["UiFont"];
        FontSize = 13;
        SetResourceReference(ForegroundProperty, "PanelFg");
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

        var content = new StackPanel { Margin = new Thickness(14, 12, 14, 12) };
        var header = new Grid { Margin = new Thickness(4, 0, 0, 8) };
        header.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center });
        header.Children.Add(buttons);
        content.Children.Add(header);
        content.Children.Add(grid);
        content.Children.Add(empty = Sub(emptyText, new Thickness(0, 14, 0, 16)));
        content.Children.Add(note = Sub("", new Thickness(0, 6, 0, 0)));

        root.Children.Add(content);
        Content = root;
        PopupPanel.Attach(this, root, PopupPanel.Anchor.AboveDock);
        PopupPanel.OnOpen(this, Reload);
        IsVisibleChanged += (_, e) =>
        {
            DockWindow.Instance?.Hold((bool)e.NewValue); // panel açıkken Dock gizlenmesin
            if (!(bool)e.NewValue) JustClosed();
        };
        Closing += (_, _) => JustClosed(); // kapanma animasyonu başladığı an
    }

    /// <summary>Listeyi baştan okur (her açılışta).</summary>
    protected abstract void Reload();
    /// <summary>Kapanma zamanını kaydet: Dock simgesine tıklamak açık paneli yeniden açmasın.</summary>
    protected abstract void JustClosed();

    static TextBlock Sub(string text, Thickness margin)
    {
        var t = new TextBlock { Text = text, FontSize = 12.5, Margin = margin, HorizontalAlignment = HorizontalAlignment.Center, Visibility = Visibility.Collapsed };
        t.SetResourceReference(TextBlock.ForegroundProperty, "PanelSub");
        return t;
    }

    protected void AddButton(string text, Action click)
    {
        var b = new Button { Content = new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold }, Padding = new Thickness(10, 4, 10, 4), Tag = text };
        b.SetResourceReference(StyleProperty, "PlainButton");
        b.Click += (_, _) => click();
        buttons.Children.Add(b);
    }
    protected void SetButton(string text, bool shown)
    {
        foreach (Button b in buttons.Children) if (text.Equals(b.Tag)) b.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
    }
    protected void SetNote(string text) { note.Text = text; note.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed; }

    protected void Fill<T>(List<T> items, Func<T, int, int, FrameworkElement> tile)
    {
        grid.Children.Clear();
        int px = (int)Math.Ceiling(IconSize * ShellWindow.Scale(this)), i = 0;
        foreach (var x in items) grid.Children.Add(tile(x, px, items.Count - 1 - i++)); // alttakiler önce belirir
        empty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <param name="click">null: tıklama da sağ tık menüsünü açar.</param>
    protected static FrameworkElement Tile(string path, string title, string tip, int px, int order, Action? click, ContextMenu menu)
    {
        var image = new Image { Width = IconSize, Height = IconSize, Source = IconLoader.ForPath(path, px) };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        var name = new TextBlock
        {
            Text = title, FontSize = 11.5, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 32, Margin = new Thickness(0, 5, 0, 0),
        };
        var stack = new StackPanel { Margin = new Thickness(4, 6, 4, 6) };
        stack.Children.Add(image);
        stack.Children.Add(name);
        var tile = new Border { Child = stack, CornerRadius = new CornerRadius(12), Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = tip, ContextMenu = menu };
        tile.MouseEnter += (_, _) => tile.SetResourceReference(Border.BackgroundProperty, "Subtle");
        tile.MouseLeave += (_, _) => tile.Background = Brushes.Transparent;
        tile.MouseLeftButtonUp += (_, _) => { if (click != null) click(); else { menu.PlacementTarget = tile; menu.IsOpen = true; } };

        // Açılırken dosyalar alttan (Dock'tan) yukarı doğru sırayla belirir
        var move = new TranslateTransform(0, 14);
        tile.RenderTransform = move;
        tile.Opacity = 0;
        var delay = TimeSpan.FromMilliseconds(60 + order * 18);
        tile.Loaded += (_, _) => Appear(tile, move, delay);
        return tile;
    }

    static void Appear(UIElement tile, TranslateTransform move, TimeSpan delay)
    {
        var ease = new QuinticEase { EasingMode = EasingMode.EaseOut };
        tile.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)) { BeginTime = delay });
        move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(14, 0, TimeSpan.FromMilliseconds(380)) { BeginTime = delay, EasingFunction = ease });
    }
}
