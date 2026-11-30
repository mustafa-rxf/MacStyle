using System.Text.Json;
using System.Text.Json.Serialization;

namespace MacStyle;

public sealed class PinnedApp
{
    public string Name { get; set; } = "";
    /// <summary>Açılacak şey: exe/lnk yolu, klasör, "ms-settings:" gibi URI veya "shell:AppsFolder\AUMID".</summary>
    public string Launch { get; set; } = "";
    /// <summary>Çalışan pencereleri eşleştirmek için kimlik: exe yolu ya da "aumid:..."</summary>
    public string? Id { get; set; }
    /// <summary>Özel simge dosyası (ör. Edge'e sabitlenmiş sitenin simgesi).</summary>
    public string? Icon { get; set; }
}

public sealed class WidgetConfig
{
    public string Type { get; set; } = "Clock";
    public double X { get; set; }
    public double Y { get; set; }
    public string? Text { get; set; }
    public bool ShowLyrics { get; set; } = true;
}

public sealed class Config
{
    public int IconSize { get; set; } = 40;
    public double Magnification { get; set; } = 1.25;
    public bool HideWindowsTaskbar { get; set; } = true;
    /// <summary>Alt+Tab yerine macOS tarzı uygulama değiştirici.</summary>
    public bool MacAltTab { get; set; } = true;
    /// <summary>Kilit ekranı resmi = duvar kağıdı, Spotlight ve ipuçları kapalı (bkz. LockScreenStyle).</summary>
    public bool MacLockScreen { get; set; }
    /// <summary>Pencere yapıştırma kapatma + serbest masaüstü simgeleri bir kez uygulandı mı?</summary>
    public bool MacTweaksApplied { get; set; }
    /// <summary>Dock gizli durur, fare ekranın alt kenarına gelince çıkar (macOS "Dock'u otomatik gizle").</summary>
    public bool DockAutoHide { get; set; } = true;
    /// <summary>Otomatik gizleme kapalıyken: büyütülmüş pencereler Dock'un üstünde bitsin mi?</summary>
    public bool ReserveDockSpace { get; set; } = false;
    /// <summary>Bulanık (buzlu cam) arka plan. Enerji tasarrufu açılınca otomatik kapanır.</summary>
    public bool Translucent { get; set; } = true;
    /// <summary>GitHub'da yeni sürüm çıkınca kendini güncellesin.</summary>
    public bool AutoUpdate { get; set; } = true;
    public bool ShowBatteryPercent { get; set; } = true;
    public string ClockFormat { get; set; } = "ddd d MMM  HH:mm";
    public List<PinnedApp> Pinned { get; set; } = new();
    /// <summary>Dock'a bir kez eklenmiş görev çubuğu sabitlemeleri (Dock'tan çıkarılan geri eklenmesin).</summary>
    public List<string> TaskbarPinsSeen { get; set; } = new();
    /// <summary>Masaüstü widget'ları (tür + konum).</summary>
    public List<WidgetConfig> Widgets { get; set; } = new();
    /// <summary>Masaüstünün boş yerine sağ tıklayınca Windows menüsü yerine Mac tarzı (Liquid Glass) menü.</summary>
    public bool MacDesktopMenu { get; set; } = true;
    /// <summary>Bildirimler macOS gibi sağ üstten gelsin (Windows'un sağ alttaki balonları gizlenir).</summary>
    public bool MacNotifications { get; set; } = true;
    /// <summary>MacStyle'ın gizlemeden önceki Rahatsız Etme profili (kapanınca geri yüklenir).</summary>
    public string? QuietHoursBackup { get; set; }
    /// <summary>Kilit ekranı teması: sonoma, tahoe, minimal, vertical.</summary>
    public string LockTheme { get; set; } = "sonoma";
    /// <summary>Kilit ekranında dakika değişince saat kayarak belirsin.</summary>
    public bool LockAnimate { get; set; } = true;
    /// <summary>Hava durumu widget'ının şehri (Open-Meteo ile bulunur).</summary>
    public string? WeatherPlace { get; set; }
    public double? WeatherLat { get; set; }
    public double? WeatherLon { get; set; }

    [JsonIgnore] public static string Dir { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MacStyle");
    [JsonIgnore] public static string FilePath => Path.Combine(Dir, "config.json");

    static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static Config Load()
    {
        Directory.CreateDirectory(Dir);
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<Config>(File.ReadAllText(FilePath), Json) ?? Defaults();
        }
        catch (Exception ex) { App.Log(ex); }
        var c = Defaults();
        c.Save();
        return c;
    }

    public void Save()
    {
        if (Showcase.Active) return; // README görselleri üretilirken kullanıcının ayarlarına dokunma
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
        }
        catch (Exception ex) { App.Log(ex); }
    }

    static Config Defaults()
    {
        var c = new Config();
        string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        void Exe(string name, params string[] candidates)
        {
            foreach (var p in candidates)
                if (File.Exists(p)) { c.Pinned.Add(new PinnedApp { Name = name, Launch = p, Id = p }); return; }
        }
        void Packaged(string name, string aumid, string? launch = null)
        {
            if (!IconLoader.ShellItemExists(@"shell:AppsFolder\" + aumid)) return;
            c.Pinned.Add(new PinnedApp { Name = name, Launch = launch ?? @"shell:AppsFolder\" + aumid, Id = "aumid:" + aumid });
        }

        Exe("Dosya Gezgini", Path.Combine(win, "explorer.exe"));
        Exe("Microsoft Edge", Path.Combine(pf86, @"Microsoft\Edge\Application\msedge.exe"), Path.Combine(pf, @"Microsoft\Edge\Application\msedge.exe"));
        Exe("Google Chrome", Path.Combine(pf, @"Google\Chrome\Application\chrome.exe"), Path.Combine(local, @"Google\Chrome\Application\chrome.exe"));
        Exe("Firefox", Path.Combine(pf, @"Mozilla Firefox\firefox.exe"));
        Exe("Brave", Path.Combine(pf, @"BraveSoftware\Brave-Browser\Application\brave.exe"));
        Exe("Visual Studio Code", Path.Combine(local, @"Programs\Microsoft VS Code\Code.exe"), Path.Combine(pf, @"Microsoft VS Code\Code.exe"));
        Exe("Spotify", Path.Combine(roaming, @"Spotify\Spotify.exe"));
        Packaged("Terminal", "Microsoft.WindowsTerminal_8wekyb3d8bbwe!App");
        Packaged("Hesap Makinesi", "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App");
        Packaged("Ayarlar", "windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel", "ms-settings:");
        return c;
    }
}
