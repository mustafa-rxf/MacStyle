using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using static MacStyle.Native;

namespace MacStyle;

/// <summary>
/// Pano geçmişi: son kopyalanan yazı, resim ve dosyalar. SADECE bellekte durur, diske yazılmaz ve hiçbir yere gönderilmez;
/// MacStyle kapanınca silinir. Parola yöneticilerinin "geçmişe alma" işaretine uyulur.
/// </summary>
internal static class ClipboardHistory
{
    [DllImport("user32.dll")] static extern bool AddClipboardFormatListener(IntPtr h);
    [DllImport("user32.dll")] static extern bool RemoveClipboardFormatListener(IntPtr h);
    public const int WM_CLIPBOARDUPDATE = 0x31D;

    internal sealed record Entry(string? Text, BitmapSource? Image, string[]? Files, DateTime At)
    {
        public bool Same(Entry o) => Text != null ? Text == o.Text : Files != null ? o.Files != null && Files.SequenceEqual(o.Files)
            : Image != null && o.Image != null && Image.PixelWidth == o.Image.PixelWidth && Image.PixelHeight == o.Image.PixelHeight && Hash(Image) == Hash(o.Image);
    }
    const int MaxItems = 40, MaxImages = 6, MaxChars = 500_000;
    const long MaxPixels = 12_000_000;

    public static readonly List<Entry> Items = new(); // en yeni başta
    static readonly DispatcherTimer soon = new() { Interval = TimeSpan.FromMilliseconds(120) };
    static IntPtr listening;
    static bool wired;

    public static void Start(IntPtr hwnd)
    {
        if (!App.Config.ClipboardHistory || listening != IntPtr.Zero || Showcase.Active) return;
        if (!wired) { wired = true; soon.Tick += (_, _) => { soon.Stop(); ReadLater(); }; }
        if (AddClipboardFormatListener(hwnd)) listening = hwnd;
    }

    public static void Stop()
    {
        if (listening != IntPtr.Zero) RemoveClipboardFormatListener(listening);
        listening = IntPtr.Zero;
        soon.Stop();
        Items.Clear();
    }

    /// <summary>Pano değişti: kopyalayan program işini bitirsin, art arda gelen bildirimler tek okuma olsun.</summary>
    public static void OnChanged() { soon.Stop(); soon.Start(); }

