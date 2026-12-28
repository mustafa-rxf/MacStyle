using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;
using static MacStyle.Native;

namespace MacStyle;

/// <summary>
/// Geliştirme aracı (--selftest &lt;dosya&gt;). Gerçek ayarlara, ses aygıtına ve dosyalara dokunmaz: kayıt defteri testi ayrı bir
/// anahtarda, temizlik testi kendi klasöründe çalışır. Canlı cam testi köşede birkaç saniye küçük bir pencere gösterir.
/// </summary>
internal static class SelfTest
{
    static readonly System.Text.StringBuilder log = new();
    static int failed;
    static readonly DateTime started = DateTime.UtcNow;

    /// <summary>Açılır menünün camı, menüyü açan pencerenin değil menünün kendi yerini göstermeli.</summary>
    static async Task MenuGlassPlace()
    {
        var owner = new Window { WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false, Topmost = true, Left = 300, Top = 200, Width = 40, Height = 40, Content = new Grid() };
        owner.Show();
        var box = new Border { Width = 80, Height = 50 };
        var popup = new System.Windows.Controls.Primitives.Popup { Child = box, AllowsTransparency = true, Placement = System.Windows.Controls.Primitives.PlacementMode.Absolute, HorizontalOffset = 620, VerticalOffset = 430 };
        ((Grid)owner.Content).Children.Add(popup);
        popup.IsOpen = true;
        await Task.Delay(300);
        var real = box.PointToScreen(new Point(0, 0));
        var got = Backdrop.ShapeOf(box, 0)?.Screen.TopLeft ?? default;
        Check("menü camı kendi yerinden alınır", (real - got).Length < 2, $"menü {real}, cam {got}");
        popup.IsOpen = false; owner.Close();
    }

    static void Check(string name, bool ok, string detail = "")
    {
        if (!ok) failed++;
        log.AppendLine($"{(ok ? "OK  " : "HATA")} {name}{(detail.Length > 0 ? "  [" + detail + "]" : "")}");
    }

    public static async Task Run(string file)
    {
        try
        {
            var cfg = new Config();
            typeof(App).GetProperty(nameof(App.Config))!.SetValue(null, cfg);
            Titles(); Speed(); Cleaner(file); ReadOnly();
            Drawing(); Arranging(); History(); DayAndNight();
            Trash(file);
            await Preview(file);
            await Glass();
            await GlassDelay();
            await Stress();
            await MenuGlassPlace();
            string errors = Path.Combine(Config.Dir, "error.log");
            Check("çalışırken hata kaydı oluşmadı", !File.Exists(errors) || File.GetLastWriteTimeUtc(errors) < started, errors);
        }
        catch (Exception ex) { failed++; log.AppendLine("HATA " + ex); }
        log.AppendLine(failed == 0 ? "SONUÇ: hepsi geçti" : $"SONUÇ: {failed} hata");
        File.WriteAllText(file, log.ToString());
        Application.Current.Shutdown(failed == 0 ? 0 : 1);
    }

