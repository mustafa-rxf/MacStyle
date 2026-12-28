using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Controls;
using Microsoft.Win32;

namespace MacStyle;

/// <summary>
/// Uygulamayla gelen Mac tarzı duvar kağıtları (Wallpapers klasörü, tools/wallpapers.py ile üretildi).
/// Seçilen resim kullanıcının klasörüne kopyalanıp Windows duvar kağıdı yapılır; kopyalamak,
/// MacStyle kaldırılsa ya da güncellense bile duvar kağıdının yerinde kalmasını sağlar.
/// Windows değişikliği duyurunca widget'lar ve (açıksa) kilit ekranı da kendiliğinden güncellenir.
/// </summary>
internal static class Wallpapers
{
    static readonly (string File, string Name)[] List =
    {
        // tools/MacWalls.cs ile üretildi
        ("kiyi-dalgasi.jpg", "Kıyı Dalgası"),
        ("kiyi-dalgasi-sabah.jpg", "Kıyı Dalgası (Sabah)"),
        ("kiyi-dalgasi-aksam.jpg", "Kıyı Dalgası (Akşam)"),
        ("kiyi-dalgasi-gece.jpg", "Kıyı Dalgası (Gece)"),
        ("pembe-kanyon.jpg", "Pembe Kanyon"),
        ("turuncu-cicek.jpg", "Turuncu Çiçek"),
        ("dag-golu.jpg", "Dağ Gölü"),
        ("yesil-tepeler.jpg", "Yeşil Tepeler"),
        ("alacakaranlik-tepeleri.jpg", "Alacakaranlık Tepeleri"),
        ("gece-tepeleri.jpg", "Gece Tepeleri"),
        ("sivi-cam.jpg", "Sıvı Cam"),
        ("gun-dogumu-dalgalari.jpg", "Gün Doğumu Dalgaları"),
        ("okyanus-akisi.jpg", "Okyanus Akışı"),
        ("gece-yarisi.jpg", "Gece Yarısı"),
    };

    static string Source => Path.Combine(AppContext.BaseDirectory, "Wallpapers");
    static string Target => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MacStyle", "Wallpapers");

    /// <summary>Uygulamayla gelen resimler (tam yol, ad).</summary>
    public static IEnumerable<(string File, string Name)> Available =>
        List.Select(x => (File: Path.Combine(Source, x.File), x.Name)).Where(x => File.Exists(x.File));

    public static string? CurrentName => Path.GetFileName(CurrentFile());

    /// <summary>Kullanıcının kendi resmi.</summary>
    public static void Browse()
    {
        var d = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Arka plan resmi seç", Filter = "Resimler|*.jpg;*.jpeg;*.png;*.bmp",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
        };
        if (d.ShowDialog() == true) Apply(d.FileName);
    }

    /// <param name="file">Tam yol ya da uygulamayla gelen resmin dosya adı.</param>
    public static void Apply(string file)
    {
        Directory.CreateDirectory(Target);
        string src = Path.Combine(Source, file); // tam yol verilirse Combine onu olduğu gibi döndürür
        string dst = Path.Combine(Target, Path.GetFileName(file));
        if (!string.Equals(Path.GetFullPath(src), Path.GetFullPath(dst), StringComparison.OrdinalIgnoreCase)) File.Copy(src, dst, overwrite: true);
        // "Doldur" yerleşimi: resim ekranı kaplar, oranı bozulmaz
        using (var k = Registry.CurrentUser.CreateSubKey(@"Control Panel\Desktop"))
        {
            k.SetValue("WallpaperStyle", "10");
            k.SetValue("TileWallpaper", "0");
        }
        if (!SystemParametersInfo(SPI_SETDESKWALLPAPER, 0, dst, SPIF_UPDATEINIFILE | SPIF_SENDCHANGE))
            throw new InvalidOperationException("Duvar kağıdı ayarlanamadı.");
    }

    static (string Key, System.Windows.Media.Imaging.BitmapSource Image)? screen;
    /// <summary>Şu anki duvar kağıdı ekran boyutunda (Mission Control'ün arkası); değişene dek bellekte tutulur.</summary>
    public static System.Windows.Media.Imaging.BitmapSource? Screen()
    {
        try
        {
            if (CurrentFile() is not { Length: > 0 } f || !File.Exists(f)) return null;
            string key = f + "|" + File.GetLastWriteTimeUtc(f).Ticks;
            if (screen is { } s && s.Key == key) return s.Image;
            var b = new System.Windows.Media.Imaging.BitmapImage();
            b.BeginInit(); b.UriSource = new Uri(f); b.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            b.CreateOptions = System.Windows.Media.Imaging.BitmapCreateOptions.IgnoreImageCache; // aynı adla değişen resim
            b.DecodePixelWidth = Native.GetSystemMetrics(Native.SM_CXSCREEN);
            b.EndInit(); b.Freeze();
            screen = (key, b);
            return b;
        }
        catch (Exception ex) { App.Log(ex); return null; }
    }

    static string? CurrentFile()
    {
        var sb = new StringBuilder(520);
        return SystemParametersInfo(SPI_GETDESKWALLPAPER, 520, sb, 0) ? sb.ToString() : null;
    }

    const uint SPI_GETDESKWALLPAPER = 0x73, SPI_SETDESKWALLPAPER = 0x14, SPIF_UPDATEINIFILE = 1, SPIF_SENDCHANGE = 2;
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool SystemParametersInfo(uint action, uint param, string value, uint winIni);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool SystemParametersInfo(uint action, uint param, StringBuilder value, uint winIni);
}
