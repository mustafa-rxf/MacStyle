using System.Globalization;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Media.Control;

namespace MacStyle;

/// <summary>
/// "Şimdi Çalıyor" widget'ı: Windows'un medya oturumundan (Spotify, tarayıcı, Apple Music…) şarkı, kapak ve
/// konum; LRCLIB'den (lrclib.net, açık ve ücretsiz) senkronize sözler. Sözler Apple Music gibi akar: o anki
/// satır parlak, diğerleri soluk. Pil dostu: sözler için yoklama yok, bir sonraki satırın zamanına tek atımlık
/// zamanlayıcı kurulur; ilerleme çubuğu sadece çalarken saniyede bir güncellenir.
/// </summary>
internal sealed class NowPlayingView : Grid
{
    const double Pad = 18;
    readonly Border tint = new() { CornerRadius = new CornerRadius(26), IsHitTestVisible = false };
    readonly Border artBox;
    readonly Image art = new() { Stretch = Stretch.UniformToFill };
    readonly TextBlock artGlyph;
    readonly TextBlock title, artist, message, elapsed, remaining, playGlyph;
    readonly Canvas lyricsHost = new() { ClipToBounds = true };
    readonly StackPanel linesPanel = new();
    readonly TranslateTransform scroll = new();
    readonly Border progressFill;
    readonly Grid progressTrack = new() { Height = 4 };
    readonly FrameworkElement controls;

    GlobalSystemMediaTransportControlsSessionManager? manager;
    GlobalSystemMediaTransportControlsSession? session;
    List<(TimeSpan At, string Text)> lines = new();
    bool synced;
    int current = -1;
    readonly DispatcherTimer lineTimer = new(), tick = new() { Interval = TimeSpan.FromSeconds(1) };
    TimeSpan position, duration;
    DateTime positionAt = DateTime.UtcNow;
    bool playing;
    double rate = 1;
    string? trackKey;
    CancellationTokenSource? fetch;
    int tickCount;
    bool closed;

    readonly WidgetConfig cfg;
    readonly Grid lyricsArea = new() { Margin = new Thickness(0, 12, 0, 8) };
    readonly TextBlock note;
    public const double FullHeight = 340, CompactHeight = 164;
    bool compact;