    /// <summary>Genie: Dock'tan küçült, Dock'tan aç, pencerenin kendi düğmesiyle küçült. Kareleri tek resme dizer.</summary>
    internal static async Task GenieLive(string dir)
    {
        var note = System.Diagnostics.Process.Start("notepad.exe");
        try
        {
            note.WaitForInputIdle(4000); await Task.Delay(500); note.Refresh();
            var h = note.MainWindowHandle;
            SetWindowPos(h, HWND_TOPMOST, 260, 90, 860, 520, SWP_NOACTIVATE);
            await Task.Delay(700);
            int sw = GetSystemMetrics(SM_CXSCREEN), sh = GetSystemMetrics(SM_CYSCREEN), tw = sw / 4, th = sh / 4;
            async Task Film(string name, Action act, bool closing)
            {
                Genie.Last = default;
                var shots = new List<byte[]>(); var times = new List<long>();
                var film = Task.Run(() =>
                {
                    var c = System.Diagnostics.Stopwatch.StartNew();
                    while (c.ElapsedMilliseconds < 1100) { if (Backdrop.GrabRegion(new Int32Rect(0, 0, sw, sh)) is { } px) { shots.Add(px); times.Add(c.ElapsedMilliseconds); } Thread.Sleep(15); }
                });
                await Task.Delay(40);
                act();
                await film;
                await Task.Delay(300);
                Check(name, Genie.Last.Frames >= 8 && IsIconic(h) == closing, $"{Genie.Last.Frames} kare, {Genie.Last.Ms:0} ms");
                var pick = Enumerable.Range(0, 16).Select(i => shots[Math.Min(shots.Count - 1, i * shots.Count / 16)]).ToList();
                var dv = new DrawingVisual();
                using (var dc = dv.RenderOpen())
                    for (int i = 0; i < 16; i++)
                        dc.DrawImage(System.Windows.Media.Imaging.BitmapSource.Create(sw / 2, sh / 2, 96, 96, PixelFormats.Bgr32, null, pick[i], sw / 2 * 4), new Rect(i % 4 * tw, i / 4 * th, tw, th));
                var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(tw * 4, th * 4, 96, 96, PixelFormats.Pbgra32); rtb.Render(dv);
                var enc = new System.Windows.Media.Imaging.PngBitmapEncoder(); enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
                using var f = File.Create(Path.Combine(dir, $"genie-{name.Split(' ')[0]}.png")); enc.Save(f);
            }
            await Film("1 Dock'tan küçült", () => Genie.Minimize(h), true);
            await Film("2 Dock'tan aç", () => Check("görüntü saklanmış", Genie.Restore(h)), false);
            int hr = Genie.Transitions(h, false); Genie.Transitions(h, true);
            log.AppendLine($"BİLGİ geçiş animasyonunu kapatma: 0x{hr:X}");
            GetWindowRect(h, out var r);
            var min = new POINT { X = r.Right - 123, Y = r.Top + 16 };
            await Film("3 kendi düğmesiyle", async () =>
            {
                await Task.Run(() => Genie.OnMouse(true, min));
                await Task.Delay(100);
                await Task.Run(() => Genie.OnMouse(false, min)); // kancadaki gibi: tıklama bundan sonra pencereye ulaşır
                PostMessage(h, 0x0112 /*WM_SYSCOMMAND*/, (IntPtr)0xF020 /*SC_MINIMIZE*/, IntPtr.Zero);
            }, true);
        }
        finally { try { note.Kill(); } catch { } }
        File.WriteAllText(Path.Combine(dir, "genie.txt"), log.ToString());
    }

    /// <summary>Camın arkasındaki pencere kapanınca görüntüsü camdan ne kadar sonra gider (cam seyrek bakarken).</summary>
    static async Task GlassDelay()
    {
        Window Box(Brush fill, double w, double h) => new() { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Topmost = true, Left = 20, Top = SystemParameters.PrimaryScreenHeight - 260, Width = w, Height = h, Background = fill };
        var times = new List<long>();
        for (int n = 0; n < 4; n++)
        {
            var back = Box(n % 2 == 0 ? Brushes.White : Brushes.Red, 320, 180); back.Show();
            var surface = new Border { Margin = new Thickness(6), CornerRadius = new CornerRadius(12) };
            var top = Box(Brushes.Transparent, 260, 90); top.AllowsTransparency = true; top.Content = surface; top.Show();
            Backdrop? bd = null;
            var g = LiveGlass.Start(new[] { surface }, () => bd, b => bd = b, () => true)!;
            await Task.Delay(2600); // bakışlar yarım saniyeye seyrekleşsin
            int had = g.Updates;
            var c = System.Diagnostics.Stopwatch.StartNew();
            back.Close(); LiveGlass.Stir();
            while (g.Updates == had && c.ElapsedMilliseconds < 1500) await Task.Delay(5);
            times.Add(c.ElapsedMilliseconds);
            g.Stop(); top.Close();
        }
        Check("kapanan pencere camda asılı kalmaz", times.Max() < 260, string.Join(", ", times) + " ms");
    }

