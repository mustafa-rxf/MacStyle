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
