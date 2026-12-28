using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using static MacStyle.Native;

namespace MacStyle;

/// <summary>
/// Pencere başlığından okunmamış sayısı ve ilerleme. Windows, görev çubuğu rozetlerini ve ilerleme çubuğunu başka
/// programlara vermiyor; başlığında "(3) WhatsApp" ya da "%45 tamamlandı" yazan uygulamalar için çalışır.
/// </summary>
internal static class TitleInfo
{
    static readonly Regex Leading = new(@"^\((\d{1,4})\+?\)\s", RegexOptions.Compiled);
    static readonly Regex Named = new(@"^(?:Telegram|WhatsApp|Discord|Slack|Signal)\s\((\d{1,4})\+?\)$", RegexOptions.Compiled);
    static readonly Regex Percent = new(@"^(?:%\s?(\d{1,3})|(\d{1,3})\s?%)(?!\d)", RegexOptions.Compiled);
    /// <summary>Tarayıcı ve belge pencereleri: "%50 indirim" gibi başlıklar ilerleme sanılmasın.</summary>
    static readonly string[] Browsers = { "Chrome_WidgetWin_1", "MozillaWindowClass", "ApplicationFrameWindow" };

    public static (int Count, double Progress) Parse(string title, string windowClass)
    {
        int count = 0; double progress = 0;
        var m = Leading.Match(title);
        if (!m.Success) m = Named.Match(title);
        if (m.Success) count = int.Parse(m.Groups[1].Value);
        if (!Browsers.Contains(windowClass) && Percent.Match(title) is { Success: true } p)
        {
            int v = int.Parse(p.Groups[1].Success ? p.Groups[1].Value : p.Groups[2].Value);
            if (v is > 0 and <= 100) progress = v / 100.0;
        }
        return (count, progress);
    }
}

/// <summary>Bir uygulamayla açılan son dosyalar (Windows'un "Son Kullanılanlar" klasöründen).</summary>
internal static class RecentFiles
{
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    static extern int AssocQueryString(int flags, int str, string assoc, string? extra, StringBuilder? sb, ref int len);

    static List<(string Path, string? Exe)> cache = new();
    static DateTime readAt = DateTime.MinValue;

    public static List<string> For(string? exe, int max = 8)
    {
        if (string.IsNullOrEmpty(exe)) return new();
        try
        {
            if (DateTime.UtcNow - readAt > TimeSpan.FromSeconds(30)) { cache = Read(); readAt = DateTime.UtcNow; }
            return cache.Where(x => string.Equals(x.Exe, exe, StringComparison.OrdinalIgnoreCase)).Select(x => x.Path).Take(max).ToList();
        }
        catch (Exception ex) { App.Log(ex); return new(); }
    }

    static List<(string, string?)> Read()
    {
        string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        var byExt = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var list = new List<(string, string?)>();
        var dir = new DirectoryInfo(Environment.GetFolderPath(Environment.SpecialFolder.Recent));
        foreach (var lnk in dir.EnumerateFiles("*.lnk").OrderByDescending(f => f.LastWriteTimeUtc).Take(50))
        {
            var p = ResolveShortcut(lnk.FullName);
            // Ağ yolları atlanır: kapalı bir sunucu menüyü saniyelerce bekletebilir
            if (p == null || p.StartsWith(@"\\") || list.Any(x => string.Equals(x.Item1, p, StringComparison.OrdinalIgnoreCase))) continue;
            if (Directory.Exists(p)) { list.Add((p, explorer)); continue; }
            if (!File.Exists(p)) continue;
            string ext = Path.GetExtension(p);
            if (ext.Length == 0) continue;
            if (!byExt.TryGetValue(ext, out var app)) byExt[ext] = app = AppFor(ext);
            if (app != null) list.Add((p, app));
        }
        return list;
    }

    static string? AppFor(string ext)
    {
        int len = 1024;
        var sb = new StringBuilder(len);
        return AssocQueryString(0, 2 /*ASSOCSTR_EXECUTABLE*/, ext, null, sb, ref len) == 0 ? sb.ToString() : null;
    }
}

