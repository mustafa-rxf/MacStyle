using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using static MacStyle.Native;

namespace MacStyle;

/// <summary>
/// Hızlı Bakış (macOS Quick Look): Dosya Gezgini'nde ya da masaüstünde dosya seçiliyken Boşluk önizlemeyi açar, tekrar
/// Boşluk ya da Esc kapatır. Odak Gezgin'de kalır: ok tuşlarıyla gezerken önizleme de değişir. Dosyalar sadece okunur.
/// </summary>
internal static class QuickLook
{
    [StructLayout(LayoutKind.Sequential)]
    struct GUITHREADINFO { public int cbSize; public uint flags; public IntPtr hwndActive, hwndFocus, hwndCapture, hwndMenuOwner, hwndMoveSize, hwndCaret; public RECT rcCaret; }
    [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint tid, ref GUITHREADINFO info);
    [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr h);

    static volatile bool open;
    static bool spaceHeld;
    static long lastTyped;
    static QuickLookWindow? window;
    // Sınıfa ilk dokunan klavye kancasının iş parçacığıdır; zamanlayıcı açıkça arayüze bağlanmazsa hiç çalışmaz
    static readonly DispatcherTimer follow = new(DispatcherPriority.Normal, Application.Current.Dispatcher) { Interval = TimeSpan.FromMilliseconds(130) };
    static bool wired;

    /// <summary>Klavye kancasından (kendi iş parçacığı, hızlı olmalı). true: tuş Gezgin'e gitmesin.</summary>
    public static bool OnKey(uint vk, bool down)
    {
        const int SPACE = 0x20, ESC = 0x1B;
        if (vk == SPACE && !down) { bool held = spaceHeld; spaceHeld = false; return held; }
        if (!down || !App.Config.QuickLook) return false;
        if (open)
        {
            if (vk is not (SPACE or ESC or 0x0D or >= 0x21 and <= 0x28)) return false;
            var fg = GetForegroundWindow();
            if (!IsFileView(fg)) return false;
            if (vk == SPACE && spaceHeld) return true; // basılı tutma
            if (vk is SPACE or ESC) { spaceHeld = vk == SPACE; Post(Close); return true; }
            if (vk == 0x0D) Post(Close); else Post(Moved); // Enter dosyayı açar, oklar seçimi değiştirir
            return false;
        }
        if (vk != SPACE)
        {
            if (vk is >= 0x30 and <= 0x5A or >= 0xBA and <= 0xE2) lastTyped = Environment.TickCount64;
            return false;
        }
        if (spaceHeld) return true;
        // Ctrl/Shift/Alt/Win ile boşluk başka işler içindir; ad yazarak seçerken ("yeni dosya") boşluk Gezgin'e gider
        if (GetAsyncKeyState(0x10) < 0 || GetAsyncKeyState(0x11) < 0 || GetAsyncKeyState(0x12) < 0 || GetAsyncKeyState(0x5B) < 0) return false;
        if (Environment.TickCount64 - lastTyped < 1200) return false;
        var h = GetForegroundWindow();
        if (!IsFileView(h)) return false;
        spaceHeld = true;
        Post(() => Open(h));
        return true;
    }

    static void Post(Action a) => Application.Current?.Dispatcher.BeginInvoke(() => { try { a(); } catch (Exception ex) { App.Log(ex); } }, DispatcherPriority.Input);

    /// <summary>Odak dosya listesinde mi? (Ad değiştirme, arama ve adres kutularında boşluk normal çalışsın.)</summary>
    static bool IsFileView(IntPtr fg)
    {
        return ViewOf(fg) != IntPtr.Zero;
    }

    static IntPtr ViewOf(IntPtr fg)
    {
        if (ClassName(fg) is not ("CabinetWClass" or "Progman" or "WorkerW")) return IntPtr.Zero;
        var info = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
        if (!GetGUIThreadInfo(GetWindowThreadProcessId(fg, out _), ref info) || info.hwndFocus == IntPtr.Zero || ClassName(info.hwndFocus) is not ("DirectUIHWND" or "SysListView32")) return IntPtr.Zero;
        var view = GetParent(info.hwndFocus);
        return ClassName(view) == "SHELLDLL_DefView" ? view : IntPtr.Zero;
    }

