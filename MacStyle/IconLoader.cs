using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static MacStyle.Native;

namespace MacStyle;

/// <summary>Yüksek çözünürlüklü uygulama simgeleri (önbellekli, bir kez yüklenir).</summary>
internal static class IconLoader
{
    // Launchpad simgeleri arka plan iş parçacığında yükler: önbellek iş parçacığı güvenli olmalı
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, ImageSource?> cache = new(StringComparer.OrdinalIgnoreCase);
    public const string RecycleBin = "::{645FF040-5081-101B-9F08-00AA002F954E}";

    public static ImageSource? ForApp(string id, string? exe, string? launch, IntPtr hwnd, int px)
    {
        string key = id + "|" + px;
        if (cache.TryGetValue(key, out var img)) return img;

        bool packaged = id.StartsWith("aumid:");
        // "|u2": Store uygulamalarının eski (mavi plakalı) disk önbelleği kullanılmasın
        string disk = DiskName(packaged ? key + "|u3" : key, exe ?? launch);
        img = LoadDisk(disk);
        if (img != null) { cache[key] = img; return img; }

        if (packaged) img = FromPackage(id[6..], px) ?? FromShell(@"shell:AppsFolder\" + id[6..], px);
        if (img == null && exe != null) img = FromShell(exe, px);
        if (img == null && launch != null && File.Exists(launch)) img = FromShell(launch, px);
        if (img != null) SaveDisk(disk, img);
        if (img == null && hwnd != IntPtr.Zero) img = FromWindow(hwnd);

        if (img != null) cache[key] = img; // başarısızsa sonra tekrar denensin
        return img;
    }

    /// <summary>PNG/ICO gibi bir resim dosyasından simge.</summary>
    public static ImageSource? FromImageFile(string? path, int px)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
        string key = path + "|img|" + px;
        if (cache.TryGetValue(key, out var img)) return img;
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = new Uri(path);
            bmp.DecodePixelWidth = px;
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.EndInit();
            bmp.Freeze();
            cache[key] = bmp;
            return bmp;
        }
        catch (Exception ex) { App.Log(ex); return null; }
    }

    public static ImageSource? ForPath(string path, int px)
    {
        string key = path + "|" + px;
        if (cache.TryGetValue(key, out var img)) return img;
        string disk = DiskName(key, path);
        img = LoadDisk(disk) ?? FromShell(path, px);
        if (img != null) { cache[key] = img; SaveDisk(disk, img); }
        return img;
    }

    // ---------------------------------------------------------------- Disk önbelleği
    // Simge çıkarmak (kabuktan) yavaştır; bir kez çıkarılan simge küçük PNG olarak saklanır.
    // Uygulama dosyası değişince (güncelleme) anahtar değişir ve simge yeniden çıkarılır.
    static readonly string CacheDir = Path.Combine(Config.Dir, "icons");

    static string DiskName(string key, string? file)
    {
        long stamp = 0;
        try { if (file != null && File.Exists(file)) stamp = File.GetLastWriteTimeUtc(file).Ticks; } catch { }
        var bytes = System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(key + "|" + stamp));
        return Path.Combine(CacheDir, Convert.ToHexString(bytes, 0, 10) + ".png");
    }

    static ImageSource? LoadDisk(string file)
    {
        try
        {
            var fi = new FileInfo(file);
            if (!fi.Exists) return null;
            if (DateTime.UtcNow - fi.LastWriteTimeUtc > TimeSpan.FromDays(14)) return null; // ara sıra tazele
            using var fs = File.OpenRead(file);
            var dec = new PngBitmapDecoder(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            var bmp = dec.Frames[0];
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    static void SaveDisk(string file, ImageSource img)
    {
        if (img is not BitmapSource bs) return;
        try
        {
            if (File.Exists(file) && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < TimeSpan.FromDays(14)) return;
            Directory.CreateDirectory(CacheDir);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bs));
            using var fs = File.Create(file);
            enc.Save(fs);
        }
        catch { }
    }

    public static bool ShellItemExists(string parsingName)
    {
        var iid = typeof(IShellItem).GUID;
        if (SHCreateItemFromParsingName(parsingName, IntPtr.Zero, ref iid, out var item) != 0) return false;
        Marshal.ReleaseComObject(item);
        return true;
    }

    public static string? ShellDisplayName(string parsingName)
    {
        try
        {
            var iid = typeof(IShellItem).GUID;
            if (SHCreateItemFromParsingName(parsingName, IntPtr.Zero, ref iid, out var item) != 0) return null;
            try
            {
                if (item.GetDisplayName(SIGDN_NORMALDISPLAY, out var p) != 0) return null;
                var s = Marshal.PtrToStringUni(p);
                Marshal.FreeCoTaskMem(p);
                return s;
            }
            finally { Marshal.ReleaseComObject(item); }
        }
        catch { return null; }
    }

    static readonly Lazy<Windows.Management.Deployment.PackageManager> packages = new(() => new());

    /// <summary>
    /// Store uygulamasının zeminsiz simgesi. Windows'un kabuktan verdiği simge çoğu zaman uygulamanın
    /// renkli (ör. mavi) kare plakasının üstünde küçük bir logodur. Paketteki asıl logo dosyaları ise
    /// saydam zeminlidir (plakayı Windows ekler). Öncelik: "altform-unplated" (Başlat menüsündeki tam boy simge),
    /// sonra "lightunplated", sonra boyut/ölçek nitelikli düz logo. Nitelikler dosya adında
    /// (AppList.targetsize-48_altform-unplated.png) ya da klasör adında (targetsize-48_altform-unplated\AppList.png) olabilir.
    /// </summary>
    static ImageSource? FromPackage(string aumid, int px)
    {
        int bang = aumid.IndexOf('!');
        if (bang <= 0) return null; // paketli olmayan AUMID (ör. tarayıcı uygulaması)
        string family = aumid[..bang], appId = aumid[(bang + 1)..];
        try
        {
            var pkg = packages.Value.FindPackagesForUser("", family).FirstOrDefault();
            if (pkg == null) return null;
            string root = pkg.InstalledLocation.Path;
            var doc = System.Xml.Linq.XDocument.Load(Path.Combine(root, "AppxManifest.xml"));
            var app = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "Application" && (string?)e.Attribute("Id") == appId);
            var visual = app?.Descendants().FirstOrDefault(e => e.Name.LocalName == "VisualElements");
            string? logo = (string?)visual?.Attribute("Square44x44Logo") ?? (string?)visual?.Attribute("Square150x150Logo");
            if (string.IsNullOrEmpty(logo)) return null;

            string full = Path.Combine(root, logo);
            // Logonun bulunduğu klasörün en üst nitelikli olmayan klasörü (Assets) taranır
            string dir = Path.GetDirectoryName(full)!, stem = Path.GetFileNameWithoutExtension(full).ToLowerInvariant(), ext = Path.GetExtension(full);
            if (!Directory.Exists(dir)) return null;
            string? best = null; long bestRank = long.MaxValue;
            foreach (var f in Directory.EnumerateFiles(dir, "*" + ext, SearchOption.AllDirectories))
            {
                string name = Path.GetFileNameWithoutExtension(f).ToLowerInvariant();
                if (name != stem && !name.StartsWith(stem + ".", StringComparison.Ordinal)) continue;
                string q = Path.GetRelativePath(dir, f).ToLowerInvariant(); // klasör + dosya adındaki nitelikler
                if (q.Contains("contrast-")) continue;
                int kind = q.Contains("altform-unplated") ? 0 : q.Contains("altform-lightunplated") ? 1 : q.Contains("altform-") ? 9 : 2;
                if (kind == 9) continue;
                int size = Number(q, "targetsize-");
                if (size == 0 && Number(q, "scale-") is int scale and > 0) size = 44 * scale / 100; // ölçek → yaklaşık piksel
                if (size == 0) size = 44;
                long rank = kind * 1_000_000L + (size >= px ? size : 100_000 - size);
                if (rank < bestRank) { bestRank = rank; best = f; }
            }
            return best != null ? FromImageFile(best, px) : null;
        }
        catch { return null; }
    }

    static int Number(string s, string after)
    {
        int i = s.IndexOf(after, StringComparison.Ordinal);
        if (i < 0) return 0;
        int j = i + after.Length, n = 0;
        while (j < s.Length && char.IsDigit(s[j])) n = n * 10 + (s[j++] - '0');
        return n;
    }

    internal static ImageSource? FromShell(string parsingName, int px)
    {
        try
        {
            var iid = typeof(IShellItem).GUID;
            if (SHCreateItemFromParsingName(parsingName, IntPtr.Zero, ref iid, out var item) != 0) return null;
            try
            {
                var factory = (IShellItemImageFactory)item;
                if (factory.GetImage(new SIZE { cx = px, cy = px }, SIIGBF_ICONONLY | SIIGBF_BIGGERSIZEOK, out var hbm) != 0) return null;
                try { return FromHBitmap(hbm); }
                finally { DeleteObject(hbm); }
            }
            finally { Marshal.ReleaseComObject(item); }
        }
        catch { return null; }
    }

    /// <summary>HBITMAP'i saydamlığı koruyarak WPF görüntüsüne çevirir.</summary>
    static BitmapSource? FromHBitmap(IntPtr hbm)
    {
        if (GetObject(hbm, Marshal.SizeOf<BITMAP>(), out var bm) == 0) return null;
        int w = bm.bmWidth, h = bm.bmHeight;
        var bi = new BITMAPINFO
        {
            bmiHeader = new BITMAPINFOHEADER
            {
                biSize = Marshal.SizeOf<BITMAPINFOHEADER>(), biWidth = w, biHeight = -h, // üstten alta
                biPlanes = 1, biBitCount = 32,
            }
        };
        var bits = new byte[w * h * 4];
        var dc = GetDC(IntPtr.Zero);
        try { if (GetDIBits(dc, hbm, 0, (uint)h, bits, ref bi, 0) == 0) return null; }
        finally { ReleaseDC(IntPtr.Zero, dc); }

        // Alfa kanalı hiç yoksa (eski tip simge) tamamen opak say.
        bool anyAlpha = false;
        for (int i = 3; i < bits.Length; i += 4) if (bits[i] != 0) { anyAlpha = true; break; }
        if (!anyAlpha) for (int i = 3; i < bits.Length; i += 4) bits[i] = 255;

        // Shell çoğunlukla "düz" (önceden çarpılmamış) alfa verir. Bunu önceden çarpılmış sanmak,
        // yarı saydam kenar piksellerini olduğundan parlak gösterir: köşelerde beyazımsı hale oluşur.
        // Herhangi bir pikselde renk > alfa ise düz alfadır.
        bool straight = false;
        for (int i = 0; i < bits.Length && !straight; i += 4)
        {
            byte a = bits[i + 3];
            if (bits[i] > a || bits[i + 1] > a || bits[i + 2] > a) straight = true;
        }

        var src = BitmapSource.Create(w, h, 96, 96, straight ? PixelFormats.Bgra32 : PixelFormats.Pbgra32, null, bits, w * 4);
        src.Freeze();
        return src;
    }

    static ImageSource? FromWindow(IntPtr hwnd)
    {
        try
        {
            SendMessageTimeout(hwnd, WM_GETICON, new IntPtr(1) /*ICON_BIG*/, IntPtr.Zero, 0x2 /*ABORTIFHUNG*/, 100, out var hIcon);
            if (hIcon == IntPtr.Zero) hIcon = GetClassLongPtr(hwnd, -14 /*GCLP_HICON*/);
            if (hIcon == IntPtr.Zero) return null;
            var src = Imaging.CreateBitmapSourceFromHIcon(hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            return src;
        }
        catch { return null; }
    }
}