    /// <summary>Çöp kutusu biçiminde sahte klasör (gerçek çöp kutusuna dokunmaz).</summary>
    internal static void FakeTrash(string bin, string home, params (string Name, string? Copy)[] items)
    {
        Directory.CreateDirectory(bin);
        for (int i = 0; i < items.Length; i++)
        {
            var (name, copy) = items[i]; string id = $"A{i:00000}" + Path.GetExtension(name), old = Path.Combine(home, name), info = Path.Combine(bin, "$I" + id);
            if (copy != null) File.Copy(copy, Path.Combine(bin, "$R" + id), true); else if (Path.HasExtension(name)) File.WriteAllText(Path.Combine(bin, "$R" + id), name); else Directory.CreateDirectory(Path.Combine(bin, "$R" + id));
            using (var w = new BinaryWriter(File.Create(info))) { w.Write(2L); w.Write(5L); w.Write(DateTime.Now.AddHours(-i).ToFileTime()); w.Write(old.Length + 1); w.Write(System.Text.Encoding.Unicode.GetBytes(old + "\0")); }
            File.SetLastWriteTimeUtc(info, DateTime.UtcNow.AddHours(-i));
        }
    }

    static void Trash(string file)
    {
        string dir = file + ".cop", bin = Path.Combine(dir, "bin"), home = Path.Combine(dir, "ev", "alt");
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        try
        {
            FakeTrash(bin, home, ("ğüş notu.txt", null), ("Klasör", null), ("b.txt", null));
            File.WriteAllBytes(Path.Combine(bin, "$Ibozuk.txt"), new byte[] { 1, 2, 3 }); File.WriteAllText(Path.Combine(bin, "$Rbozuk.txt"), "");
            TrashBin.TestRoot = bin;
            var (items, count) = TrashBin.Recent(12);
            Check("çöp: son silinen önce, bozuk kayıt atlanır", count == 3 && items.Select(i => i.Name).SequenceEqual(new[] { "ğüş notu.txt", "Klasör", "b.txt" }), $"{count}: " + string.Join(", ", items.Select(i => i.Name)));
            string a = TrashBin.Restore(items[0]), f = TrashBin.Restore(items[1]);
            Check("çöp: geri yükleme (silinmiş klasör yeniden açılır)", a == Path.Combine(home, "ğüş notu.txt") && File.ReadAllText(a) == "ğüş notu.txt" && Directory.Exists(f) && TrashBin.Recent(12).Count == 1);
            File.WriteAllText(Path.Combine(home, "b.txt"), "yeni");
            string b = TrashBin.Restore(items[2]);
            Check("çöp: var olan dosyanın üstüne yazmaz", b.EndsWith("b (2).txt") && File.ReadAllText(Path.Combine(home, "b.txt")) == "yeni" && File.ReadAllText(b) == "b.txt");
        }
        finally { TrashBin.TestRoot = null; Directory.Delete(dir, true); }
    }

    static void Titles()
    {
        (string Title, string Cls, int N, double P)[] cases =
        {
            ("(3) WhatsApp", "Chrome_WidgetWin_1", 3, 0), ("Telegram (12)", "Qt", 12, 0), ("Yeni klasör (2)", "CabinetWClass", 0, 0),
            ("%45 tamamlandı", "OperationStatusWindow", 0, 0.45), ("45% complete", "OperationStatusWindow", 0, 0.45),
            ("%50 indirim fırsatı", "Chrome_WidgetWin_1", 0, 0), ("Rapor", "X", 0, 0), ("%250 büyüme", "X", 0, 0), ("", "X", 0, 0),
        };
        foreach (var c in cases)
        {
            var r = TitleInfo.Parse(c.Title, c.Cls);
            Check("başlık: " + c.Title, r.Count == c.N && Math.Abs(r.Progress - c.P) < 0.001, $"{r.Count}, {r.Progress}");
        }
    }