    static async void Open(IntPtr fg)
    {
        var path = await Selected(fg);
        App.Perf($"hızlı bakış: seçili {path ?? "yok"}, önde aynı {GetForegroundWindow() == fg}");
        if (path == null || GetForegroundWindow() != fg) return;
        if (!wired)
        {
            wired = true;
            follow.Tick += async (_, _) => { follow.Stop(); if (open && await Selected(GetForegroundWindow()) is { } p && open) window?.Load(p); };
            App.Foreground.Changed += h => { if (open && ClassName(h) is not ("CabinetWClass" or "Progman" or "WorkerW")) Close(); };
        }
        window ??= new QuickLookWindow();
        open = true;
        window.Load(path);
    }

    static void Moved() { follow.Stop(); follow.Start(); }

    public static void Close()
    {
        open = false;
        follow.Stop();
        window?.Dismiss();
    }

    /// <summary>Geliştirme: odağa bakmadan, verilen klasör penceresinde seçili dosyayı bulup önizler.</summary>
    internal static async Task<(string? Path, bool Visible)> Try(IntPtr view)
    {
        var p = await Task.Run(() => DesktopMenu.FirstSelected(view, false));
        if (p == null) return (null, false);
        var w = new QuickLookWindow();
        w.Load(p);
        await Task.Delay(900);
        var r = (p, w.IsVisible && w.ActualWidth > 100);
        w.Close();
        return r;
    }

    /// <summary>Öndeki klasör penceresinde (ya da masaüstünde) seçili ilk dosya.</summary>
    static async Task<string?> Selected(IntPtr fg)
    {
        var view = ViewOf(fg);
        if (view == IntPtr.Zero) return null;
        bool desktop = ClassName(fg) != "CabinetWClass";
        // Gezgin meşgulse arayüz beklemesin
        var p = await Task.Run(() => DesktopMenu.FirstSelected(view, desktop));
        return p != null && (File.Exists(p) || Directory.Exists(p)) ? p : null; // "Bu bilgisayar" gibi sanal öğeler değil
    }
}