    /// <summary>Kopyalayan program yanıt vermezse arayüz donmasın diye ayrı iş parçacığında okunur.</summary>
    static void ReadLater()
    {
        var ui = Dispatcher.CurrentDispatcher;
        var t = new Thread(() =>
        {
            for (int i = 0; i < 4; i++)
                try
                {
                    if (Read(Clipboard.GetDataObject()) is { } e) ui.BeginInvoke(() => Add(e));
                    return;
                }
                catch (Exception ex) when (ex is COMException or ExternalException) { Thread.Sleep(80); } // pano o an başkasında
                catch (Exception ex) { App.Log(ex); return; }
        }) { IsBackground = true, Name = "Pano" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
    }

    internal static Entry? Read(IDataObject? d)
    {
        if (d == null || d.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing") || d.GetDataPresent("Clipboard Viewer Ignore")) return null;
        if (d.GetDataPresent("CanIncludeInClipboardHistory") && d.GetData("CanIncludeInClipboardHistory") is MemoryStream m && m.ReadByte() == 0) return null;
        if (d.GetDataPresent(DataFormats.UnicodeText))
            return d.GetData(DataFormats.UnicodeText) is string s && s.Length <= MaxChars && !string.IsNullOrWhiteSpace(s) ? new Entry(s, null, null, DateTime.Now) : null;
        if (d.GetDataPresent(DataFormats.FileDrop))
            return d.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } f ? new Entry(null, null, f, DateTime.Now) : null;
        if (d.GetDataPresent(DataFormats.Bitmap) && d.GetData(DataFormats.Bitmap) is BitmapSource b && (long)b.PixelWidth * b.PixelHeight <= MaxPixels)
        {
            // Saydamlık bilgisi panoda çoğu zaman boş (tamamen saydam) gelir: at
            var c = new FormatConvertedBitmap(b, PixelFormats.Bgr32, null, 0);
            var copy = new WriteableBitmap(c); // kaynak bu iş parçacığına bağlı: kopyası alınır
            copy.Freeze();
            return new Entry(null, copy, null, DateTime.Now);
        }
        return null;
    }

    internal static void Add(Entry e)
    {
        Items.RemoveAll(x => x.Same(e)); // aynı şey yeniden kopyalandı: başa geçsin
        Items.Insert(0, e);
        while (Items.Count(x => x.Image != null) > MaxImages) Items.Remove(Items.Last(x => x.Image != null));
        if (Items.Count > MaxItems) Items.RemoveRange(MaxItems, Items.Count - MaxItems);
    }

    static ulong Hash(BitmapSource b)
    {
        var small = new byte[b.PixelWidth * 4];
        ulong h = 14695981039346656037;
        for (int y = 0; y < b.PixelHeight; y += Math.Max(1, b.PixelHeight / 40))
        {
            b.CopyPixels(new Int32Rect(0, y, b.PixelWidth, 1), small, small.Length, 0);
            foreach (var v in small) h = (h ^ v) * 1099511628211;
        }
        return h;
    }

    static void Put(Entry e)
    {
        if (e.Text != null) Clipboard.SetDataObject(e.Text, true);
        else if (e.Image != null) Clipboard.SetImage(e.Image);
        else if (e.Files != null) { var l = new System.Collections.Specialized.StringCollection(); l.AddRange(e.Files); Clipboard.SetFileDropList(l); }
    }

    /// <summary>Öğeyi panoya koyar ve az önce kullanılan pencereye yapıştırır.</summary>
    public static async void Paste(Entry e, IntPtr target)
    {
        try
        {
            Put(e);
            if (target == IntPtr.Zero || !IsWindow(target) || IsIconic(target)) return;
            SetForegroundWindow(target);
            await Task.Delay(120);
            if (GetForegroundWindow() != target || ClassName(target) is "Progman" or "WorkerW") return; // pencere öne gelmediyse sadece panoda kalsın
            keybd_event(0x11, 0, 0, UIntPtr.Zero); keybd_event(0x56, 0, 0, UIntPtr.Zero);
            keybd_event(0x56, 0, 2, UIntPtr.Zero); keybd_event(0x11, 0, 2, UIntPtr.Zero);
        }
        catch (Exception ex) { App.Log(ex); }
    }
}

/// <summary>Pano geçmişi paneli (Alt+V). Ok tuşları ve Enter ya da tıklama: seçileni yapıştırır.</summary>
internal sealed class ClipboardWindow : Window
{
    readonly StackPanel list = new();
    readonly ScrollViewer scroll;
    readonly List<(Border Row, ClipboardHistory.Entry Entry)> rows = new();
    int index;
    IntPtr target;