    // ---------------------------------------------------------------- Simgeler ve Genie
    static unsafe void Drawing()
    {
        Check("simgeler çizilir", Icons.All.All(k => Icons.Get(k).Length > 0 && Icons.Get(k).All(g => g.Geo.Bounds.Width >= 0 && g.Geo.Bounds.Left > 0 && g.Geo.Bounds.Right < 24.01 && g.Geo.Bounds.Top > 0 && g.Geo.Bounds.Bottom < 24.01)), $"{Icons.All.Count()} simge");

        int sw = GetSystemMetrics(SM_CXSCREEN), sh = GetSystemMetrics(SM_CYSCREEN), w = sw - 200, h = sh - 200;
        var px = new byte[w * h * 4]; new Random(3).NextBytes(px);
        for (int i = 3; i < px.Length; i += 4) px[i] = 255;
        var shot = Genie.MakeShot(IntPtr.Zero, 60, 40, w, h, px);
        var to = new Rect(sw / 2 + 100, sh - 60, 40, 40);
        var dst = new int[sw * sh];
        fixed (int* p = dst)
        {
            Genie.Render(shot, to, 0, p, 0, 0, sw, sh);
            bool same = true;
            for (int y = 0; y < h && same; y++) for (int x = 0; x < w; x++) if (dst[(y + 40) * sw + x + 60] != BitConverter.ToInt32(px, (y * w + x) * 4)) { same = false; break; }
            Check("Genie: ilk kare pencerenin aynısı", same && dst[30 * sw + 100] == 0 && dst[50 * sw + 10] == 0);
            double worst = 0; bool inside = true;
            for (int f = 1; f <= 30; f++)
            {
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                Genie.Render(shot, to, f / 30.0, p, 0, 0, sw, sh);
                worst = Math.Max(worst, System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
                for (int y = 0; y < 39; y++) if (dst[y * sw + sw / 2] != 0) inside = false;
            }
            int l = sw, r = 0, t = sh, b = 0;
            for (int y = 0; y < sh; y++) for (int x = 0; x < sw; x++) if (dst[y * sw + x] != 0) { l = Math.Min(l, x); r = Math.Max(r, x); t = Math.Min(t, y); b = Math.Max(b, y); }
            Check("Genie: son kare simgenin içinde", l >= to.X - 2 && r <= to.Right + 1 && t >= to.Y && b <= to.Bottom + 1, $"{l}-{r}, {t}-{b}");
            Check("Genie: akıcı çizilir", inside && worst < 33, $"en uzun kare {worst:0.0} ms");
        }
    }

    static void Arranging()
    {
        var rnd = new Random(5); bool ok = true; string bad = "";
        var area = new Rect(48, 52, 1344, 740);
        for (int n = 1; n <= 24; n++)
        {
            var all = Enumerable.Range(0, n).Select(_ => new MissionControl.Tile { Window = IntPtr.Zero, Title = "", From = new Rect(rnd.Next(0, 700), rnd.Next(0, 400), rnd.Next(200, 1440), rnd.Next(150, 870)) }).ToList();
            MissionControl.Arrange(all, area, 34, 40);
            for (int i = 0; i < n; i++)
            {
                var a = all[i].To; a.Height += 30; // altındaki yazı
                if (a.Width < 5 || a.Left < area.Left - 1 || a.Right > area.Right + 1 || a.Top < area.Top - 1 || a.Bottom > area.Bottom + 1) { ok = false; bad = $"{n} pencere, taşan {a}"; }
                for (int k = i + 1; k < n; k++) if (a.IntersectsWith(all[k].To)) { ok = false; bad = $"{n} pencere, üst üste"; }
            }
        }
        Check("Mission Control: 1-24 pencere üst üste binmez", ok, bad);
        MissionControl.Tile At(double x, double y) => new() { Window = IntPtr.Zero, Title = "", To = new Rect(x, y, 300, 200) };
        var g = new List<MissionControl.Tile> { At(0, 0), At(400, 0), At(0, 300), At(400, 300) };
        Check("Mission Control: ok tuşları", MissionControl.Next(g, g[0], 1, 0) == g[1] && MissionControl.Next(g, g[0], 0, 1) == g[2] && MissionControl.Next(g, g[3], -1, 0) == g[2] && MissionControl.Next(g, g[3], 0, -1) == g[1] && MissionControl.Next(g, g[0], -1, 0) == null);
        Guid one = Guid.NewGuid(), two = Guid.NewGuid();
        var d = MissionControl.ParseDesktops(one.ToByteArray().Concat(two.ToByteArray()).ToArray(), two.ToByteArray(), id => id == one ? "Ders" : null);
        var single = MissionControl.ParseDesktops(null, null, _ => null);
        Check("Mission Control: masaüstleri", d.All.SequenceEqual(new[] { (one, "Ders"), (two, "Masaüstü 2") }) && d.Current == 1 && single.All.Count == 1 && single.Current == 0);
    }

    static void History()
    {
        var items = ClipboardHistory.Items; items.Clear();
        ClipboardHistory.Entry? Text(string s, params string[] marks) { var d = new DataObject(); d.SetText(s); foreach (var m in marks) d.SetData(m, new MemoryStream(new byte[4])); return ClipboardHistory.Read(d); }
        foreach (var s in new[] { "bir", "iki", "bir" }) ClipboardHistory.Add(Text(s)!);
        Check("pano: aynı yazı tekrar etmez, başa geçer", items.Count == 2 && items[0].Text == "bir");
        Check("pano: parola yöneticisi işaretine uyar", Text("gizli", "ExcludeClipboardContentFromMonitorProcessing") == null && Text("gizli", "CanIncludeInClipboardHistory") == null && Text("gizli", "Clipboard Viewer Ignore") == null);
        for (int i = 0; i < 100; i++) ClipboardHistory.Add(Text("yazı " + i)!);
        Check("pano: sınırlı sayıda tutar", items.Count == 40 && items[0].Text == "yazı 99");
        items.Clear();
    }

    static void DayAndNight()
    {
        var (rise, set) = DynamicWallpaper.SunTimes(new DateTime(2026, 6, 21), 41.01, 28.98, 3); // İstanbul: 05:32 - 20:39
        Check("gün doğumu ve batımı", Math.Abs(rise - 5.53) < 0.1 && Math.Abs(set - 20.65) < 0.1, $"{rise:0.00} {set:0.00}");
        string At(int h) => DynamicWallpaper.FileFor(new DateTime(2026, 3, 1, h, 0, 0), null, null);
        Check("duvar kağıdı saate göre", At(3).Contains("gece") && At(8).Contains("sabah") && At(13) == "kiyi-dalgasi.jpg" && At(18).Contains("aksam") && At(23).Contains("gece"));
        Check("dinamik resimler var", new[] { 3, 8, 13, 18 }.All(h => Wallpapers.Available.Any(a => Path.GetFileName(a.File) == At(h))));
    }

    /// <summary>Hızlı Bakış: her tür dosya hatasız açılır (kendi klasöründe üretilen örneklerle).</summary>
    static async Task Preview(string file)
    {
        string dir = file + ".onizleme";
        Directory.CreateDirectory(dir);
        string P(string n) => Path.Combine(dir, n);
        try
        {
            var bmp = System.Windows.Media.Imaging.BitmapSource.Create(3000, 1000, 300, 300, PixelFormats.Bgr24, null, new byte[3000 * 3 * 1000], 9000);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder(); enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
            using (var f = File.Create(P("a.png"))) enc.Save(f);
            File.WriteAllText(P("bozuk.jpg"), "resim değil"); File.WriteAllText(P("bozuk.zip"), "zip değil"); File.WriteAllText(P("b.txt"), "Merhaba ğüşiöç");
            File.WriteAllBytes(P("eski.txt"), new byte[] { 0x67, 0xFC, 0x6E, 0x65, 0xFE }); // Windows-1254: "güneş"
            File.WriteAllBytes(P("c.bin"), new byte[] { 1, 0, 2, 0 }); File.WriteAllText(P("bos.txt"), "");
            System.IO.Compression.ZipFile.CreateFromDirectory(Directory.CreateDirectory(P("k")).FullName, P("d.zip"));
            File.WriteAllText(P("e.pdf"), "%PDF-1.4\n1 0 obj<</Type/Catalog/Pages 2 0 R>>endobj\n2 0 obj<</Type/Pages/Kids[3 0 R]/Count 1>>endobj\n3 0 obj<</Type/Page/Parent 2 0 R/MediaBox[0 0 200 200]>>endobj\nxref\n0 4\n0000000000 65535 f \n0000000009 00000 n \n0000000052 00000 n \n0000000101 00000 n \ntrailer<</Size 4/Root 1 0 R>>\nstartxref\n164\n%%EOF");
            var w = new QuickLookWindow();
            async Task<(FrameworkElement View, Size Size, string Info)> Open(string n) => await w.Build(P(n), () => false);
            var pic = await Open("a.png");
            Check("Hızlı Bakış: resim", pic.View is Image && pic.Info.StartsWith("3000 × 1000") && Math.Abs(pic.Size.Width / pic.Size.Height - 3) < 0.05, pic.Info + " " + pic.Size);
            Check("Hızlı Bakış: PDF", (await Open("e.pdf")).Info.StartsWith("1 sayfa"));
            Check("Hızlı Bakış: zip", (await Open("d.zip")).Info.Contains("öğe"));
            Check("Hızlı Bakış: yazı", (await Open("b.txt")).View is ScrollViewer { Content: TextBlock { Text: "Merhaba ğüşiöç" } } && QuickLookWindow.ReadText(P("eski.txt")) == "güneş" && QuickLookWindow.ReadText(P("bos.txt")) == "");
            bool free = false;
            for (int i = 0; i < 10 && !free; i++) { await Task.Delay(100); try { using (new FileStream(P("e.pdf"), FileMode.Open, FileAccess.ReadWrite, FileShare.None)) free = true; } catch (IOException) { } }
            Check("Hızlı Bakış: PDF kilitli kalmaz", free);
            foreach (var n in new[] { "bozuk.jpg", "bozuk.zip", "c.bin", "k" }) Check("Hızlı Bakış: simgesi gösterilir: " + n, (await Open(n)).View is StackPanel);
            w.Close();
        }
        finally { Directory.Delete(dir, true); }
    }

    static void Speed()
    {
        const string root = @"Software\MacStyleSelfTest";
        SpeedReg.Prefix = root + "\\";
        try
        {
            Registry.CurrentUser.DeleteSubKeyTree(root, false);
            using (var k = Registry.CurrentUser.CreateSubKey(root + @"\Control Panel\Desktop")) k.SetValue("MenuShowDelay", "250");
            using (var k = Registry.CurrentUser.CreateSubKey(root + @"\Software\Microsoft\Windows\CurrentVersion\Run")) k.SetValue("Deneme", "x.exe");
            using (var k = Registry.CurrentUser.CreateSubKey(root + @"\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run")) k.SetValue("Deneme", new byte[] { 2, 0, 0, 0, 9, 9, 9, 9, 9, 9, 9, 9 });
            string before = Dump(root);
            foreach (var t in SpeedTweak.All) { Check("kapalı başlar: " + t.Title, !t.IsOn); t.Apply(true); Check("açılır: " + t.Title, t.IsOn); }
            StartupApps.Set("Deneme", false);
            Check("başlangıç kapanır", StartupApps.List().Single() == "Deneme" && !StartupApps.IsOn("Deneme"));
            foreach (var t in SpeedTweak.All) { t.Apply(false); Check("kapanır: " + t.Title, !t.IsOn); t.Apply(true); }
            Check("geri al hatasız", SpeedReg.RestoreAll() == 0 && SpeedReg.BackupCount() == 0);
            string after = Dump(root);
            Check("geri alınca birebir aynı", before == after, before == after ? "" : after);
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(root, false); SpeedReg.Prefix = ""; }
    }

    /// <summary>Anahtardaki bütün değerler (boş kalan alt anahtarlar sayılmaz).</summary>
    static string Dump(string path)
    {
        using var k = Registry.CurrentUser.OpenSubKey(path);
        if (k == null) return "";
        var own = k.GetValueNames().OrderBy(n => n).Select(n => $"{path}|{n}|{k.GetValueKind(n)}|{(k.GetValue(n) is byte[] b ? Convert.ToHexString(b) : k.GetValue(n))}\n");
        return string.Concat(own) + string.Concat(k.GetSubKeyNames().OrderBy(n => n).Select(s => Dump(path + "\\" + s)));
    }

    static void Cleaner(string file)
    {
        string dir = file + ".tmp";
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        string root = Path.Combine(dir, "temp"), outside = Path.Combine(dir, "disarisi");
        Directory.CreateDirectory(Path.Combine(root, "eski")); Directory.CreateDirectory(outside);
        string Make(string p, int days) { File.WriteAllText(p, "12345"); File.SetCreationTimeUtc(p, DateTime.UtcNow.AddDays(-days)); File.SetLastWriteTimeUtc(p, DateTime.UtcNow.AddDays(-days)); return p; }
        string old = Make(Path.Combine(root, "eski", "a.txt"), 5), fresh = Make(Path.Combine(root, "yeni.txt"), 0),
               busy = Make(Path.Combine(root, "acik.txt"), 5), other = Make(Path.Combine(outside, "belge.txt"), 5);
        using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{Path.Combine(root, "baglanti")}\" \"{outside}\"") { CreateNoWindow = true, UseShellExecute = false })!) p.WaitForExit();
        bool linked = Directory.Exists(Path.Combine(root, "baglanti"));
        var scan = TempCleaner.Run(root, false);
        Check("tarama silmez", File.Exists(old) && scan.Files == 2 && scan.Bytes == 10, $"{scan.Files} dosya");
        using (File.Open(busy, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var r = TempCleaner.Run(root, true);
            Check("eski silinir, yeni ve açık olan kalır", !File.Exists(old) && File.Exists(fresh) && File.Exists(busy) && r.Files == 1 && r.Skipped == 1);
        }
        Check("bağlantının dışına çıkmaz", linked && File.Exists(other));
        if (linked) Directory.Delete(Path.Combine(root, "baglanti")); // sadece bağlantı
        Directory.Delete(dir, true);
    }

    static void ReadOnly()
    {
        var icons = Tray.Read();
        Check("bildirim alanı simgeleri okunur", Tray.Supported && icons.Count > 0, string.Join("; ", icons.Select(i => $"{Path.GetFileName(ProcessPath(i.OwnerPid))}{(Tray.AlreadyInBar(i) ? " (çubukta var)" : "")}")));
        var l = KeyboardLanguage.Layouts();
        Check("klavye düzenleri", l.Length > 0, string.Join("; ", l.Select(h => KeyboardLanguage.Short(h, l) + " = " + KeyboardLanguage.Name(h))));
        Audio.Get(); // uygulamadaki sıra: önce ana ses, sonra aygıt listesi
        var dev = AudioMixer.Devices();
        Check("ses aygıtları okunur", dev.Count == 0 || dev.Count(d => d.IsDefault) == 1, $"{string.Join("; ", dev.Select(d => d.Name))} / {AudioMixer.Apps().Count} uygulama");
        string notepad = Path.Combine(Environment.SystemDirectory, "notepad.exe");
        Check("son dosyalar hatasız", RecentFiles.For(notepad) != null);
    }

    /// <summary>Arkadaki renk değişince cam da değişiyor mu? Değişmeyince çizim duruyor mu?</summary>
    static async Task Glass()
    {
        double left = SystemParameters.PrimaryScreenWidth - 260, top = 60;
        var back = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Topmost = true, Left = left, Top = top, Width = 240, Height = 160, Background = Brushes.Red };
        back.Show();
        var surface = new Border { CornerRadius = new CornerRadius(20) };
        var panel = new Window { WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Topmost = true, Left = left + 50, Top = top + 40, Width = 140, Height = 80, Content = surface };
        panel.Show();
        Backdrop? bd = null;
        var live = LiveGlass.Start(new[] { surface }, () => bd, n => bd = n, () => true)!;

        async Task<Color> After(Brush b) { back.Background = b; await Task.Delay(900); return Center(surface); }
        var red = await After(Brushes.Red); var blue = await After(Brushes.Blue); var green = await After(Brushes.Lime);
        Check("cam arkayı izler: kırmızı", red.R > 150 && red.G < 110 && red.B < 110, red.ToString());
        Check("cam arkayı izler: mavi", blue.B > 150 && blue.R < 110 && blue.G < 110, blue.ToString());
        Check("cam arkayı izler: yeşil", green.G > 110 && green.R < green.G / 2 && green.B < green.G / 2, green.ToString());

        // Beyaz ve yarı beyaz arka plan: beyaz yazıyla karşıtlık her noktada en az 4,5 (kenardaki parlama hariç)
        var half = new LinearGradientBrush(new GradientStopCollection { new(Colors.Black, 0.5), new(Colors.White, 0.5) }, 0);
        foreach (var (name, brush) in new (string, Brush)[] { ("beyaz", Brushes.White), ("yarı beyaz", half) })
        {
            await After(brush);
            double worst = WorstContrast(surface);
            Check("yazı okunur: " + name, worst >= 4.5 && bd!.IsDark, $"en düşük karşıtlık {worst:0.0}");
        }
        await After(Brushes.Lime);

        await Task.Delay(600);
        int updates = live.Updates, samples = live.Samples;
        var after = Center(surface);
        using var me = System.Diagnostics.Process.GetCurrentProcess();
        var cpu = me.TotalProcessorTime;
        await Task.Delay(3000);
        me.Refresh();
        double load = (me.TotalProcessorTime - cpu).TotalMilliseconds / 3000 * 100;
        Check("arka sabitken yeniden çizmez", live.Updates == updates, $"{live.Samples - samples} bakış, {live.Updates - updates} çizim, bir çekirdeğin %{load:0.0}'i");
        Check("kendi camını kopyalamaz (renk kaymaz)", Math.Abs(after.G - Center(surface).G) <= 2 && Math.Abs(after.R - Center(surface).R) <= 2);

        // Sürekli hareket: yük kabul edilebilir mi?
        me.Refresh(); cpu = me.TotalProcessorTime; updates = live.Updates;
        var t0 = DateTime.UtcNow;
        for (int i = 0; i < 60; i++) { back.Background = new SolidColorBrush(Color.FromRgb((byte)(i * 4), 80, (byte)(255 - i * 4))); await Task.Delay(50); }
        me.Refresh();
        double secs = (DateTime.UtcNow - t0).TotalSeconds;
        Check("hareketliyken akıcı", (live.Updates - updates) / secs >= 4, $"saniyede {(live.Updates - updates) / secs:0.0} yenileme, bir çekirdeğin %{(me.TotalProcessorTime - cpu).TotalMilliseconds / secs / 10:0}'i");
        live.Stop();
        GetWindowDisplayAffinity(new WindowInteropHelper(panel).Handle, out uint aff);
        Check("ekran görüntüsünde pencere yine görünür", aff == 0);
        panel.Close(); back.Close();
    }

    /// <summary>Sürekli değişen boyutlarda kopya, bu sırada açılıp kapanan pencereler (Dock → önizleme → menü geçişleri).</summary>
    static async Task Stress()
    {
        var rnd = new Random(7);
        int sw = GetSystemMetrics(SM_CXSCREEN), sh = GetSystemMetrics(SM_CYSCREEN), ok = 0, n = 300;
        double worst = 0, total = 0;
        for (int i = 0; i < n; i++)
        {
            Window? w = null;
            if (i % 10 == 0)
            {
                w = new Window { WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Topmost = true, Left = sw - 150, Top = 80, Width = 100, Height = 60, Content = new Border { Background = Brushes.Teal } };
                w.Show();
            }
            var hide = w == null ? new[] { GetForegroundWindow() } : new[] { new WindowInteropHelper(w).Handle };
            int rw = rnd.Next(20, sw), rh = rnd.Next(20, sh), x = rnd.Next(0, sw - rw), y = rnd.Next(0, sh - rh);
            long t = System.Diagnostics.Stopwatch.GetTimestamp();
            var px = await Task.Run(() => MagnifierGrab.Grab(hide, x, y, rw, rh, Math.Max(1, rw / 4), Math.Max(1, rh / 4)));
            double ms = System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMilliseconds;
            worst = Math.Max(worst, ms); total += ms;
            if (px != null) ok++;
            w?.Close();
        }
        Check("zorlama: değişen boyutlar", ok >= n * 0.98, $"{ok}/{n}, ortalama {total / n:0.0} ms, en uzun {worst:0} ms");
    }

    [DllImport("user32.dll")] static extern bool GetWindowDisplayAffinity(IntPtr h, out uint affinity);

    static double WorstContrast(Border b)
    {
        if (b.Background is not ImageBrush { ImageSource: System.Windows.Media.Imaging.BitmapSource s }) return 0;
        int w = s.PixelWidth, h = s.PixelHeight; var px = new byte[w * h * 4]; s.CopyPixels(px, w * 4, 0);
        double L(byte v) { double c = v / 255.0; return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4); }
        double worst = 99;
        for (int y = h / 4; y < h * 3 / 4; y++)
            for (int x = w / 5; x < w * 4 / 5; x++)
            {
                int i = (y * w + x) * 4;
                worst = Math.Min(worst, 1.05 / (0.0722 * L(px[i]) + 0.7152 * L(px[i + 1]) + 0.2126 * L(px[i + 2]) + 0.05));
            }
        return worst;
    }

    static Color Center(Border b)
    {
        if (b.Background is not ImageBrush { ImageSource: System.Windows.Media.Imaging.BitmapSource s }) return Colors.Transparent;
        var px = new byte[4];
        s.CopyPixels(new Int32Rect(s.PixelWidth / 2, s.PixelHeight / 2, 1, 1), px, 4, 0);
        return Color.FromRgb(px[2], px[1], px[0]);
    }
}