/// <summary>Önizleme penceresi. Opak ve odak almaz; video akıcı oynasın diye saydam (katmanlı) değildir.</summary>
internal sealed class QuickLookWindow : Window
{
    static readonly string[] Pictures = { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff", ".ico", ".webp", ".heic", ".jfif" };
    static readonly string[] Media = { ".mp4", ".m4v", ".mov", ".wmv", ".avi", ".mkv", ".webm", ".mp3", ".wav", ".m4a", ".wma", ".flac", ".aac" };
    static readonly string[] Sound = { ".mp3", ".wav", ".m4a", ".wma", ".flac", ".aac" };
    static readonly string[] Texts =
    {
        ".txt", ".md", ".log", ".csv", ".json", ".xml", ".yml", ".yaml", ".ini", ".cfg", ".conf", ".cs", ".js", ".ts", ".jsx", ".tsx", ".py", ".java", ".c", ".cpp", ".h",
        ".hpp", ".go", ".rs", ".php", ".rb", ".sql", ".sh", ".ps1", ".bat", ".cmd", ".html", ".htm", ".css", ".xaml", ".csproj", ".sln", ".srt", ".gitignore", ".toml", ".reg",
    };

    readonly TextBlock title = new() { FontSize = 13.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock info = new() { FontSize = 12, Opacity = 0.65, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0) };
    readonly Grid body = new();
    readonly double maxW = SystemParameters.PrimaryScreenWidth * 0.72, maxH = SystemParameters.PrimaryScreenHeight * 0.74;
    const double Head = 42;
    IntPtr hwnd;
    string path = "";
    int generation;
    MediaElement? player;

    public QuickLookWindow()
    {
        Title = "Hızlı Bakış";
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; ShowActivated = false; Topmost = true; Focusable = false;
        Background = new SolidColorBrush(Color.FromRgb(0x24, 0x24, 0x27)); Foreground = Brushes.White;
        FontFamily = (FontFamily)Application.Current.Resources["UiFont"];
        UseLayoutRounding = true;
        Resources["PanelFg"] = Brushes.White;
        Resources["Subtle"] = new SolidColorBrush(Color.FromArgb(0x26, 255, 255, 255));

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(Head) });
        root.RowDefinitions.Add(new RowDefinition());
        var head = new DockPanel { Margin = new Thickness(8, 0, 8, 0) };
        var close = HeadButton(new TextBlock { Text = "\uE711", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 11 }, "Kapat", QuickLook.Close);
        head.Children.Add(close);
        var openWith = HeadButton(new TextBlock { Text = "Aç", FontSize = 12.5, FontWeight = FontWeights.SemiBold }, "Varsayılan uygulamayla aç", () =>
        {
            var p = path; QuickLook.Close();
            Process.Start(new ProcessStartInfo(p) { UseShellExecute = true });
        });
        DockPanel.SetDock(openWith, System.Windows.Controls.Dock.Right);
        head.Children.Add(openWith);
        DockPanel.SetDock(info, System.Windows.Controls.Dock.Right);
        head.Children.Add(info);
        head.Children.Add(title);
        root.Children.Add(head);
        Grid.SetRow(body, 1);
        root.Children.Add(body);
        Content = root;
        SourceInitialized += (_, _) => { hwnd = new WindowInteropHelper(this).Handle; ShellWindow.Prepare(hwnd, rounded: true, noActivate: true); };
    }

    static Button HeadButton(UIElement content, string name, Action click)
    {
        var b = new Button { Style = (Style)Application.Current.Resources["PlainButton"], Content = content, Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 5, 6, 5), ToolTip = name, VerticalAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(b, name);
        b.Click += (_, _) => { try { click(); } catch (Exception ex) { App.Log(ex); } };
        return b;
    }

    public void Dismiss()
    {
        generation++;
        path = "";
        Clear();
        Hide();
    }

    void Clear()
    {
        if (player != null) { player.Stop(); player.Close(); player = null; }
        body.Children.Clear();
    }

    public async void Load(string file)
    {
        if (file == path) return;
        path = file;
        int me = ++generation;
        try
        {
            var (view, size, text) = await Build(file, () => me != generation);
            if (me != generation) { Find(view)?.Close(); return; }
            Clear();
            title.Text = Path.GetFileName(file.TrimEnd('\\')) is { Length: > 0 } n ? n : file;
            info.Text = text;
            body.Children.Add(view);
            player = Find(view);
            Place(size);
            player?.Play();
        }
        catch (Exception ex) { App.Log(ex); if (me == generation) QuickLook.Close(); }
    }

    static MediaElement? Find(DependencyObject d) => d as MediaElement ?? LogicalTreeHelper.GetChildren(d).OfType<DependencyObject>().Select(Find).FirstOrDefault(m => m != null);

    void Place(Size content)
    {
        double w = Math.Clamp(content.Width, 380, maxW), h = Math.Clamp(content.Height, 160, maxH) + Head;
        Width = w; Height = h;
        Left = (SystemParameters.PrimaryScreenWidth - w) / 2;
        Top = (SystemParameters.PrimaryScreenHeight - h) / 2;
        if (!IsVisible) Show();
        double s = ShellWindow.Scale(this);
        int r = (int)(26 * s), pw = (int)Math.Ceiling(w * s), ph = (int)Math.Ceiling(h * s);
        SetWindowRgn(hwnd, CreateRoundRectRgn(0, 0, pw + 1, ph + 1, r, r), true);
    }

    // ---------------------------------------------------------------- İçerik
    internal async Task<(FrameworkElement View, Size Size, string Info)> Build(string file, Func<bool> cancelled)
    {
        if (Directory.Exists(file)) return await Folder(file);
        var fi = new FileInfo(file);
        string ext = fi.Extension.ToLowerInvariant(), size = SizeText(fi.Length);
        // Buluttaki (henüz inmemiş) dosyayı açmak indirme başlatır: sadece simgesini göster
        bool cloud = ((int)fi.Attributes & (0x400000 | 0x1000 | 0x40000)) != 0;
        try
        {
            if (!cloud)
            {
                if (Pictures.Contains(ext))
                {
                    var img = await Task.Run(() => LoadPicture(file));
                    double k = Math.Min(1, Math.Min(maxW / img.Shown.Width, maxH / img.Shown.Height));
                    var v = new Image { Source = img.Shown, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
                    RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.HighQuality);
                    return (v, new Size(img.Shown.Width * k, img.Shown.Height * k), $"{img.W} × {img.H}  ·  {size}");
                }
                if (Media.Contains(ext)) return Player(file, Sound.Contains(ext), size);
                if (ext == ".pdf") return await Pdf(file, size, cancelled);
                if (ext == ".zip") return await Zip(file, size);
                if (Texts.Contains(ext) || fi.Length < 512 * 1024 && await Task.Run(() => LooksLikeText(file))) return await TextView(file, size);
            }
        }
        catch (Exception ex) when (ex is NotSupportedException or IOException or COMException or InvalidDataException or UnauthorizedAccessException or ArgumentException or FormatException or OverflowException) { } // bozuk ya da açılamayan: simgesi gösterilir
        return await Card(file, cloud ? "Bulutta, bu bilgisayara inmemiş" : size, $"Değiştirilme: {fi.LastWriteTime:d MMMM yyyy HH:mm}");
    }

    /// <summary>Büyük fotoğraf ekran boyutunda çözülür (bellek ve süre); fotoğrafın yönü düzeltilir.</summary>
    (BitmapSource Shown, int W, int H) LoadPicture(string file)
    {
        using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var frame = BitmapDecoder.Create(fs, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
        int w = frame.PixelWidth, h = frame.PixelHeight, turn = 0;
        try
        {
            if ((frame.Metadata as BitmapMetadata)?.GetQuery("/app1/ifd/{ushort=274}") is ushort o) turn = o switch { 3 => 180, 6 => 90, 8 => 270, _ => 0 };
        }
        catch { } // üst bilgisi olmayan tür
        fs.Position = 0;
        var b = new BitmapImage();
        b.BeginInit(); b.StreamSource = fs; b.CacheOption = BitmapCacheOption.OnLoad;
        double limit = Math.Max(maxW, maxH) * 1.5;
        if (w > limit && w >= h) b.DecodePixelWidth = (int)limit; else if (h > limit) b.DecodePixelHeight = (int)limit;
        b.EndInit(); b.Freeze();
        BitmapSource shown = turn == 0 ? b : new TransformedBitmap(b, new RotateTransform(turn));
        // DPI bilgisi ne olursa olsun bir resim pikseli = bir birim
        shown = BitmapFrame.Create(shown);
        if (Math.Abs(shown.DpiX - 96) > 0.5)
        {
            var c = new FormatConvertedBitmap(shown, PixelFormats.Pbgra32, null, 0);
            var px = new byte[c.PixelWidth * 4 * c.PixelHeight];
            c.CopyPixels(px, c.PixelWidth * 4, 0);
            shown = BitmapSource.Create(c.PixelWidth, c.PixelHeight, 96, 96, PixelFormats.Pbgra32, null, px, c.PixelWidth * 4);
        }
        shown.Freeze();
        return turn is 90 or 270 ? (shown, h, w) : (shown, w, h);
    }

    (FrameworkElement, Size, string) Player(string file, bool sound, string size)
    {
        var m = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Manual, Source = new Uri(file), Stretch = Stretch.Uniform, Volume = 0.8 };
        var g = new Grid { Background = sound ? null : Brushes.Black };
        g.Children.Add(m);
        var note = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        if (sound) note.Children.Add(new IconView { Kind = "music", Width = 92, Height = 92, Opacity = 0.85 });
        g.Children.Add(note);
        bool playing = true;
        g.Cursor = Cursors.Hand;
        g.Background ??= Brushes.Transparent;
        g.MouseLeftButtonUp += (_, _) => { if (playing) m.Pause(); else m.Play(); playing = !playing; };
        m.MediaOpened += (_, _) =>
        {
            if (m.NaturalDuration.HasTimeSpan) info.Text = $"{m.NaturalDuration.TimeSpan:m\\:ss}  ·  {size}";
            if (m.NaturalVideoWidth <= 0 || sound || player != m) return;
            double k = Math.Min(1, Math.Min(maxW / m.NaturalVideoWidth, maxH / m.NaturalVideoHeight));
            Place(new Size(m.NaturalVideoWidth * k, m.NaturalVideoHeight * k));
        };
        m.MediaEnded += (_, _) => { m.Position = TimeSpan.Zero; m.Pause(); playing = false; };
        m.MediaFailed += (_, _) => { note.Children.Clear(); note.Children.Add(new TextBlock { Text = "Bu dosyayı Windows burada oynatamıyor. \"Aç\" ile kendi uygulamasında açabilirsin.", TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, MaxWidth = 340, FontSize = 14 }); };
        return (g, sound ? new Size(420, 220) : new Size(800, 450), size);
    }

    async Task<(FrameworkElement, Size, string)> Pdf(string file, string size, Func<bool> cancelled)
    {
        // Dosyayı biz açıp kapatırız: PdfDocument yoldan açınca bellek temizlenene kadar kilitli tutuyor, dosya silinemiyordu
        var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        global::Windows.Data.Pdf.PdfDocument doc;
        try { doc = await global::Windows.Data.Pdf.PdfDocument.LoadFromStreamAsync(fs.AsRandomAccessStream()); }
        catch { fs.Dispose(); throw; }
        uint n = doc.PageCount;
        double width = Math.Min(760, maxW - 40);
        var pages = new StackPanel { Margin = new Thickness(0, 0, 8, 10) };
        async Task Add(uint i)
        {
            using var page = doc.GetPage(i);
            using var ms = new global::Windows.Storage.Streams.InMemoryRandomAccessStream();
            await page.RenderToStreamAsync(ms, new global::Windows.Data.Pdf.PdfPageRenderOptions { DestinationWidth = (uint)width });
            using var st = ms.AsStreamForRead();
            var b = new BitmapImage();
            b.BeginInit(); b.StreamSource = st; b.CacheOption = BitmapCacheOption.OnLoad; b.EndInit(); b.Freeze();
            pages.Children.Add(new Border { Background = Brushes.White, Margin = new Thickness(10, 10, 0, 0), Child = new Image { Source = b, Width = width } });
        }
        try { await Add(0); } catch { fs.Dispose(); throw; }
        // İlk sayfa hemen görünür, gerisi arkadan gelir (uzun belgede ilk 40 sayfa)
        async void Rest()
        {
            try { await Task.Delay(60); for (uint i = 1; i < Math.Min(n, 40) && !cancelled(); i++) await Add(i); }
            catch (Exception ex) { App.Log(ex); }
            finally { fs.Dispose(); }
        }
        Rest();
        return (new ScrollViewer { Content = pages, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false }, new Size(width + 28, maxH), $"{n} sayfa  ·  {size}");
    }

    static async Task<(FrameworkElement, Size, string)> Zip(string file, string size)
    {
        var (names, count) = await Task.Run(() =>
        {
            using var z = ZipFile.OpenRead(file);
            return (z.Entries.Take(300).Select(e => (e.FullName, e.Length)).ToList(), z.Entries.Count);
        });
        var text = string.Join("\n", names.Select(e => e.FullName.EndsWith('/') ? e.FullName : $"{e.FullName}   ({SizeText(e.Length)})")) + (count > 300 ? $"\n… ve {count - 300} öğe daha" : "");
        return (Lines(text, "Segoe UI", 13), new Size(620, 460), $"{count} öğe  ·  {size}");
    }

    const int TextLimit = 200 * 1024;
    static async Task<(FrameworkElement, Size, string)> TextView(string file, string size)
    {
        var text = await Task.Run(() => ReadText(file));
        return (Lines(text, "Cascadia Mono, Consolas", 13), new Size(760, 560), size);
    }

    static ScrollViewer Lines(string text, string font, double size) => new()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false,
        Content = new TextBlock { Text = text, FontFamily = new FontFamily(font), FontSize = size, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(18, 6, 18, 18) },
    };

    internal static string ReadText(string file)
    {
        using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var buf = new byte[(int)Math.Min(fs.Length, TextLimit)];
        int n = fs.ReadAtLeast(buf, buf.Length, false);
        string more = fs.Length > n ? "\n\n… (dosyanın devamı burada gösterilmiyor)" : "";
        var b = buf.AsSpan(0, n);
        if (n >= 2 && (b[0] == 0xFF && b[1] == 0xFE || b[0] == 0xFE && b[1] == 0xFF)) return (b[0] == 0xFF ? Encoding.Unicode : Encoding.BigEndianUnicode).GetString(b[2..]) + more;
        if (n >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) b = b[3..];
        // Kesilen son karakter UTF-8'i geçersiz göstermesin
        int cut = b.Length;
        if (more.Length > 0) while (cut > 0 && b.Length - cut < 4 && (b[cut - 1] & 0xC0) != 0 && b[cut - 1] >= 0x80) { cut--; if ((b[cut] & 0xC0) == 0xC0) break; }
        try { return new UTF8Encoding(false, true).GetString(b[..cut]) + more; }
        catch (DecoderFallbackException) { return Windows1254(b) + more; } // eski Türkçe metin dosyaları
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int MultiByteToWideChar(uint cp, uint flags, ref byte src, int n, char[]? dst, int max);
    static string Windows1254(ReadOnlySpan<byte> b)
    {
        if (b.IsEmpty) return "";
        var o = new char[b.Length];
        int n = MultiByteToWideChar(1254, 0, ref MemoryMarshal.GetReference(b), b.Length, o, o.Length);
        return new string(o, 0, n);
    }

    static bool LooksLikeText(string file)
    {
        using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var b = new byte[2048];
        int n = fs.Read(b);
        return n > 0 && !b.AsSpan(0, n).ContainsAnyInRange((byte)0, (byte)8);
    }

    static async Task<(FrameworkElement, Size, string)> Folder(string dir)
    {
        // Büyük klasörde takılmasın: en çok 1 saniye sayar
        var (files, dirs, bytes, all) = await Task.Run(() =>
        {
            int f = 0, d = 0; long b = 0; var c = Stopwatch.StartNew(); bool done = true;
            var opt = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
            foreach (var e in new DirectoryInfo(dir).EnumerateFileSystemInfos("*", opt))
            {
                if (e is FileInfo x) { f++; b += x.Length; } else d++;
                if (c.ElapsedMilliseconds > 1000) { done = false; break; }
            }
            return (f, d, b, done);
        });
        string more = all ? "" : "'dan fazla";
        return await Card(dir, $"{files}{more} dosya, {dirs} klasör", all ? SizeText(bytes) : $"{SizeText(bytes)}{more}");
    }

    static async Task<(FrameworkElement, Size, string)> Card(string file, string line1, string line2)
    {
        var icon = await Task.Run(() => IconLoader.FromShell(file, 256));
        var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24, 4, 24, 24) };
        sp.Children.Add(new Image { Source = icon, Width = 150, Height = 150, Margin = new Thickness(0, 0, 0, 14) });
        foreach (var l in new[] { line1, line2 }) sp.Children.Add(new TextBlock { Text = l, TextAlignment = TextAlignment.Center, Opacity = 0.8, FontSize = 13.5, Margin = new Thickness(0, 3, 0, 0) });
        return (sp, new Size(440, 280), "");
    }

    internal static string SizeText(long b) => b >= 1L << 30 ? $"{b / 1073741824.0:0.0} GB" : b >= 1 << 20 ? $"{b / 1048576.0:0.0} MB" : b >= 1024 ? $"{b / 1024} KB" : $"{b} bayt";
}
