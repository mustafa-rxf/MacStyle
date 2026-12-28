using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static MacStyle.Native;

namespace MacStyle;

/// <summary>
/// Geliştirme aracı: README görselleri (--showcase &lt;klasör&gt; &lt;duvar-kağıdı.png&gt;).
/// Gerçek arayüzü kullanıcının ekranı yerine verilen duvar kağıdının üstünde çizer:
///  • cam efektleri ekrandan değil duvar kağıdından hesaplanır,
///  • pencereler DWM ile gizlenir (ekranda hiç görünmez), Dock/menü çubuğu ekranda yer ayırmaz,
///  • Wi-Fi adları örnek veridir, ayar dosyasına hiçbir şey yazılmaz.
/// Her pencere ayrı çizilip duvar kağıdına konur; sahneler tam ekran PNG olarak kaydedilir.
/// </summary>
internal static class Showcase
{
    public static bool Active { get; internal set; }
    public const string WifiName = "Home";

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);

    /// <summary>Pencereyi ekranda göstermeden çalıştırır (DWMWA_CLOAK).</summary>
    public static void Cloak(IntPtr hwnd)
    {
        int on = 1;
        DwmSetWindowAttribute(hwnd, 13 /*DWMWA_CLOAK*/, ref on, 4);
    }

    sealed record Layer(string Name, BitmapSource Bmp, int X, int Y);

    public static async Task Run(string dir, string wallpaperFile)
    {
        var log = new System.Text.StringBuilder();
        try
        {
            Active = true;
            AppBar.Disabled = true;
            PopupPanel.TestMode = true;
            Directory.CreateDirectory(dir);
            typeof(App).GetProperty(nameof(App.Config))!.SetValue(null, Config.Load());
            double icon = Math.Clamp(App.Config.IconSize, 24, 96);
            var res = Application.Current.Resources;
            res["IconSize"] = icon; res["ItemWidth"] = icon + 8; res["DockHeight"] = icon + 17; res["SeparatorHeight"] = icon * 0.75;

            int sw = GetSystemMetrics(SM_CXSCREEN), sh = GetSystemMetrics(SM_CYSCREEN);
            var wall = LoadWallpaper(wallpaperFile, sw, sh);
            var px = new byte[sw * sh * 4];
            wall.CopyPixels(px, sw * 4, 0);
            Backdrop.FakeScreen = (px, sw, sh);

            // Menü çubuğu + Dock
            var bar = new MenuBarWindow();
            bar.Show();
            var dock = new DockWindow();
            dock.Show();
            await Task.Delay(2500); // simgeler yüklensin
            dock.ShowcaseReveal();
            bar.AppName.Text = "Masaüstü";
            await Task.Delay(900);
            Widgets.RefreshWallpaper(); // çubuğun gölgelenmesi duvar kağıdına göre
            await Task.Delay(200);
            var barL = Snap("menubar", bar);
            var dockL = Snap("dock", dock);

            // Widget'lar (sol üst)
            Widgets.RefreshWallpaper();
            var widgetLayers = new List<Layer>();
            double wx = 36, wy = 58, rowH = 0;
            foreach (var (type, _) in Widgets.Types)
            {
                var size = WidgetWindow.SizeOf(type);
                if (wx + size.Width > 520) { wx = 36; wy += rowH + 18; rowH = 0; }
                var ww = new WidgetWindow(new WidgetConfig { Type = type, X = wx, Y = wy, Text = "Sunumu bitir\nSpor 18:00\nKitap oku" }, false);
                ww.Show();
                await Task.Delay(1200);
                widgetLayers.Add(Snap("widget-" + type, ww));
                ww.Close();
                wx += size.Width + 18; rowH = Math.Max(rowH, size.Height);
            }

            // Paneller (her biri gerçek yerinde açılır, cam duvar kağıdından)
            ControlCenterWindow? cc = null; WifiWindow? wifi = null; BatteryWindow? battery = null; CalendarWindow? calendar = null; SearchWindow? search = null;
            PopupPanel.Toggle(ref cc, () => new ControlCenterWindow(false));
            await Task.Delay(2500);
            var ccL = Snap("control-center", cc!);
            PopupPanel.HideNow(cc!);

            PopupPanel.Toggle(ref wifi, () => new WifiWindow());
            await Task.Delay(2500);
            var wifiL = Snap("wifi", wifi!);
            PopupPanel.HideNow(wifi!);

            PopupPanel.Toggle(ref battery, () => new BatteryWindow());
            await Task.Delay(2500);
            var batteryL = Snap("battery", battery!);
            PopupPanel.HideNow(battery!);

            PopupPanel.Toggle(ref calendar, () => new CalendarWindow());
            await Task.Delay(1500);
            var calendarL = Snap("calendar", calendar!);
            PopupPanel.HideNow(calendar!);

            await SearchIndex.EnsureLoaded();
            PopupPanel.Toggle(ref search, () => new SearchWindow());
            await Task.Delay(900);
            search!.Query.Text = Environment.GetEnvironmentVariable("MACSTYLE_SHOWCASE_QUERY") ?? "s";
            await Task.Delay(2500); // sonuç simgeleri
            var searchL = Snap("search", search);
            PopupPanel.HideNow(search);

            SpeedWindow? speed = null;
            PopupPanel.Toggle(ref speed, () => new SpeedWindow());
            await Task.Delay(1500);
            var speedL = Snap("speed", speed!);
            PopupPanel.HideNow(speed!);

            MainMenuWindow? main = null;
            var mainL = new List<(string, Layer)>();
            PopupPanel.Toggle(ref main, () => new MainMenuWindow());
            await Task.Delay(1200);
            foreach (var name in new[] { "home", "wallpapers", "widgets", "settings", "focus", "corners" })
            {
                main!.ShowPage(name);
                await Task.Delay(1500);
                mainL.Add((name, Snap("menu-" + name, main)));
            }
            PopupPanel.HideNow(main!);

            foreach (var t in new[] { "https://github.com/mustafa-rxf/MacStyle", "Toplantı yarın 14:00'te, sunumu getirmeyi unutma.", "Merhaba" }) ClipboardHistory.Add(new ClipboardHistory.Entry(t, null, null, DateTime.Now));
            App.Config.FocusMode = "work"; App.Config.FocusUntil = DateTime.Today.AddHours(23);
            ClipboardWindow? clip = null; FocusWindow? focus = null;
            PopupPanel.Toggle(ref clip, () => new ClipboardWindow());
            await Task.Delay(1000);
            mainL.Add(("clipboard", Snap("clipboard", clip!)));
            PopupPanel.HideNow(clip!);
            PopupPanel.Toggle(ref focus, () => new FocusWindow());
            await Task.Delay(1000);
            mainL.Add(("focuspanel", Snap("focuspanel", focus!)));
            PopupPanel.HideNow(focus!);
            string fakeBin = Path.Combine(dir, "cop");
            SelfTest.FakeTrash(fakeBin, @"C:\Users\Ornek\Desktop", ("Tatil planı.txt", null), ("Kıyı.jpg", wallpaperFile), ("Eski proje", null), ("sunum.pptx", null), ("Notlar.docx", null), ("arşiv.zip", null));
            TrashBin.TestRoot = fakeBin;
            TrashWindow? trash = null;
            PopupPanel.DockAnchor = new Point(995, 838);
            PopupPanel.Toggle(ref trash, () => new TrashWindow());
            await Task.Delay(1200);
            mainL.Add(("trash", Snap("trash", trash!)));
            PopupPanel.HideNow(trash!);
            TrashBin.TestRoot = null; Directory.Delete(fakeBin, true);
            var look = new QuickLookWindow();
            look.Load(Path.GetFullPath(wallpaperFile));
            await Task.Delay(1500);
            mainL.Add(("quicklook", Snap("quicklook", look)));
            look.Close();
            var mission = MissionControl.ForShowcase();
            await Task.Delay(1500);
            Save(Path.Combine(dir, "mission.png"), wall, new[] { Snap("mission", mission) });
            mission.Close();

            Layer? switcherL = null;
            var apps = WindowTracker.Enumerate();
            if (apps.Count > 1)
            {
                var switcher = new AppSwitcherWindow(apps, 1);
                switcher.Show();
                await Task.Delay(2000);
                switcherL = Snap("switcher", switcher);
                switcher.Close();
            }

            // Sahneler
            Save(Path.Combine(dir, "hero.png"), wall, widgetLayers.Concat(new[] { dockL, barL, ccL }));
            Save(Path.Combine(dir, "wifi.png"), wall, new[] { dockL, barL, wifiL });
            Save(Path.Combine(dir, "battery.png"), wall, new[] { dockL, barL, batteryL });
            Save(Path.Combine(dir, "calendar.png"), wall, new[] { dockL, barL, calendarL });
            Save(Path.Combine(dir, "search.png"), wall, new[] { dockL, barL, searchL });
            foreach (var (name, l) in mainL) Save(Path.Combine(dir, "menu-" + name + ".png"), wall, new[] { dockL, barL, l });
            Save(Path.Combine(dir, "speed.png"), wall, new[] { dockL, barL, speedL });
            if (switcherL != null) Save(Path.Combine(dir, "switcher.png"), wall, new[] { dockL, barL, switcherL });
            Save(Path.Combine(dir, "widgets.png"), wall, widgetLayers.Concat(new[] { dockL, barL }));

            // Kırpma için konumlar (fiziksel piksel)
            foreach (var l in new[] { barL, dockL, ccL, wifiL, batteryL, calendarL, searchL }.Concat(widgetLayers).Append(switcherL))
                if (l != null) log.AppendLine($"{l.Name} {l.X} {l.Y} {l.Bmp.PixelWidth} {l.Bmp.PixelHeight}");
            File.WriteAllText(Path.Combine(dir, "layers.txt"), log.ToString());
        }
        catch (Exception ex) { File.WriteAllText(Path.Combine(dir, "showcase-error.txt"), log + "\n" + ex); }
        Application.Current.Shutdown();
    }

    /// <summary>Dinamik Ada'nın bütün hâlleri tek resimde (ekranda görünmez) + sayaç, indirme adı ve boyut denetimleri.</summary>
    public static async Task RunIsland(string dir, string wallpaperFile)
    {
        var log = new System.Text.StringBuilder();
        try
        {
            Active = true; AppBar.Disabled = true; PopupPanel.TestMode = true;
            Directory.CreateDirectory(dir);
            typeof(App).GetProperty(nameof(App.Config))!.SetValue(null, new Config());
            int sw = GetSystemMetrics(SM_CXSCREEN), sh = GetSystemMetrics(SM_CYSCREEN);
            var wall = LoadWallpaper(wallpaperFile, sw, sh);
            var px = new byte[sw * sh * 4]; wall.CopyPixels(px, sw * 4, 0); Backdrop.FakeScreen = (px, sw, sh);
            var bar = new MenuBarWindow(); bar.Show();
            var isl = new IslandWindow { Owner = bar }; isl.Show();
            await Task.Delay(900);
            var barL = Snap("bar", bar);
            var shots = new List<Layer>();
            async Task Shot(string name) { await Task.Delay(750); shots.Add(Snap(name, isl)); log.AppendLine($"{name}: {isl.Shown} {isl.PillSize.Width:0}x{isl.PillSize.Height:0}"); }
            void Check(string name, bool ok, string detail = "") => log.AppendLine($"{(ok ? "OK  " : "HATA")} {name} {detail}");

            await Shot("bos"); isl.Demo("card"); await Shot("bos-acik"); isl.Demo("close");
            var cover = LoadWallpaper(Path.Combine(AppContext.BaseDirectory, "Wallpapers", "kiyi-dalgasi.jpg"), 128, 128);
            isl.Media.Demo("Gece Yolculuğu", "Örnek Sanatçı", cover, TimeSpan.FromSeconds(83), TimeSpan.FromSeconds(214));
            await Shot("sarki"); Check("şarkı küçük hap", isl.Shown == "music");
            isl.Demo("card"); await Shot("sarki-acik"); isl.Demo("close");
            isl.Demo("timer"); await Shot("sayac"); Check("sayaç öne geçer", isl.Shown == "timer");
            isl.Demo("card"); await Shot("sayac-acik"); isl.Demo("close");
            isl.Demo("focus"); await Shot("odak"); isl.Demo("clear");
            isl.Demo("charge"); await Shot("sarj"); isl.Demo("clear");
            isl.Notification(new NotificationItem(1, "Mesajlar", null, "Örnek Kişi", "Akşam projeyi konuşalım mı? Sunumun son hâlini de gönderirsen iyi olur, bakıp dönerim sana.", DateTimeOffset.Now, null));
            await Shot("bildirim"); isl.Demo("clear");

            // İndirme: kendi klasöründe yarım dosya büyür, sonra gerçek adına döner
            string tmp = Path.Combine(dir, "indirme-testi"); Directory.CreateDirectory(tmp);
            string part = Path.Combine(tmp, "sunum.zip.crdownload"), done = Path.Combine(tmp, "sunum.zip");
            File.Delete(done); isl.Downloads.Start(tmp);
            await File.WriteAllBytesAsync(part, new byte[3_500_000]);
            await Shot("indirme"); Check("indirme yakalandı", isl.Shown == "download", isl.Downloads.Current?.ToString() ?? "yok");
            File.Move(part, done); await Shot("indirildi"); Check("biten indirme uyarısı", isl.Shown == "alert" && !isl.Downloads.Any);
            isl.Demo("clear"); File.Delete(done);

            var t = new IslandTimer(); t.Start(TimeSpan.FromSeconds(2)); await Task.Delay(500); t.TogglePause(); var a = t.Left; await Task.Delay(400);
            Check("sayaç duraklar", t.Paused && t.Left == a, a.ToString()); t.TogglePause(); await Task.Delay(1700); Check("sayaç biter", t.Left == TimeSpan.Zero);
            Check("süre yazımı", IslandTimer.Format(TimeSpan.FromSeconds(65)) == "1:05" && IslandTimer.Format(TimeSpan.FromSeconds(3661)) == "1:01:01");
            Check("indirme adı", IslandDownloads.NameOf("Unconfirmed 12345.crdownload") == "Dosya iniyor" && IslandDownloads.NameOf("a.pdf.part") == "a.pdf");

            int cols = 3, cw = 480, ch = 330, rows = (shots.Count + cols - 1) / cols;
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
                for (int i = 0; i < shots.Count; i++)
                {
                    double x = i % cols * cw, y = i / cols * ch, ox = x - (sw - cw) / 2.0;
                    dc.PushClip(new RectangleGeometry(new Rect(x, y, cw - 4, ch - 4)));
                    dc.DrawImage(wall, new Rect(ox, y, sw, sh));
                    foreach (var l in new[] { barL, shots[i] }) dc.DrawImage(l.Bmp, new Rect(ox + l.X, y + l.Y, l.Bmp.PixelWidth, l.Bmp.PixelHeight));
                    dc.Pop();
                }
            var rtb = new RenderTargetBitmap(cols * cw, rows * ch, 96, 96, PixelFormats.Pbgra32); rtb.Render(dv);
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(rtb));
            using var f = File.Create(Path.Combine(dir, "ada.png")); enc.Save(f);
        }
        catch (Exception ex) { log.AppendLine("HATA " + ex); }
        File.WriteAllText(Path.Combine(dir, "ada.txt"), log.ToString());
        Application.Current.Shutdown();
    }

    static BitmapSource LoadWallpaper(string file, int w, int h)
    {
        var img = new BitmapImage();
        img.BeginInit();
        img.UriSource = new Uri(Path.GetFullPath(file));
        img.CacheOption = BitmapCacheOption.OnLoad;
        img.EndInit();
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen()) dc.DrawImage(img, new Rect(0, 0, w, h));
        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        var bgra = new FormatConvertedBitmap(rtb, PixelFormats.Bgra32, null, 0);
        bgra.Freeze();
        return bgra;
    }

    /// <summary>Pencereyi ekrandaki yerinde, gerçek çözünürlükte çizer.</summary>
    static Layer Snap(string name, Window w)
    {
        var hwnd = new WindowInteropHelper(w).Handle;
        GetWindowRect(hwnd, out var r);
        double s = VisualTreeHelper.GetDpi(w).DpiScaleX;
        int pw = Math.Max(1, (int)Math.Round(w.ActualWidth * s)), ph = Math.Max(1, (int)Math.Round(w.ActualHeight * s));
        var bmp = new RenderTargetBitmap(pw, ph, 96 * s, 96 * s, PixelFormats.Pbgra32);
        bmp.Render(w);
        bmp.Freeze();
        return new Layer(name, bmp, r.Left, r.Top);
    }

    static void Save(string file, BitmapSource wall, IEnumerable<Layer> layers)
    {
        int W = wall.PixelWidth, H = wall.PixelHeight;
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawImage(wall, new Rect(0, 0, W, H));
            foreach (var l in layers) dc.DrawImage(l.Bmp, new Rect(l.X, l.Y, l.Bmp.PixelWidth, l.Bmp.PixelHeight));
        }
        var rtb = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using var f = File.Create(file);
        enc.Save(f);
    }
}
