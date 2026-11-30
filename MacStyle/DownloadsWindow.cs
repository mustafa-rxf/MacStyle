using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace MacStyle;

/// <summary>
/// macOS Dock'taki İndirilenler yığını: Dock'taki simgeye tıklayınca üstünde açılan cam panel, en son indirilen
/// dosyalar ızgara halinde. Dosyaya tıklayınca açılır; sağ tık "Klasörde Göster". Liste sadece açılırken okunur.
/// </summary>
internal sealed class DownloadsWindow : Window
{
    const int Columns = 4, MaxItems = 12;
    const double TileWidth = 86, IconSize = 52;

    readonly Grid root = new();
    readonly UniformGrid grid = new() { Columns = Columns };
    readonly TextBlock empty;
    /// <summary>Panel en son ne zaman kapandı: Dock simgesine tıklama önce "dışarı tıklama" sayılıp kapatır,
    /// hemen ardından gelen tıklama paneli yeniden açmasın.</summary>
    public static DateTime ClosedAt { get; private set; }

    [DllImport("shell32.dll")]
    static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);
    static readonly Guid FolderDownloads = new("374DE290-123F-4565-9164-39C4925E467B");

    /// <summary>Kullanıcının İndirilenler klasörü (taşınmışsa yeni yeri).</summary>
    public static string Folder
    {
        get
        {
            if (SHGetKnownFolderPath(FolderDownloads, 0, IntPtr.Zero, out var p) == 0)
                try { return Marshal.PtrToStringUni(p)!; }
                finally { Marshal.FreeCoTaskMem(p); }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        }
    }

    public DownloadsWindow()
    {
        Title = "İndirilenler";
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
        header.Children.Add(new TextBlock { Text = "İndirilenler", FontSize = 15, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center });
        var open = new Button
        {
            Content = new TextBlock { Text = "Gezgin'de Aç", FontSize = 12, FontWeight = FontWeights.SemiBold },
            Padding = new Thickness(10, 4, 10, 4), HorizontalAlignment = HorizontalAlignment.Right,
        };
        open.SetResourceReference(StyleProperty, "PlainButton");
        open.Click += (_, _) => { Launcher.Start(Folder); Close(); };
        header.Children.Add(open);
        content.Children.Add(header);

        content.Children.Add(grid);
        empty = new TextBlock { Text = "İndirilenler klasörü boş", FontSize = 12.5, Margin = new Thickness(0, 14, 0, 16), HorizontalAlignment = HorizontalAlignment.Center, Visibility = Visibility.Collapsed };
        empty.SetResourceReference(TextBlock.ForegroundProperty, "PanelSub");
        content.Children.Add(empty);

        root.Children.Add(content);
        Content = root;
        PopupPanel.Attach(this, root, PopupPanel.Anchor.AboveDock);
        PopupPanel.OnOpen(this, Reload);
        IsVisibleChanged += (_, e) =>
        {
            DockWindow.Instance?.Hold((bool)e.NewValue); // panel açıkken Dock gizlenmesin
            if (!(bool)e.NewValue) ClosedAt = DateTime.UtcNow;
        };
        Closing += (_, _) => ClosedAt = DateTime.UtcNow; // kapanma animasyonu başladığı an
        Reload(); // ilk açılışta boyu belli olsun (cam doğru yere hesaplansın)
    }

    /// <summary>En son değişen dosyalar (yarım inenler ve gizli dosyalar hariç).</summary>
    static List<FileSystemInfo> Recent()
    {
        try
        {
            var dir = new DirectoryInfo(Folder);
            if (!dir.Exists) return new();
            return dir.EnumerateFileSystemInfos("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System })
                .Where(f => f.Extension is not (".crdownload" or ".part" or ".tmp" or ".partial" or ".opdownload") && f.Name != "desktop.ini")
                .OrderByDescending(f => f.LastWriteTimeUtc > f.CreationTimeUtc ? f.LastWriteTimeUtc : f.CreationTimeUtc)
                .Take(MaxItems).ToList();
        }
        catch (Exception ex) { App.Log(ex); return new(); }
    }

    void Reload()
    {
        var files = Recent();
        grid.Children.Clear();
        int px = (int)Math.Ceiling(IconSize * ShellWindow.Scale(this));
        int i = 0;
        foreach (var f in files) grid.Children.Add(Tile(f, px, files.Count - 1 - i++)); // alttakiler önce belirir
        empty.Visibility = files.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    FrameworkElement Tile(FileSystemInfo f, int px, int order)
    {
        var image = new Image { Width = IconSize, Height = IconSize, Source = IconLoader.ForPath(f.FullName, px) };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        var name = new TextBlock
        {
            Text = f.Name, FontSize = 11.5, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 32, Margin = new Thickness(0, 5, 0, 0),
        };
        var stack = new StackPanel { Margin = new Thickness(4, 6, 4, 6) };
        stack.Children.Add(image);
        stack.Children.Add(name);
        var tile = new Border { Child = stack, CornerRadius = new CornerRadius(12), Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = f.Name };
        tile.MouseEnter += (_, _) => tile.SetResourceReference(Border.BackgroundProperty, "Subtle");
        tile.MouseLeave += (_, _) => tile.Background = Brushes.Transparent;
        tile.MouseLeftButtonUp += (_, _) => { Launcher.Start(f.FullName); Close(); };

        var menu = new ContextMenu();
        var openItem = new MenuItem { Header = "Aç" };
        openItem.Click += (_, _) => { Launcher.Start(f.FullName); Close(); };
        var show = new MenuItem { Header = "Klasörde Göster" };
        show.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{f.FullName}\"") { UseShellExecute = true }); }
            catch (Exception ex) { App.Log(ex); }
            Close();
        };
        menu.Items.Add(openItem);
        menu.Items.Add(show);
        tile.ContextMenu = menu;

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
