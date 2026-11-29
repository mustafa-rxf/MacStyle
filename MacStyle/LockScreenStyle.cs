using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;
using Windows.Storage;
using Windows.System.UserProfile;

namespace MacStyle;

/// <summary>
/// "Mac tarzı kilit ekranı": Windows'un kilit ekranını macOS'a yaklaştırır (kilit ekranının kendisi
/// değiştirilemez, sadece ayarları):
///  • kilit ekranı resmi = masaüstü duvar kağıdı (duvar kağıdı değişince o da güncellenir)
///  • Windows Spotlight resimleri ve "eğlenceli bilgiler/ipuçları" kapalı
/// Açarken önceki ayarlar yedeklenir, kapatınca geri yüklenir. Yönetici izni gerekmez.
/// </summary>
internal static class LockScreenStyle
{
    const string Cdm = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
    // Spotlight resimleri, resmin üstündeki "eğlenceli bilgiler" ve kilit ekranı ipuçları
    static readonly string[] Values = { "RotatingLockScreenEnabled", "RotatingLockScreenOverlayEnabled", "SubscribedContent-338387Enabled" };

    static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MacStyle");
    static string BackupFile => Path.Combine(Dir, "lockscreen-backup.json");

    sealed class Backup
    {
        public Dictionary<string, int?> Values { get; set; } = new();
        public string? Image { get; set; }
    }

    public static bool Enabled => App.Config.MacLockScreen;

    public static async Task<string?> EnableAsync()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            if (!File.Exists(BackupFile))
            {
                var b = new Backup();
                using (var k = Registry.CurrentUser.OpenSubKey(Cdm))
                    foreach (var v in Values) b.Values[v] = k?.GetValue(v) as int?;
                b.Image = SaveCurrentImage();
                File.WriteAllText(BackupFile, JsonSerializer.Serialize(b));
            }
            using (var k = Registry.CurrentUser.CreateSubKey(Cdm))
                foreach (var v in Values) k.SetValue(v, 0, RegistryValueKind.DWord);

            await ApplyWallpaperAsync(force: true);
            App.Config.MacLockScreen = true;
            App.Config.Save();
            return null;
        }
        catch (Exception ex)
        {
            App.Log(ex);
            return "Kilit ekranı ayarlanamadı: " + ex.Message;
        }
    }

    public static async Task<string?> DisableAsync()
    {
        App.Config.MacLockScreen = false;
        App.Config.Save();
        try
        {
            if (!File.Exists(BackupFile)) return null;
            var b = JsonSerializer.Deserialize<Backup>(File.ReadAllText(BackupFile)) ?? new Backup();
            if (b.Image != null && File.Exists(b.Image))
                await LockScreen.SetImageFileAsync(await StorageFile.GetFileFromPathAsync(b.Image));
            using (var k = Registry.CurrentUser.CreateSubKey(Cdm))
                foreach (var (name, value) in b.Values)
                    if (value is int i) k.SetValue(name, i, RegistryValueKind.DWord); else k.DeleteValue(name, false);
            File.Delete(BackupFile);
            return null;
        }
        catch (Exception ex)
        {
            App.Log(ex);
            return "Önceki kilit ekranı geri yüklenemedi: " + ex.Message;
        }
    }

    /// <summary>Şu anki kilit ekranı resmini yedek klasörüne kopyalar (geri dönüş için).</summary>
    static string? SaveCurrentImage()
    {
        try
        {
            using var s = LockScreen.GetImageStream();
            if (s == null) return null;
            string file = Path.Combine(Dir, "lockscreen-original.jpg");
            using var dst = File.Create(file);
            s.AsStreamForRead().CopyTo(dst);
            return file;
        }
        catch (Exception ex) { App.Log(ex); return null; }
    }

    static string? lastApplied;

    /// <summary>Kilit ekranı resmini masaüstü duvar kağıdı yapar (değişmediyse bir şey yapmaz).</summary>
    public static async Task ApplyWallpaperAsync(bool force = false)
    {
        string? src = WallpaperFile();
        if (src == null) return;
        var info = new FileInfo(src);
        string stamp = $"{src}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
        if (!force && stamp == lastApplied) return;

        // Windows dosyayı kendi kopyalar; kendi kopyamızı veriyoruz ki uzantısız (TranscodedWallpaper) dosyalar da olsun
        Directory.CreateDirectory(Dir);
        string ext = Path.GetExtension(src) is { Length: > 0 } e ? e : ".jpg";
        string copy = Path.Combine(Dir, "lockscreen" + ext);
        File.Copy(src, copy, overwrite: true);
        await LockScreen.SetImageFileAsync(await StorageFile.GetFileFromPathAsync(copy));
        lastApplied = stamp;
    }

    /// <summary>Duvar kağıdı değişince çağrılır.</summary>
    public static async void OnWallpaperChanged()
    {
        if (!Enabled || Showcase.Active) return;
        try { await ApplyWallpaperAsync(); }
        catch (Exception ex) { App.Log(ex); }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool SystemParametersInfo(uint action, uint param, StringBuilder buf, uint winIni);

    static string? WallpaperFile()
    {
        var sb = new StringBuilder(520);
        SystemParametersInfo(0x73 /*SPI_GETDESKWALLPAPER*/, 520, sb, 0);
        string p = sb.ToString();
        if (p.Length > 0 && File.Exists(p)) return p;
        // Slayt gösterisi/düz renk dışındaki durumlarda Windows'un kullandığı kopya
        string t = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Themes\TranscodedWallpaper");
        return File.Exists(t) ? t : null;
    }
}