    public NowPlayingView(WidgetConfig cfg)
    {
        this.cfg = cfg;
        Children.Add(tint);
        var body = new Grid { Margin = new Thickness(Pad, Pad, Pad, 14) };
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Children.Add(body);

        // --- Başlık: kapak + şarkı + sanatçı
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition());
        artGlyph = Icon("", 22);
        artGlyph.HorizontalAlignment = HorizontalAlignment.Center; artGlyph.VerticalAlignment = VerticalAlignment.Center;
        artBox = new Border
        {
            Width = 54, Height = 54, CornerRadius = new CornerRadius(10), ClipToBounds = true,
            Child = new Grid { Children = { artGlyph, art } },
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 14, ShadowDepth = 3, Opacity = 0.35 },
        };
        artBox.SetResourceReference(Border.BackgroundProperty, "Subtle");
        head.Children.Add(artBox);
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        title = Text("", 14.5, FontWeights.SemiBold);
        artist = Text("", 12.5, FontWeights.Normal, "PanelSub");
        title.TextTrimming = artist.TextTrimming = TextTrimming.CharacterEllipsis;
        names.Children.Add(title); names.Children.Add(artist);
        Grid.SetColumn(names, 1);
        head.Children.Add(names);
        body.Children.Add(head);

        // --- Sözler
        Grid.SetRow(lyricsArea, 1);
        linesPanel.RenderTransform = scroll;
        lyricsHost.Children.Add(linesPanel);
        // Üst ve alt kenarda hafif solma (dar bant, tamamen kaybolmaz: kenardaki satırlar da okunur)
        lyricsHost.OpacityMask = new LinearGradientBrush(new GradientStopCollection
        {
            new(Color.FromArgb(0x40, 0, 0, 0), 0), new(Colors.Black, 0.07), new(Colors.Black, 0.9), new(Color.FromArgb(0x40, 0, 0, 0), 1),
        }, new Point(0, 0), new Point(0, 1));
        lyricsHost.SizeChanged += (_, _) => { linesPanel.Width = lyricsHost.ActualWidth; ScrollToCurrent(false); };
        lyricsArea.Children.Add(lyricsHost);
        message = Text("", 13, FontWeights.SemiBold, "PanelSub");
        message.HorizontalAlignment = HorizontalAlignment.Center; message.VerticalAlignment = VerticalAlignment.Center;
        message.TextAlignment = TextAlignment.Center; message.TextWrapping = TextWrapping.Wrap;
        lyricsArea.Children.Add(message);
        body.Children.Add(lyricsArea);

        // --- İlerleme + kontroller
        var bottom = new StackPanel();
        Grid.SetRow(bottom, 2);
        var trackBg = new Border { CornerRadius = new CornerRadius(2) };
        trackBg.SetResourceReference(Border.BackgroundProperty, "Subtle");
        progressFill = new Border { CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
        progressFill.SetResourceReference(Border.BackgroundProperty, "PanelFg");
        progressTrack.Children.Add(trackBg); progressTrack.Children.Add(progressFill);
        progressTrack.SizeChanged += (_, _) => UpdateProgress();
        bottom.Children.Add(progressTrack);
        var times = new Grid { Margin = new Thickness(0, 3, 0, 0) };
        elapsed = Text("", 10, FontWeights.SemiBold, "PanelSub");
        remaining = Text("", 10, FontWeights.SemiBold, "PanelSub");
        remaining.HorizontalAlignment = HorizontalAlignment.Right;
        note = Text("", 10, FontWeights.SemiBold, "PanelSub");
        note.HorizontalAlignment = HorizontalAlignment.Center;
        note.Opacity = 0.8;
        times.Children.Add(elapsed); times.Children.Add(note); times.Children.Add(remaining);
        bottom.Children.Add(times);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, -6, 0, 0) };
        buttons.Children.Add(Button("", 15, () => session?.TrySkipPreviousAsync()));
        var play = Button("", 21, () => TogglePlay());
        playGlyph = (TextBlock)((Border)play).Child;
        buttons.Children.Add(play);
        buttons.Children.Add(Button("", 15, () => session?.TrySkipNextAsync()));
        bottom.Children.Add(buttons);
        controls = bottom;
        body.Children.Add(bottom);

        lineTimer.Tick += (_, _) => { lineTimer.Stop(); Sync(); };
        tick.Tick += (_, _) => { UpdateProgress(); if (!synced && lines.Count > 0 && ++tickCount % 4 == 0) ScrollPlain(); };
        Loaded += async (_, _) => { SetCompact(compact, false); await StartAsync(); };
        Unloaded += (_, _) => Stop();
        ShowIdle();
    }

    // ---------------------------------------------------------------- Yapı taşları
    static TextBlock Text(string s, double size, FontWeight weight, string fg = "PanelFg")
    {
        var t = new TextBlock { Text = s, FontSize = size, FontWeight = weight };
        t.SetResourceReference(TextBlock.ForegroundProperty, fg);
        return t;
    }

    static TextBlock Icon(string glyph, double size)
    {
        var t = new TextBlock { Text = glyph, FontSize = size, FontFamily = (FontFamily)Application.Current.Resources["IconFont"] };
        t.SetResourceReference(TextBlock.ForegroundProperty, "PanelFg");
        return t;
    }

    FrameworkElement Button(string glyph, double size, Func<object?> action)
    {
        var icon = Icon(glyph, size);
        icon.HorizontalAlignment = HorizontalAlignment.Center; icon.VerticalAlignment = VerticalAlignment.Center;
        var b = new Border { Width = 44, Height = 36, Background = Brushes.Transparent, Child = icon, Cursor = Cursors.Hand };
        b.MouseEnter += (_, _) => icon.Opacity = 0.65;
        b.MouseLeave += (_, _) => icon.Opacity = 1;
        b.MouseLeftButtonDown += (_, e) => e.Handled = true; // widget sürüklenmesin
        b.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            try { action(); } catch (Exception ex) { App.Log(ex); }
        };
        return b;
    }

    // ---------------------------------------------------------------- Medya oturumu
    async Task StartAsync()
    {
        if (Showcase.Active) { ShowDemo(); return; }
        try
        {
            manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            if (closed) return;
            manager.CurrentSessionChanged += OnSessionChanged;
            Attach(manager.GetCurrentSession());
        }
        catch (Exception ex) { App.Log(ex); ShowIdle(); }
    }

    void Stop()
    {
        closed = true;
        lineTimer.Stop(); tick.Stop();
        fetch?.Cancel();
        if (manager != null) manager.CurrentSessionChanged -= OnSessionChanged;
        Detach();
    }

    void OnSessionChanged(GlobalSystemMediaTransportControlsSessionManager m, CurrentSessionChangedEventArgs _) =>
        Dispatcher.BeginInvoke(() => { if (!closed) Attach(m.GetCurrentSession()); });

    void Attach(GlobalSystemMediaTransportControlsSession? s)
    {
        Detach();
        session = s;
        if (s == null) { ShowIdle(); return; }
        s.MediaPropertiesChanged += OnMedia;
        s.PlaybackInfoChanged += OnPlayback;
        s.TimelinePropertiesChanged += OnTimeline;
        _ = UpdateMediaAsync();
        UpdatePlayback();
        UpdateTimeline();
        WatchSpotifyTitle(s);
    }

    void Detach()
    {
        StopTitleWatch();
        if (session == null) return;
        session.MediaPropertiesChanged -= OnMedia;
        session.PlaybackInfoChanged -= OnPlayback;
        session.TimelinePropertiesChanged -= OnTimeline;
        session = null;
    }

    void OnMedia(GlobalSystemMediaTransportControlsSession s, MediaPropertiesChangedEventArgs e) =>
        Dispatcher.BeginInvoke(() => { if (s == session) _ = UpdateMediaAsync(); });
    void OnPlayback(GlobalSystemMediaTransportControlsSession s, PlaybackInfoChangedEventArgs _) =>
        Dispatcher.BeginInvoke(() => { if (s == session) UpdatePlayback(); });
    void OnTimeline(GlobalSystemMediaTransportControlsSession s, TimelinePropertiesChangedEventArgs _) =>
        Dispatcher.BeginInvoke(() => { if (s == session) UpdateTimeline(); });

    async Task UpdateMediaAsync()
    {
        var s = session;
        if (s == null) return;
        GlobalSystemMediaTransportControlsSessionMediaProperties p;
        try { p = await s.TryGetMediaPropertiesAsync(); }
        catch (Exception ex) { App.Log(ex); return; }
        if (s != session || closed) return;

        var (songTitle, songArtist) = CleanUp(p.Title ?? "", p.Artist ?? "");
        if (songTitle.Length == 0) { ShowIdle(); return; }
        string key = Key(songArtist, songTitle);
        // Spotify yeni şarkıyı pencere başlığında anında gösterir ama Windows'a geç bildirir: başlıktan bilinen
        // şarkıdan farklı (eski) bir bildirim gelirse yok say
        if (titleKey != null && key != titleKey && DateTime.UtcNow - titleAt < TimeSpan.FromSeconds(15)) return;
        smtcKey = key;
        title.Text = songTitle;
        artist.Text = songArtist.Length > 0 ? songArtist : p.AlbumTitle ?? "";
        controls.Visibility = Visibility.Visible;
        UpdateTimeline();
        await LoadArtAsync(p);
        if (s != session || closed) return;
        if (key == trackKey) return;
        trackKey = key;
        await LoadLyricsAsync(songArtist, songTitle, p.AlbumTitle ?? "");
    }

    static string Key(string artist, string title) => Lyrics.Norm(Lyrics.MainArtist(artist)) + "|" + Lyrics.Norm(Lyrics.SimplifyTitle(title));

    async Task LoadLyricsAsync(string songArtist, string songTitle, string album)
    {
        fetch?.Cancel();
        if (!cfg.ShowLyrics) { SetLyrics(new(), false, null); note.Text = ""; SetCompact(true); return; }
        // Boyut aranırken değişmez (bulunmazsa zıplamasın); küçükken not satırında yazar
        SetLyrics(new(), false, compact ? null : "Sözler aranıyor…");
        note.Text = compact ? "Sözler aranıyor…" : "";
        fetch = new CancellationTokenSource();
        var ct = fetch.Token;
        // Süre bilgisi medya özelliklerinden biraz sonra gelebilir: kısa bekle
        await Task.Delay(400);
        if (ct.IsCancellationRequested) return;
        var result = await Lyrics.GetAsync(songArtist, songTitle, album, duration, ct);
        if (result == null && !ct.IsCancellationRequested) // bağlantı hatası: bir kez daha dene
        {
            await Task.Delay(3000);
            if (ct.IsCancellationRequested) return;
            result = await Lyrics.GetAsync(songArtist, songTitle, album, duration, ct);
        }
        if (ct.IsCancellationRequested || closed) return;
        note.Text = "";
        if (result is { Synced.Count: > 0 }) SetLyrics(result.Synced, true, null);
        else if (result is { Plain.Count: > 0 }) SetLyrics(result.Plain.Select(l => (TimeSpan.Zero, l)).ToList(), false, null);
        else
        {
            // Söz yok: widget küçülür, sadece küçük bir not kalır
            SetLyrics(new(), false, null);
            note.Text = result?.Instrumental == true ? "♪ Enstrümantal" : "Söz bulunamadı";
            SetCompact(true);
            return;
        }
        SetCompact(false);
    }

    async Task LoadArtAsync(GlobalSystemMediaTransportControlsSessionMediaProperties p)
    {
        art.Source = null;
        artGlyph.Visibility = Visibility.Visible;
        tint.Background = null;
        if (p.Thumbnail == null) return;
        try
        {
            using var ras = await p.Thumbnail.OpenReadAsync();
            using var stream = ras.AsStreamForRead();
            var ms = new MemoryStream();
            await stream.CopyToAsync(ms);
            ms.Position = 0;
            var bmp = new BitmapImage();
            bmp.BeginInit(); bmp.CacheOption = BitmapCacheOption.OnLoad; bmp.DecodePixelWidth = 128; bmp.StreamSource = ms; bmp.EndInit();
            bmp.Freeze();
            art.Source = bmp;
            artGlyph.Visibility = Visibility.Collapsed;
            ApplyTint(bmp);
        }
        catch (Exception ex) { App.Log(ex); }
    }

    /// <summary>Arka plana kapağın baskın renginden hafif bir renk geçişi.</summary>
    void ApplyTint(BitmapSource bmp)
    {
        var small = new FormatConvertedBitmap(new TransformedBitmap(bmp, new ScaleTransform(16.0 / bmp.PixelWidth, 16.0 / bmp.PixelHeight)), PixelFormats.Bgra32, null, 0);
        var px = new byte[small.PixelWidth * small.PixelHeight * 4];
        small.CopyPixels(px, small.PixelWidth * 4, 0);
        double r = 0, g = 0, b = 0, wsum = 0;
        for (int i = 0; i < px.Length; i += 4)
        {
            double B = px[i], G = px[i + 1], R = px[i + 2];
            double max = Math.Max(R, Math.Max(G, B)), min = Math.Min(R, Math.Min(G, B));
            double w = 0.15 + (max - min) / 255.0 * (max / 255.0);   // doygun ve parlak renkler ağır basar
            r += R * w; g += G * w; b += B * w; wsum += w;
        }
        var c = Color.FromRgb((byte)(r / wsum), (byte)(g / wsum), (byte)(b / wsum));
        bool darkPalette = TryFindResource("PanelFg") is SolidColorBrush fg && fg.Color.R + fg.Color.G + fg.Color.B > 380;
        Color Shade(double k) => darkPalette
            ? Color.FromRgb((byte)(c.R * k), (byte)(c.G * k), (byte)(c.B * k))
            : Color.FromRgb((byte)(255 - (255 - c.R) * k), (byte)(255 - (255 - c.G) * k), (byte)(255 - (255 - c.B) * k));
        var top = Shade(0.75); var bottom = Shade(0.45);
        tint.Background = new LinearGradientBrush(
            new GradientStopCollection { new(Color.FromArgb(150, top.R, top.G, top.B), 0), new(Color.FromArgb(90, bottom.R, bottom.G, bottom.B), 1) },
            new Point(0, 0), new Point(1, 1));
    }

    // ---------------------------------------------------------------- Spotify pencere başlığı
    // Spotify çalan şarkıyı pencere başlığında ("Sanatçı - Şarkı") anında gösterir, durunca "Spotify Premium"
    // yazar; Windows'un medya bildirimini ise 10 sn'ye kadar geç gönderir. Başlık değişimi olayla izlenir (yoklama yok).
    string? titleKey, smtcKey;
    DateTime titleAt;
    IntPtr titleHook;
    WinEventProc? titleProc;
    delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc proc, uint pid, uint tid, uint flags);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    IntPtr spotifyWindow;

    void WatchSpotifyTitle(GlobalSystemMediaTransportControlsSession s)
    {
        StopTitleWatch();
        try
        {
            if (!s.SourceAppUserModelId.Contains("Spotify", StringComparison.OrdinalIgnoreCase)) return;
            var proc = System.Diagnostics.Process.GetProcessesByName("Spotify").FirstOrDefault(x => x.MainWindowHandle != IntPtr.Zero);
            if (proc == null) return;
            spotifyWindow = proc.MainWindowHandle;
            titleProc = (_, _, hwnd, obj, child, _, _) => { if (hwnd == spotifyWindow && obj == 0 && child == 0) OnSpotifyTitle(); };
            titleHook = SetWinEventHook(0x800C /*EVENT_OBJECT_NAMECHANGE*/, 0x800C, IntPtr.Zero, titleProc, (uint)proc.Id, 0, 0 /*OUTOFCONTEXT*/);
        }
        catch (Exception ex) { App.Log(ex); }
    }

    void StopTitleWatch()
    {
        if (titleHook != IntPtr.Zero) UnhookWinEvent(titleHook);
        titleHook = IntPtr.Zero; titleProc = null; titleKey = null; spotifyWindow = IntPtr.Zero;
    }

    void OnSpotifyTitle()
    {
        if (closed || session == null || !IsWindowVisible(spotifyWindow) && titleKey == null) return;
        var sb = new StringBuilder(512);
        GetWindowText(spotifyWindow, sb, sb.Capacity);
        string t = sb.ToString().Trim();
        if (t.Length == 0) return;
        int dash = t.IndexOf(" - ", StringComparison.Ordinal);
        if (dash <= 0)
        {
            // "Spotify Premium" / "Spotify Free": duraklatıldı
            if (!t.StartsWith("Spotify", StringComparison.OrdinalIgnoreCase) || !playing) return;
            Freeze(); playing = false;
            wanted = false; wantedUntil = DateTime.UtcNow.AddSeconds(15);
            playGlyph.Text = "\uE768";
            Sync();
            return;
        }
        var (songTitle, songArtist) = CleanUp(t[(dash + 3)..], t[..dash]);
        string key = Key(songArtist, songTitle);
        titleKey = key; titleAt = DateTime.UtcNow;
        if (key != trackKey)
        {
            // Yeni şarkı: hemen göster, başa al, sözleri aramaya başla (kapak Windows'un bildirimiyle gelir)
            title.Text = songTitle; artist.Text = songArtist;
            art.Source = null; artGlyph.Visibility = Visibility.Visible; tint.Background = null;
            controls.Visibility = Visibility.Visible;
            position = TimeSpan.Zero; positionAt = DateTime.UtcNow; duration = TimeSpan.Zero;
            playing = true; wanted = true; wantedUntil = DateTime.UtcNow.AddSeconds(15);
            playGlyph.Text = "\uE769";
            trackKey = key;
            Sync();
            _ = LoadLyricsAsync(songArtist, songTitle, "");
        }
        else if (!playing)
        {
            Freeze(); playing = true;
            wanted = true; wantedUntil = DateTime.UtcNow.AddSeconds(15);
            playGlyph.Text = "\uE769";
            Sync();
        }
    }

    // Spotify gibi uygulamalar durumu (çalıyor/durdu) 10 sn'ye kadar geç bildirir; komut ise ~250 ms'de uygulanır.
    // Bu yüzden düğmeye basınca widget hemen tepki verir; o arada gelen eski durum bildirimleri yok sayılır.
    bool? wanted;
    DateTime wantedUntil;

    object? TogglePlay()
    {
        if (session == null) return null;
        Freeze();
        playing = !playing;
        wanted = playing;
        wantedUntil = DateTime.UtcNow.AddSeconds(15);
        playGlyph.Text = playing ? "" : "";
        Sync();
        return playing ? session.TryPlayAsync() : session.TryPauseAsync();
    }

    void UpdatePlayback()
    {
        var info = session?.GetPlaybackInfo();
        if (info == null) return;
        bool reported = info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        if (wanted is bool w && DateTime.UtcNow < wantedUntil)
        {
            if (reported != w) return;  // henüz eski durum
            wanted = null;
            if (reported == playing) return; // zaten gösteriliyor; konumu bozma
        }
        wanted = null;
        Freeze();
        playing = reported;
        rate = info.PlaybackRate is double r && r > 0 ? r : 1;
        playGlyph.Text = playing ? "" : "";
        Sync();
    }

    void UpdateTimeline()
    {
        var t = session?.GetTimelineProperties();
        if (t == null) return;
        if (wanted != null && DateTime.UtcNow < wantedUntil) return; // geç gelen konum, durdurulan yeri geri sardırmasın
        if (titleKey != null && smtcKey != titleKey && DateTime.UtcNow - titleAt < TimeSpan.FromSeconds(15)) return;
        position = t.Position;
        duration = t.EndTime - t.StartTime;
        var at = t.LastUpdatedTime.UtcDateTime;
        positionAt = at.Year < 2000 || at > DateTime.UtcNow ? DateTime.UtcNow : at;
        Sync();
    }

    /// <summary>Durduruldu/hız değişti: tahmini konumu sabitle.</summary>
    void Freeze()
    {
        position = Now; positionAt = DateTime.UtcNow;
    }

    TimeSpan Now
    {
        get
        {
            var p = playing ? position + TimeSpan.FromTicks((long)((DateTime.UtcNow - positionAt).Ticks * rate)) : position;
            if (duration > TimeSpan.Zero && p > duration) p = duration;
            return p < TimeSpan.Zero ? TimeSpan.Zero : p;
        }
    }

    // ---------------------------------------------------------------- Sözler
    void SetLyrics(List<(TimeSpan, string)> list, bool isSynced, string? note)
    {
        lines = list; synced = isSynced; current = -1;
        linesPanel.Children.Clear();
        scroll.BeginAnimation(TranslateTransform.YProperty, null);
        scroll.Y = 0;
        foreach (var (_, text) in lines)
        {
            var t = Text(text.Length == 0 ? "♪" : text, synced ? 19 : 15, synced ? FontWeights.Bold : FontWeights.SemiBold);
            t.TextWrapping = TextWrapping.Wrap;
            t.Margin = new Thickness(0, 0, 0, synced ? 10 : 6);
            t.Opacity = synced ? 0.5 : 0.9;
            linesPanel.Children.Add(t);
        }
        message.Text = note ?? "";
        message.Visibility = note != null ? Visibility.Visible : Visibility.Collapsed;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { Sync(); if (!synced) ScrollPlain(); });
    }

    /// <summary>O anki satırı bulur, gerekiyorsa kaydırır ve bir sonraki satırın zamanına zamanlayıcı kurar.</summary>
    void Sync()
    {
        lineTimer.Stop();
        if (playing && session != null) { if (!tick.IsEnabled) tick.Start(); } else tick.Stop();
        UpdateProgress();
        if (!synced || lines.Count == 0) return;

        var now = Now + TimeSpan.FromMilliseconds(150); // satır, sesle aynı anda değişsin
        int idx = -1;
        for (int i = 0; i < lines.Count && lines[i].At <= now; i++) idx = i;
        // Şarkının girişinde (ilk söz gelmeden) her şey sönük kalmasın: ilk satır baştan parlak görünür
        if (Math.Max(0, idx) != current) SetCurrent(Math.Max(0, idx));
        if (playing && idx + 1 < lines.Count)
        {
            var wait = TimeSpan.FromTicks((long)((lines[idx + 1].At - now).Ticks / rate));
            lineTimer.Interval = wait < TimeSpan.FromMilliseconds(30) ? TimeSpan.FromMilliseconds(30) : wait;
            lineTimer.Start();
        }
    }

    void SetCurrent(int idx)
    {
        var dur = TimeSpan.FromMilliseconds(260);
        if (current >= 0 && current < linesPanel.Children.Count)
            linesPanel.Children[current].BeginAnimation(OpacityProperty, new DoubleAnimation(0.5, dur));
        current = idx;
        if (current >= 0 && current < linesPanel.Children.Count)
            linesPanel.Children[current].BeginAnimation(OpacityProperty, new DoubleAnimation(1, dur));
        ScrollToCurrent(true);
    }

    void ScrollToCurrent(bool animate)
    {
        if (!synced || linesPanel.Children.Count == 0 || lyricsHost.ActualHeight <= 0) return;
        double anchor = lyricsHost.ActualHeight * 0.3;
        double y = 0;
        if (current >= 0 && current < linesPanel.Children.Count)
            y = ((FrameworkElement)linesPanel.Children[current]).TranslatePoint(new Point(0, 0), linesPanel).Y;
        ScrollTo(anchor - y, animate ? 520 : 0);
    }

    /// <summary>Zaman bilgisi olmayan sözler: şarkının ilerleyişine göre yavaşça kaydır.</summary>
    void ScrollPlain()
    {
        if (synced || lines.Count == 0 || lyricsHost.ActualHeight <= 0) return;
        double overflow = Math.Max(0, linesPanel.ActualHeight - lyricsHost.ActualHeight * 0.75);
        double frac = duration > TimeSpan.Zero ? Now / duration : 0;
        ScrollTo(lyricsHost.ActualHeight * 0.1 - overflow * frac, 900);
    }

    void ScrollTo(double y, int ms)
    {
        if (ms == 0) { scroll.BeginAnimation(TranslateTransform.YProperty, null); scroll.Y = y; return; }
        scroll.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(y, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } });
    }

    void UpdateProgress()
    {
        bool has = duration > TimeSpan.FromSeconds(1);
        progressTrack.Visibility = has ? Visibility.Visible : Visibility.Hidden;
        if (!has) { elapsed.Text = remaining.Text = ""; return; }
        var now = Now;
        progressFill.Width = progressTrack.ActualWidth * Math.Clamp(now / duration, 0, 1);
        elapsed.Text = Format(now);
        remaining.Text = "-" + Format(duration - now);
    }

    static string Format(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : $"{(int)t.TotalMinutes}:{t.Seconds:00}";

    void ShowIdle()
    {
        trackKey = null;
        title.Text = "Şimdi Çalıyor";
        artist.Text = "Bir şey çalmıyor";
        art.Source = null; artGlyph.Visibility = Visibility.Visible; tint.Background = null;
        playing = false; duration = TimeSpan.Zero;
        controls.Visibility = Visibility.Hidden;
        note.Text = "";
        SetLyrics(new(), false, null);
        SetCompact(true);
    }

    /// <summary>Sözler açık/kapalı (sağ tık menüsü). Kapalıyken söz aranmaz, widget küçük kalır.</summary>
    public void SetLyricsEnabled(bool on)
    {
        cfg.ShowLyrics = on;
        App.Config.Save();
        trackKey = null;
        if (session != null) _ = UpdateMediaAsync();
        else if (!on) SetCompact(true);
    }

    /// <summary>Sözler yokken widget sadece şarkı + kontroller kadar yer kaplar (yüksekliği yumuşakça değişir).</summary>
    void SetCompact(bool on, bool animate = true)
    {
        bool changed = on != compact;
        compact = on;
        lyricsArea.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        if (Window.GetWindow(this) is not WidgetWindow w) return; // Bildirim Merkezi'ndeyken pencereyi boyutlandırma
        double h = on ? CompactHeight : FullHeight;
        if (!animate || !changed || !w.IsLoaded) { w.BeginAnimation(Window.HeightProperty, null); w.Height = h; return; }
        w.BeginAnimation(Window.HeightProperty, new DoubleAnimation(h, TimeSpan.FromMilliseconds(280))
        { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } });
    }

    /// <summary>README görselleri için örnek şarkı (sözler bu proje için yazıldı).</summary>
    void ShowDemo()
    {
        title.Text = "Gece Yolu";
        artist.Text = "Mavi Saat";
        var w = new WriteableBitmap(64, 64, 96, 96, PixelFormats.Bgra32, null);
        var px = new byte[64 * 64 * 4];
        for (int y = 0; y < 64; y++)
            for (int x = 0; x < 64; x++)
            {
                double t = (x + y) / 126.0;
                int i = (y * 64 + x) * 4;
                px[i] = (byte)(200 - 80 * t); px[i + 1] = (byte)(60 + 40 * t); px[i + 2] = (byte)(110 + 140 * t); px[i + 3] = 255;
            }
        w.WritePixels(new Int32Rect(0, 0, 64, 64), px, 64 * 4, 0);
        w.Freeze();
        art.Source = w; artGlyph.Visibility = Visibility.Collapsed;
        ApplyTint(w);
        duration = TimeSpan.FromSeconds(214); position = TimeSpan.FromSeconds(71); playing = false;
        controls.Visibility = Visibility.Visible;
        SetCompact(false, false);
        playGlyph.Text = "";
        var demo = new[] { "Şehrin ışıkları yavaşça söner", "Radyoda eski bir şarkı çalar", "Camdan yansıyan yüzüm gülümser",
                           "Bu gece yol bizim, durmak yok", "Rüzgâr saçlarımda, aklım sende", "Sabah olmadan eve varırız" };
        SetLyrics(demo.Select((l, i) => (TimeSpan.FromSeconds(52 + i * 7), l)).ToList(), true, null);
    }

    // ---------------------------------------------------------------- Başlık temizleme
    static readonly Regex Noise = new(@"\s*[\(\[][^\)\]]*(official|video|lyric|audio|visualizer|remaster|hd|4k|mv|clip|klip|sözleri)[^\)\]]*[\)\]]",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>"Sanatçı - Şarkı (Official Video)" gibi tarayıcı başlıklarını ayırır, gürültüyü atar.</summary>
    internal static (string Title, string Artist) CleanUp(string title, string artist)
    {
        title = Noise.Replace(title, "").Trim();
        artist = Regex.Replace(artist, @"\s*-\s*Topic$|VEVO$", "", RegexOptions.IgnoreCase).Trim();
        int dash = title.IndexOf(" - ", StringComparison.Ordinal);
        if (dash > 0 && (artist.Length == 0 || title.StartsWith(artist, StringComparison.OrdinalIgnoreCase) || !LooksLikeArtist(artist)))
        {
            artist = title[..dash].Trim();
            title = title[(dash + 3)..].Trim();
        }
        title = Regex.Replace(title, @"\s*-\s*(\d{4}\s*)?remaster(ed)?.*$", "", RegexOptions.IgnoreCase).Trim();
        return (title, artist);
    }

    // Tarayıcıda "sanatçı" alanı çoğu zaman kanal adıdır; "… Records/Music/TV" gibi adlar sanatçı sayılmaz.
    static bool LooksLikeArtist(string s) => !Regex.IsMatch(s, @"\b(records|music|müzik|tv|official|channel)\b", RegexOptions.IgnoreCase);
}