    public ClipboardWindow()
    {
        Title = "Pano Geçmişi";
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true;
        Width = 440; SizeToContent = SizeToContent.Height;
        FontFamily = (FontFamily)Application.Current.Resources["UiFont"]; FontSize = 13; UseLayoutRounding = true;
        SetResourceReference(ForegroundProperty, "PanelFg");
        var root = new Grid { Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)) };
        var sp = new StackPanel { Margin = new Thickness(14, 14, 8, 14) };
        var head = new DockPanel { Margin = new Thickness(6, 0, 6, 10) };
        var clear = SpeedWindow.Button("Temizle", () => { ClipboardHistory.Items.Clear(); Fill(); });
        DockPanel.SetDock(clear, System.Windows.Controls.Dock.Right);
        head.Children.Add(clear);
        head.Children.Add(new TextBlock { Text = "Pano Geçmişi", FontSize = 17, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        sp.Children.Add(head);
        scroll = new ScrollViewer { Content = list, MaxHeight = SystemParameters.PrimaryScreenHeight * 0.56, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        sp.Children.Add(scroll);
        root.Children.Add(sp);
        Content = root;
        PopupPanel.Attach(this, root, PopupPanel.Anchor.ScreenCenterTop);
        PopupPanel.OnOpen(this, () => { target = App.Foreground.LastExternal; Fill(); });
        PreviewKeyDown += (_, e) =>
        {
            if (rows.Count == 0) return;
            if (e.Key is Key.Down or Key.Up) { e.Handled = true; Select(Math.Clamp(index + (e.Key == Key.Down ? 1 : -1), 0, rows.Count - 1)); }
            else if (e.Key == Key.Enter) { e.Handled = true; Choose(rows[index].Entry); }
        };
        Fill();
    }

    internal void Fill()
    {
        list.Children.Clear();
        rows.Clear();
        if (ClipboardHistory.Items.Count == 0)
        {
            var t = SpeedWindow.Text(App.Config.ClipboardHistory ? "Henüz bir şey kopyalamadın. Kopyaladıkların burada birikir, MacStyle kapanınca silinir." : "Pano geçmişi kapalı. Logo menüsü > MacStyle'dan açabilirsin.", 13, "PanelSub");
            t.Margin = new Thickness(6, 6, 12, 10);
            list.Children.Add(t);
            return;
        }
        foreach (var e in ClipboardHistory.Items)
        {
            int i = rows.Count;
            var row = Row(e);
            row.MouseEnter += (_, _) => Select(i, false);
            row.MouseLeftButtonUp += (_, a) => { a.Handled = true; Choose(e); };
            rows.Add((row, e));
            list.Children.Add(row);
        }
        Select(0);
    }

    void Select(int i, bool show = true)
    {
        index = i;
        for (int k = 0; k < rows.Count; k++)
            if (k == i) rows[k].Row.SetResourceReference(Border.BackgroundProperty, "SubtleStrong"); else rows[k].Row.Background = Brushes.Transparent;
        if (show) rows[i].Row.BringIntoView();
    }

    void Choose(ClipboardHistory.Entry e)
    {
        PopupPanel.HideNow(this);
        ClipboardHistory.Paste(e, target);
    }

    static Border Row(ClipboardHistory.Entry e)
    {
        FrameworkElement what;
        string note;
        if (e.Text is { } text)
        {
            var t = text.Trim();
            if (t.Length > 400) t = t[..400];
            what = new TextBlock { Text = t, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 54 };
            note = $"{text.Length} karakter";
        }
        else if (e.Image is { } img)
        {
            what = new Image { Source = img, MaxHeight = 110, MaxWidth = 330, HorizontalAlignment = HorizontalAlignment.Left, StretchDirection = StretchDirection.DownOnly };
            note = $"Resim, {img.PixelWidth} × {img.PixelHeight}";
        }
        else
        {
            var f = e.Files!;
            what = new TextBlock { Text = string.Join("\n", f.Take(3).Select(p => Path.GetFileName(p.TrimEnd('\\')))) + (f.Length > 3 ? $"\n… ve {f.Length - 3} dosya daha" : ""), TextTrimming = TextTrimming.CharacterEllipsis };
            note = f.Length == 1 ? "Dosya" : $"{f.Length} dosya";
        }
        var sp = new StackPanel();
        sp.Children.Add(what);
        var sub = SpeedWindow.Text($"{note}  ·  {e.At:HH:mm}", 11, "PanelSub");
        sub.Margin = new Thickness(0, 3, 0, 0);
        sp.Children.Add(sub);
        return new Border { Child = sp, Padding = new Thickness(10, 7, 10, 8), CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 0, 6, 2), Cursor = Cursors.Hand, Background = Brushes.Transparent };
    }
}
