using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MacStyle;

/// <summary>Geliştirme aracı: Denetim Merkezi ve Takvim'i ekran dışında açıp PNG olarak kaydeder.</summary>
internal static class Snapshot
{
    public static async Task Run(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            var cfgField = typeof(App).GetProperty(nameof(App.Config))!;
            cfgField.SetValue(null, Config.Load());

            var ccw = new ControlCenterWindow(expandWifi: true);
            _ = Task.Delay(5300).ContinueWith(_ => ccw.Dispatcher.Invoke(() => ccw.DebugState("Done")));
            await Save(ccw, Path.Combine(dir, "control-center.png"), 6000);
            await Save(new CalendarWindow(), Path.Combine(dir, "calendar.png"), 800);
            await SearchIndex.EnsureLoaded();
            var s = new SearchWindow();
            s.Loaded += (_, _) => s.Query.Text = "te";
            await Save(s, Path.Combine(dir, "search.png"), 1500);
            var apps = WindowTracker.Enumerate();
            if (apps.Count > 0) await Save(new AppSwitcherWindow(apps, Math.Min(1, apps.Count - 1)), Path.Combine(dir, "switcher.png"), 600);
        }
        catch (Exception ex) { File.WriteAllText(Path.Combine(dir, "snapshot-error.txt"), ex.ToString()); }
        Application.Current.Shutdown();
    }

    public static async Task Live(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            typeof(App).GetProperty(nameof(App.Config))!.SetValue(null, Config.Load());
            PopupPanel.TestMode = true;
            await Capture(new BatteryWindow(), Path.Combine(dir, "battery-live.png"), 2600);
            await Capture(new WifiWindow(), Path.Combine(dir, "wifi-live.png"), 4500);
            await Capture(new CalendarWindow(), Path.Combine(dir, "calendar-live.png"));
            await Capture(new ControlCenterWindow(expandWifi: false), Path.Combine(dir, "cc-live.png"));
            await SearchIndex.EnsureLoaded();
            var s = new SearchWindow();
            s.Loaded += (_, _) => s.Query.Text = "ch";
            await Capture(s, Path.Combine(dir, "search-live.png"));
            var apps = WindowTracker.Enumerate();
            if (apps.Count > 0) await Capture(new AppSwitcherWindow(apps, Math.Min(1, apps.Count - 1)), Path.Combine(dir, "switcher-live.png"));
            Widgets.RefreshWallpaper();
            double x = 40;
            foreach (var (type, _) in Widgets.Types)
            {
                var ww = new WidgetWindow(new WidgetConfig { Type = type, X = x, Y = 200, Text = "Süt al\nToplantı 14:00" }, false);
                x += WidgetWindow.SizeOf(type).Width + 20;
                await Render(ww, Path.Combine(dir, $"widget-{type}.png"));
            }
        }
        catch (Exception ex) { File.WriteAllText(Path.Combine(dir, "live-error.txt"), ex.ToString()); }
        Application.Current.Shutdown();
    }

    /// <summary>Geliştirme: bir panel açıkken başka bir panele geçişi (menü çubuğundaki gibi) dener ve kaydeder.</summary>
    public static async Task SwitchTest(string file)
    {
        var log = new System.Text.StringBuilder();
        try
        {
            typeof(App).GetProperty(nameof(App.Config))!.SetValue(null, Config.Load());
            BatteryWindow? bat = null; ControlCenterWindow? cc = null;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            PopupPanel.Prepare(ref bat, () => new BatteryWindow());
            PopupPanel.Prepare(ref cc, () => new ControlCenterWindow(false));
            log.AppendLine($"prepare {sw.ElapsedMilliseconds}ms");
            await Task.Delay(2500);
            log.AppendLine($"after prewarm: bat visible={bat?.IsVisible} cc visible={cc?.IsVisible}");

            async Task Measure(string name, Window w, Action act)
            {
                var t = System.Diagnostics.Stopwatch.StartNew();
                act();
                long call = t.ElapsedMilliseconds;
                while (t.ElapsedMilliseconds < 2000 && (!w.IsVisible || ((FrameworkElement)w.Content).Opacity < 0.99)) await Task.Delay(5);
                log.AppendLine($"{name}: call {call}ms, fully visible {t.ElapsedMilliseconds}ms, others: bat={bat?.IsVisible} cc={cc?.IsVisible}");
            }

            await Measure("open battery", bat!, () => PopupPanel.Toggle(ref bat, () => new BatteryWindow()));
            await Task.Delay(500);
            await Measure("switch to cc", cc!, () => { bat!.Close(); PopupPanel.Toggle(ref cc, () => new ControlCenterWindow(false)); }); // pil kapanırken
            await Task.Delay(500);
            {
                double sc = VisualTreeHelper.GetDpi(cc!).DpiScaleX;
                GlassPalette.CaptureToPng((int)(cc!.Left * sc), (int)(cc.Top * sc), (int)(cc.ActualWidth * sc), (int)(cc.ActualHeight * sc), file + ".png");
            }
            PopupPanel.Toggle(ref cc, () => new ControlCenterWindow(false)); // kapat
            await Task.Delay(400);
            log.AppendLine($"after close: cc visible={cc?.IsVisible}");
            await Measure("reopen cc", cc!, () => PopupPanel.Toggle(ref cc, () => new ControlCenterWindow(false)));
            // Açılış animasyonu ara kareleri: arka plan büyümemeli
            {
                cc!.Hide(); await Task.Delay(300);
                double sc = VisualTreeHelper.GetDpi(cc).DpiScaleX;
                PopupPanel.Toggle(ref cc, () => new ControlCenterWindow());
                foreach (int t in new[] { 30, 90, 160 })
                {
                    await Task.Delay(t == 30 ? 30 : t == 90 ? 60 : 70);
                    GlassPalette.CaptureToPng((int)(cc!.Left * sc), (int)(cc.Top * sc), (int)(cc.ActualWidth * sc), 1300, file + $".open{t}.png");
                }
                await Task.Delay(600);
            }
            // Wi-Fi listesi açılırken ara kareler: cam esnememeli
            {
                double sc = VisualTreeHelper.GetDpi(cc!).DpiScaleX;
                int x = (int)(cc!.Left * sc), y = (int)(cc.Top * sc), wpx = (int)(cc.ActualWidth * sc);
                cc.DebugExpandWifi();
                foreach (int t in new[] { 90, 180, 600 })
                {
                    await Task.Delay(t == 600 ? 420 : 90);
                    GlassPalette.CaptureToPng(x, y, wpx, (int)(1500), file + $".expand{t}.png");
                }
            }
            // Hızlı kapat-aç (kapanma animasyonu sürerken yeniden aç) 5 kez: cam parlamamalı
            for (int k = 0; k < 5; k++)
            {
                PopupPanel.Toggle(ref cc, () => new ControlCenterWindow(false));
                await Task.Delay(60);
                PopupPanel.Toggle(ref cc, () => new ControlCenterWindow(false));
                await Task.Delay(500);
            }
            {
                double sc = VisualTreeHelper.GetDpi(cc!).DpiScaleX;
                GlassPalette.CaptureToPng((int)(cc!.Left * sc), (int)(cc.Top * sc), (int)(cc.ActualWidth * sc), (int)(cc.ActualHeight * sc), file + ".rapid.png");
            }
            await Task.Delay(300);
            // Uzun kullanım: 40 kez aç/kapa, bellek büyüyor mu?
            string Mem() { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); using var pr = System.Diagnostics.Process.GetCurrentProcess(); return $"gc={GC.GetTotalMemory(true) / 1024}KB private={pr.PrivateMemorySize64 / 1048576}MB handles={pr.HandleCount}"; }
            log.AppendLine("loop start " + Mem());
            for (int k = 1; k <= 40; k++)
            {
                PopupPanel.Toggle(ref bat, () => new BatteryWindow());
                await Task.Delay(450);
                PopupPanel.Toggle(ref cc, () => new ControlCenterWindow(false));
                await Task.Delay(450);
                PopupPanel.Toggle(ref cc, () => new ControlCenterWindow(false));
                await Task.Delay(300);
                if (k % 10 == 0) log.AppendLine($"loop {k} " + Mem());
            }
            PopupPanel.Quitting = true;
            bat?.Close(); cc?.Close();
        }
        catch (Exception ex) { log.AppendLine(ex.ToString()); }
        File.WriteAllText(file, log.ToString());
        Application.Current.Shutdown();
    }

    static async Task Capture(Window w, string file, int waitMs = 1200)
    {
        w.ShowActivated = false;
        w.Show();
        await Task.Delay(waitMs);
        double s = VisualTreeHelper.GetDpi(w).DpiScaleX;
        int pad = (int)(16 * s);
        GlassPalette.CaptureToPng((int)(w.Left * s) - pad, (int)(w.Top * s) - pad,
                                  (int)(w.ActualWidth * s) + pad * 2, (int)(w.ActualHeight * s) + pad * 2, file);
        w.Close();
    }

    /// <summary>Pencereyi yerinde bırakıp içeriğini görüntüye çizer (arkasında başka pencere olsa da).</summary>
    static async Task Render(Window w, string file)
    {
        w.ShowActivated = false;
        w.Show();
        await Task.Delay(1500);
        var root = (FrameworkElement)w.Content;
        double s = VisualTreeHelper.GetDpi(w).DpiScaleX;
        var bmp = new RenderTargetBitmap((int)(root.ActualWidth * s), (int)(root.ActualHeight * s), 96 * s, 96 * s, PixelFormats.Pbgra32);
        bmp.Render(root);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using (var f = File.Create(file)) enc.Save(f);
        w.Close();
    }

    static async Task Save(Window w, string file, int waitMs)
    {
        w.ShowActivated = false;
        w.Show();
        await Task.Delay(waitMs);
        w.Left = -5000; // panel kendi konumuna yerleşmiş olabilir; görüntü için önemli değil
        var root = (FrameworkElement)w.Content;
        double s = VisualTreeHelper.GetDpi(w).DpiScaleX;
        var bmp = new RenderTargetBitmap((int)(root.ActualWidth * s), (int)(root.ActualHeight * s), 96 * s, 96 * s, PixelFormats.Pbgra32);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x2A, 0x26, 0x3A)), null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
            dc.DrawRectangle(new VisualBrush(root), null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
        }
        bmp.Render(dv);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using (var fs = File.Create(file)) enc.Save(fs);
        w.Close();
    }
}