/// <summary>LRCLIB istemcisi + diskte önbellek.</summary>
internal static class Lyrics
{
    public sealed record Result(List<(TimeSpan At, string Text)> Synced, List<string> Plain, bool Instrumental);

    static readonly HttpClient http = CreateClient();
    static HttpClient CreateClient()
    {
        var h = new HttpClient { BaseAddress = new Uri("https://lrclib.net/"), Timeout = TimeSpan.FromSeconds(12) };
        // LRCLIB istemcilerden uygulama adı ve bağlantısı istiyor
        h.DefaultRequestHeaders.UserAgent.ParseAdd($"MacStyle/{Updater.Current.ToString(3)} (+https://github.com/{Updater.Repo})");
        return h;
    }

    static string CacheDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MacStyle", "lyrics");

    public static async Task<Result?> GetAsync(string artist, string title, string album, TimeSpan duration, CancellationToken ct)
    {
        string key = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(("v2|" + artist + "|" + title).ToLowerInvariant())))[..16];
        string file = Path.Combine(CacheDir, key + ".json");
        try
        {
            if (File.Exists(file))
            {
                // Bulunamayan şarkılar 3 gün sonra tekrar sorulur (veritabanı büyüyor)
                bool miss = new FileInfo(file).Length < 64;
                if (!miss || DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < TimeSpan.FromDays(3))
                    return Parse(await File.ReadAllTextAsync(file, ct));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { App.Log(ex); }

        string? json = null, fallback = null;
        try
        {
            string cleanTitle = SimplifyTitle(title);
            string mainArtist = MainArtist(artist);
            int secs = (int)Math.Round(duration.TotalSeconds);

            // 1) Tam eşleşme (LRCLIB süreyi ±2 sn toleransla eşler)
            if (mainArtist.Length > 0)
                foreach (var t in new[] { title, cleanTitle }.Distinct())
                {
                    var q = $"api/get?artist_name={E(mainArtist)}&track_name={E(t)}" + (secs > 0 ? $"&duration={secs}" : "");
                    using var res = await http.GetAsync(q, ct);
                    if (!res.IsSuccessStatusCode) continue;
                    var j = await res.Content.ReadAsStringAsync(ct);
                    // Zamansız sözler son çare: önce zamanlı bir kaydı ara
                    if (HasSynced(j)) { json = j; break; }
                    fallback ??= j;
                }

            // 2) Arama: alanlara göre, sonra serbest metinle; adı ve süresi en uygun olanı seç
            var searches = new List<string>();
            if (mainArtist.Length > 0) searches.Add($"api/search?track_name={E(cleanTitle)}&artist_name={E(mainArtist)}");
            searches.Add($"api/search?q={E((mainArtist + " " + cleanTitle).Trim())}");
            if (mainArtist.Length == 0 && album.Length > 0) searches.Add($"api/search?q={E(album + " " + cleanTitle)}");
            searches.Add($"api/search?track_name={E(cleanTitle)}");
            foreach (var s in searches.Distinct())
            {
                if (json != null) break;
                using var res = await http.GetAsync(s, ct);
                if (!res.IsSuccessStatusCode) continue;
                using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
                if (doc.RootElement.ValueKind != JsonValueKind.Array) continue;
                bool titleOnly = s.StartsWith("api/search?track_name=", StringComparison.Ordinal) && !s.Contains("&artist_name=");
                JsonElement? best = null; double bestScore = double.MaxValue;
                foreach (var e in doc.RootElement.EnumerateArray())
                {
                    string tn = e.TryGetProperty("trackName", out var tv) ? tv.GetString() ?? "" : "";
                    string an = e.TryGetProperty("artistName", out var av) ? av.GetString() ?? "" : "";
                    if (!SameText(tn, cleanTitle)) continue;
                    bool artistOk = mainArtist.Length == 0 || Contains(an, mainArtist) || Contains(mainArtist, an) || Contains(artist, an);
                    // Sadece şarkı adıyla aranınca sanatçı tutmalı (yoksa başka şarkının sözleri gelir)
                    if (titleOnly && mainArtist.Length > 0 && !artistOk) continue;
                    double d = e.TryGetProperty("duration", out var du) && du.TryGetDouble(out var dv) && secs > 0 ? Math.Abs(dv - secs) : 0;
                    if (secs > 0 && d > 10) continue;
                    bool hasSynced = e.TryGetProperty("syncedLyrics", out var sl) && sl.ValueKind == JsonValueKind.String;
                    bool hasPlain = e.TryGetProperty("plainLyrics", out var pl) && pl.ValueKind == JsonValueKind.String;
                    bool instr = e.TryGetProperty("instrumental", out var ins) && ins.ValueKind == JsonValueKind.True;
                    if (!hasSynced && !hasPlain && !instr) continue;
                    double score = d + (hasSynced ? 0 : 50) + (artistOk ? 0 : 30);
                    if (score < bestScore) { bestScore = score; best = e.Clone(); }
                }
                if (best is { } b && (fallback == null || HasSynced(b.GetRawText()))) json = b.GetRawText();
            }
            json ??= fallback;
        }
        catch (OperationCanceledException) { return null; }
        catch (Exception ex) { App.Log(ex); return null; } // bağlantı yok: önbelleğe "yok" yazma

        try
        {
            Directory.CreateDirectory(CacheDir);
            await File.WriteAllTextAsync(file, json ?? "{}", CancellationToken.None);
        }
        catch (Exception ex) { App.Log(ex); }
        return json == null ? null : Parse(json);
    }

    static string E(string s) => Uri.EscapeDataString(s);

    static bool HasSynced(string json)
    {
        using var d = JsonDocument.Parse(json);
        return d.RootElement.ValueKind == JsonValueKind.Object && d.RootElement.TryGetProperty("syncedLyrics", out var s) && s.ValueKind == JsonValueKind.String;
    }

    /// <summary>"Şarkı (feat. X) - 2011 Remaster" → "Şarkı"</summary>
    internal static string SimplifyTitle(string original)
    {
        string t = original;
        t = Regex.Replace(t, @"\s*[\(\[][^\)\]]*[\)\]]", "");
        t = Regex.Replace(t, @"\s+(feat\.?|ft\.?|featuring)\s+.*$", "", RegexOptions.IgnoreCase);
        t = Regex.Replace(t, @"\s+-\s+.*\b(remaster(ed)?|live|version|versiyon|edit|mix|remix|mono|stereo|acoustic|akustik|from|canlı)\b.*$", "", RegexOptions.IgnoreCase);
        t = t.Trim();
        return t.Length > 0 ? t : original.Trim();
    }

    /// <summary>"A, B &amp; C" / "A feat. B" / "A x B" → "A"</summary>
    internal static string MainArtist(string a)
    {
        var parts = Regex.Split(a, @"\s*(?:,|;|&|\s+x\s+|\s+feat\.?\s+|\s+ft\.?\s+|\s+ve\s+|\s+and\s+)\s*", RegexOptions.IgnoreCase);
        return parts.Length > 0 ? parts[0].Trim() : a.Trim();
    }

    /// <summary>Büyük/küçük harf, Türkçe harf ve noktalama farklarını yok sayan karşılaştırma için sadeleştirme.</summary>
    internal static string Norm(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            char c = ch switch { 'ı' or 'İ' or 'I' => 'i', _ => char.ToLowerInvariant(ch) };
            if (char.IsLetterOrDigit(c)) sb.Append(c);
        }
        return sb.ToString();
    }

    static bool Contains(string a, string b)
    {
        string x = Norm(a), y = Norm(b);
        return y.Length > 0 && x.Contains(y, StringComparison.Ordinal);
    }

    /// <summary>Aynı şarkı adı mı? (biri diğerinin sadeleştirilmiş hâli olabilir)</summary>
    static bool SameText(string found, string wanted)
    {
        string x = Norm(SimplifyTitle(found)), y = Norm(wanted);
        if (x.Length == 0 || y.Length == 0) return false;
        return x == y || x.StartsWith(y, StringComparison.Ordinal) || y.StartsWith(x, StringComparison.Ordinal) && x.Length >= 4;
    }

    static readonly Regex Stamp = new(@"\[(\d+):(\d+(?:[.:]\d+)?)\]", RegexOptions.Compiled);

    static Result? Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        if (r.ValueKind != JsonValueKind.Object) return null;
        bool instrumental = r.TryGetProperty("instrumental", out var ins) && ins.ValueKind == JsonValueKind.True;
        var synced = new List<(TimeSpan, string)>();
        if (r.TryGetProperty("syncedLyrics", out var s) && s.ValueKind == JsonValueKind.String)
            foreach (var raw in s.GetString()!.Split('\n'))
            {
                var ms = Stamp.Matches(raw);
                if (ms.Count == 0) continue;
                string text = raw[(ms[^1].Index + ms[^1].Length)..].Trim();
                foreach (Match m in ms)
                {
                    double sec = double.Parse(m.Groups[2].Value.Replace(':', '.'), CultureInfo.InvariantCulture);
                    synced.Add((TimeSpan.FromMinutes(int.Parse(m.Groups[1].Value)) + TimeSpan.FromSeconds(sec), text));
                }
            }
        synced.Sort((a, b) => a.Item1.CompareTo(b.Item1));
        // Baştaki ve arka arkaya boş satırları sadeleştir
        var cleaned = new List<(TimeSpan, string)>();
        foreach (var l in synced)
            if (l.Item2.Length > 0 || cleaned.Count > 0 && cleaned[^1].Item2.Length > 0) cleaned.Add(l);
        var plain = new List<string>();
        if (r.TryGetProperty("plainLyrics", out var p) && p.ValueKind == JsonValueKind.String)
            plain = p.GetString()!.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        return new Result(cleaned, plain, instrumental);
    }
}