/// <summary>
/// Dock simgesinin üstünde pencerelerin canlı küçük görüntüleri (Windows'un kendi DWM önizlemesi: kopya alınmaz,
/// işlemci harcamaz). Tıklayınca pencere öne gelir, ✕ kapatır. Fare uzaklaşınca kendiliğinden kapanır.
/// </summary>
internal sealed class WindowPreview : Window
{
    [StructLayout(LayoutKind.Sequential, Pack = 1)] // dwmapi.h bu yapıyı boşluksuz tanımlar
    internal struct THUMB { public int Flags; public RECT Dest, Source; public byte Opacity; [MarshalAs(UnmanagedType.Bool)] public bool Visible; [MarshalAs(UnmanagedType.Bool)] public bool ClientOnly; }
    [DllImport("dwmapi.dll")] internal static extern int DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr thumb);
    [DllImport("dwmapi.dll")] internal static extern int DwmUnregisterThumbnail(IntPtr thumb);
    [DllImport("dwmapi.dll")] internal static extern int DwmUpdateThumbnailProperties(IntPtr thumb, ref THUMB props);
    [DllImport("dwmapi.dll")] static extern int DwmQueryThumbnailSourceSize(IntPtr thumb, out SIZE size);

    const double CellW = 208, PicH = 120, TitleH = 28, Pad = 10, Radius = 16;

    static WindowPreview? current;
    public static bool IsOpen => current != null;

    readonly DockWindow dock;
    readonly List<IntPtr> thumbs = new();
    readonly DispatcherTimer watch = new() { Interval = TimeSpan.FromMilliseconds(120) };
    Rect iconPx, selfPx;
    int away;

    public static void CloseNow()
    {
        if (current is not { } w) return;
        current = null;
        w.watch.Stop();
        foreach (var t in w.thumbs) DwmUnregisterThumbnail(t);
        w.Close();
        w.dock.Hold(false);
    }

    /// <param name="icon">Simgenin Dock içindeki sütunu (fiziksel piksel).</param>
    public static void Open(DockWindow dock, DockItem item, List<IntPtr> wins, Rect icon, double scale)
    {
        CloseNow();
        var w = new WindowPreview(dock, item, wins.Take(12).ToList(), icon, scale);
        current = w;
        dock.Hold(true);
        try { w.Show(); w.AddThumbs(scale); w.watch.Start(); }
        catch { CloseNow(); throw; }
    }

    readonly List<(IntPtr Window, Rect Box)> cells = new();

    WindowPreview(DockWindow dock, DockItem item, List<IntPtr> wins, Rect icon, double scale)
    {
        this.dock = dock;
        iconPx = icon;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        // Saydam (katmanlı) pencerede DWM önizlemesi çizilmez: opak pencere + yuvarlak kırpma, cam arkaya resim olarak konur
        AllowsTransparency = false;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        UseLayoutRounding = true;
        FontFamily = (FontFamily)Application.Current.Resources["UiFont"];

        int sw = GetSystemMetrics(SM_CXSCREEN);
        int perRow = Math.Max(1, Math.Min(wins.Count, (int)((sw / scale - 40) / CellW)));
        int rows = (wins.Count + perRow - 1) / perRow;
        double width = perRow * CellW + Pad, height = rows * (PicH + TitleH + Pad) + Pad;
        int wPx = (int)Math.Ceiling(width * scale), hPx = (int)Math.Ceiling(height * scale);
        int x = (int)Math.Clamp(icon.X + icon.Width / 2 - wPx / 2.0, 8 * scale, Math.Max(8 * scale, sw - wPx - 8 * scale));
        int y = (int)Math.Max(MenuBarWindow.BarHeight * scale, icon.Y - hPx - 10 * scale);
        selfPx = new Rect(x, y, wPx, hPx);
        Width = width; Height = height;
        Left = x / scale; Top = y / scale;

        Backdrop? bd = null;
        if (App.UseTranslucency)
        {
            int m = (int)(30 * scale);
            Backdrop? Copy() => Backdrop.Capture(x - m, y - m, wPx + 2 * m, hPx + 2 * m, Backdrop.Tone.Auto, 3);
            bd = LiveGlass.Excluding(LiveGlass.Own(), Copy) ?? Copy();
        }
        GlassPalette.Apply(this, bd?.IsDark ?? true, bd != null);
        SetResourceReference(ForegroundProperty, "PanelFg");
        Background = bd?.Glass(selfPx, Radius * scale, scale) ?? (Brush)Resources["PanelTint"];

        var canvas = new Canvas();
        for (int i = 0; i < wins.Count; i++)
        {
            var win = wins[i];
            double cx = Pad / 2 + i % perRow * CellW, cy = Pad / 2 + i / perRow * (PicH + TitleH + Pad);
            var cell = Cell(item, win);
            Canvas.SetLeft(cell, cx + Pad / 2 - 3); Canvas.SetTop(cell, cy + Pad / 2 - 3);
            canvas.Children.Add(cell);
            cells.Add((win, new Rect(cx + Pad / 2, cy + Pad / 2 + TitleH, CellW - Pad, PicH)));
        }
        Content = canvas;

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            ShellWindow.Prepare(hwnd, rounded: false, noActivate: true);
            SetWindowPos(hwnd, HWND_TOPMOST, x, y, wPx, hPx, SWP_NOACTIVATE);
            int r = (int)(Radius * 2 * scale);
            SetWindowRgn(hwnd, CreateRoundRectRgn(0, 0, wPx + 1, hPx + 1, r, r), true); // bölge artık pencerenin malı
        };
        watch.Tick += (_, _) => Watch();
    }

    FrameworkElement Cell(DockItem item, IntPtr win)
    {
        var grid = new Grid { Width = CellW - Pad + 6, Height = PicH + TitleH + 6 };
        var bg = new Border { CornerRadius = new CornerRadius(10), Background = Brushes.Transparent };
        grid.Children.Add(bg);

        var head = new DockPanel { Height = TitleH, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(7, 1, 5, 0) };
        var x = new Border
        {
            Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Cursor = Cursors.Hand, Opacity = 0, Background = Brushes.Transparent,
            Child = new TextBlock { Text = "\uE711", FontFamily = (FontFamily)Application.Current.Resources["IconFont"], FontSize = 9, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        x.SetResourceReference(Border.BackgroundProperty, "SubtleStrong");
        DockPanel.SetDock(x, System.Windows.Controls.Dock.Right);
        head.Children.Add(x);
        head.Children.Add(new TextBlock { Text = WindowTitle(win), FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 6, 0) });
        grid.Children.Add(head);

        if (IsIconic(win)) // küçültülmüş pencerenin görüntüsü yoktur
            grid.Children.Add(new Image { Source = item.Icon, Width = 48, Height = 48, Opacity = 0.9, Margin = new Thickness(0, TitleH, 0, 0) });

        grid.Background = Brushes.Transparent;
        grid.Cursor = Cursors.Hand;
        grid.MouseEnter += (_, _) => { bg.SetResourceReference(Border.BackgroundProperty, "Subtle"); x.Opacity = 1; };
        grid.MouseLeave += (_, _) => { bg.Background = Brushes.Transparent; x.Opacity = 0; };
        grid.MouseLeftButtonUp += (_, _) => { CloseNow(); ActivateWindow(win); };
        x.MouseLeftButtonUp += (_, e) => { e.Handled = true; CloseNow(); PostMessage(win, WM_CLOSE, IntPtr.Zero, IntPtr.Zero); };
        return grid;
    }

    void AddThumbs(double scale)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        foreach (var (win, box) in cells)
        {
            if (IsIconic(win) || DwmRegisterThumbnail(hwnd, win, out var t) != 0) continue;
            thumbs.Add(t);
            if (DwmQueryThumbnailSourceSize(t, out var size) != 0 || size.cx <= 0 || size.cy <= 0) continue;
            double k = Math.Min(box.Width * scale / size.cx, box.Height * scale / size.cy);
            double w = size.cx * k, h = size.cy * k;
            double l = box.X * scale + (box.Width * scale - w) / 2, top = box.Y * scale + (box.Height * scale - h) / 2;
            var p = new THUMB
            {
                Flags = 0x1 | 0x4 | 0x8, Opacity = 255, Visible = true,
                Dest = new RECT { Left = (int)l, Top = (int)top, Right = (int)(l + w), Bottom = (int)(top + h) },
            };
            DwmUpdateThumbnailProperties(t, ref p);
        }
    }

    /// <summary>Sadece önizleme açıkken çalışır: fare ne simgede ne önizlemedeyse kapatır.</summary>
    void Watch()
    {
        if (!GetCursorPos(out var c)) return;
        var p = new Point(c.X, c.Y);
        // Simgeyle önizleme arasındaki boşluk da içeride sayılır
        bool inside = selfPx.Contains(p) || new Rect(iconPx.X, selfPx.Bottom, iconPx.Width, Math.Max(0, iconPx.Bottom - selfPx.Bottom)).Contains(p);
        away = inside ? 0 : away + 1;
        if (away >= 3) CloseNow();
    }
}
