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
        ("alacakaranlik-tepeleri.jpg", "Alacakaranlık Tepeleri"),
        ("gece-tepeleri.jpg", "Gece Tepeleri"),
        ("sivi-cam.jpg", "Sıvı Cam"),
        ("gun-dogumu-dalgalari.jpg", "Gün Doğumu Dalgaları"),
        ("okyanus-akisi.jpg", "Okyanus Akışı"),
        ("gece-yarisi.jpg", "Gece Yarısı"),
    };

    static string Source => Path.Combine(AppContext.BaseDirectory, "Wallpapers");
    static string Target => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MacStyle", "Wallpapers");

    public static MenuItem BuildMenu(Func<string, Action, MenuItem> item)
    {
        var menu = new MenuItem { Header = "Duvar Kağıdı" };
        string? current = Path.GetFileName(CurrentFile());
        foreach (var (file, name) in List)
        {
            if (!File.Exists(Path.Combine(Source, file))) continue;
            var mi = item(name, () => Apply(file));
            mi.IsCheckable = true;
            mi.IsChecked = string.Equals(file, current, StringComparison.OrdinalIgnoreCase);
            menu.Items.Add(mi);
        }
        if (menu.Items.Count > 0) menu.Items.Add(new Separator());
        menu.Items.Add(item("Diğer Duvar Kağıtları…", () =>
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:personalization-background") { UseShellExecute = true })));
        return menu;
    }

    public static void Apply(string file)
    {
        Directory.CreateDirectory(Target);
        string dst = Path.Combine(Target, file);
        File.Copy(Path.Combine(Source, file), dst, overwrite: true);

        // "Doldur" yerleşimi: resim ekranı kaplar, oranı bozulmaz
        using (var k = Registry.CurrentUser.CreateSubKey(@"Control Panel\Desktop"))
        {
            k.SetValue("WallpaperStyle", "10");
            k.SetValue("TileWallpaper", "0");
        }
        if (!SystemParametersInfo(SPI_SETDESKWALLPAPER, 0, dst, SPIF_UPDATEINIFILE | SPIF_SENDCHANGE))
            throw new InvalidOperationException("Duvar kağıdı ayarlanamadı.");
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
