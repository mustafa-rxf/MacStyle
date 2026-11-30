using System.ComponentModel;
using System.Data;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Media;

namespace MacStyle;

public enum SearchKind { App, Setting, Calculator, Files, Web }

public sealed class SearchEntry : INotifyPropertyChanged
{
    public required string Name { get; init; }
    public string Subtitle { get; init; } = "";
    public SearchKind Kind { get; init; }
    public string Launch { get; init; } = "";
    public string? Id { get; init; }
    public string Glyph { get; init; } = "";
    internal string Norm { get; init; } = "";

    ImageSource? icon;
    public ImageSource? Icon { get => icon; set { icon = value; PropertyChanged?.Invoke(this, new(nameof(Icon))); PropertyChanged?.Invoke(this, new(nameof(HasIcon))); } }
    public bool HasIcon => icon != null;
    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>
/// Arama dizini. Uygulama listesi sadece arama ilk açıldığında bir kez taranır ve bellekte tutulur;
/// arka planda sürekli dizinleme yapılmaz (Windows Search'ün aksine pil harcamaz).
/// </summary>
internal static class SearchIndex
{
    static List<SearchEntry> apps = new();
    static Task? loading;

    public static Task EnsureLoaded() => loading ??= Task.Run(Load);

    /// <summary>Taranan uygulamalar (Launchpad için). Liste her taramada yenisiyle değiştirilir, değiştirilmez.</summary>
    public static IReadOnlyList<SearchEntry> Apps => apps;

    /// <summary>Uygulamanın aramaya uygunluk puanı (0 = eşleşmiyor).</summary>
    public static int Match(string query, SearchEntry e) => Score(Normalize(query.Trim()), e.Norm);

    /// <summary>Yeni kurulan uygulamalar görünsün diye arama her açıldığında arka planda tazelenir.</summary>
    public static void RefreshInBackground()
    {
        if (loading is { IsCompleted: true }) loading = Task.Run(Load);
    }

    static readonly (string name, string uri, string keywords)[] Settings =
    {
        ("Wi-Fi", "ms-settings:network-wifi", "ağ internet kablosuz"),
        ("Bluetooth ve Cihazlar", "ms-settings:bluetooth", "kulaklık mouse fare"),
        ("Ekran", "ms-settings:display", "çözünürlük parlaklık yenileme hızı hz monitör"),
        ("Ses", "ms-settings:sound", "hoparlör mikrofon"),
        ("Pil ve Güç", "ms-settings:batterysaver", "enerji tasarrufu şarj"),
        ("Bildirimler", "ms-settings:notifications", "rahatsız etmeyin odak"),
        ("Uygulamalar", "ms-settings:appsfeatures", "kaldır program yüklü"),
        ("Başlangıç Uygulamaları", "ms-settings:startupapps", "açılış otomatik"),
        ("Windows Update", "ms-settings:windowsupdate", "güncelleme güncelleştirme"),
        ("Kişiselleştirme", "ms-settings:personalization", "tema renk"),
        ("Arka Plan", "ms-settings:personalization-background", "duvar kağıdı"),
        ("Renkler", "ms-settings:colors", "karanlık mod açık mod vurgu"),
        ("Fare", "ms-settings:mousetouchpad", "imleç"),
        ("Dokunmatik Yüzey", "ms-settings:devices-touchpad", "touchpad hareket"),
        ("Klavye", "ms-settings:keyboard", "dil giriş"),
        ("Tarih ve Saat", "ms-settings:dateandtime", "saat dilimi"),
        ("Dil ve Bölge", "ms-settings:regionlanguage", "türkçe"),
        ("Depolama", "ms-settings:storagesense", "disk alan temizleme"),
        ("Gizlilik ve Güvenlik", "ms-settings:privacy", "izin kamera konum"),
        ("Konum", "ms-settings:privacy-location", "gps"),
        ("Hesaplar", "ms-settings:yourinfo", "kullanıcı profil"),
        ("Yazıcılar ve Tarayıcılar", "ms-settings:printers", "yazıcı"),
        ("Hakkında", "ms-settings:about", "sistem bilgisi bilgisayar ad"),
        ("Varsayılan Uygulamalar", "ms-settings:defaultapps", "tarayıcı varsayılan"),
        ("Odak / Rahatsız Etmeyin", "ms-settings:quiethours", "sessiz"),
    };

    static void Load()
    {
        var list = new List<SearchEntry>();
        var seen = new HashSet<string>();

        // 1) Başlat menüsü kısayolları (klasik masaüstü uygulamaları)
        foreach (var root in new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
            Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
        })
        {
            if (!Directory.Exists(root)) continue;
            // Türkçe Windows'ta Başlat menüsünde erişimi kapalı eski bağlantı klasörleri var ("Programlar" → Programs).
            // Bunlara çarpınca tüm tarama hata verip HİÇBİR kısayol eklenmiyordu: atla, erişilemeyeni yok say.
            var opts = new EnumerationOptions
            {
                RecurseSubdirectories = true, IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System,
            };
            List<string> files;
            try
            {
                files = Directory.EnumerateFiles(root, "*.lnk", opts)
                    .Concat(Directory.EnumerateFiles(root, "*.url", opts).Where(IsAppUrl)) // Steam/Epic oyunları
                    .ToList();
            }
            catch (Exception ex) { App.Log(ex); continue; }
            foreach (var f in files)
            {
                var name = Path.GetFileNameWithoutExtension(f);
                var norm = Normalize(name);
                if (norm.Contains("uninstall") || norm.Contains("kaldir") || norm.Contains("readme") || norm.Contains("help")) continue;
                if (!seen.Add(norm)) continue;
                list.Add(new SearchEntry { Name = name, Kind = SearchKind.App, Launch = f, Id = f, Subtitle = "Uygulama", Norm = norm });
            }
        }

        // 2) Store / paketli uygulamalar (Hesap Makinesi, Terminal, Ayarlar, WhatsApp ...)
        try
        {
            var pm = new Windows.Management.Deployment.PackageManager();
            foreach (var pkg in pm.FindPackagesForUser(""))
            {
                try
                {
                    if (pkg.IsFramework || pkg.IsResourcePackage) continue;
                    foreach (var entry in pkg.GetAppListEntries())
                    {
                        var name = entry.DisplayInfo.DisplayName;
                        if (string.IsNullOrWhiteSpace(name)) continue;
                        var norm = Normalize(name);
                        if (!seen.Add(norm)) continue;
                        list.Add(new SearchEntry
                        {
                            Name = name, Kind = SearchKind.App, Subtitle = "Uygulama", Norm = norm,
                            Launch = @"shell:AppsFolder\" + entry.AppUserModelId, Id = "aumid:" + entry.AppUserModelId,
                        });
                    }
                }
                catch { }
            }
        }
        catch (Exception ex) { App.Log(ex); }

        apps = list;
    }

    /// <summary>İnternet kısayolu bir uygulamayı mı açıyor (steam://, com.epicgames.launcher:// ...) yoksa web sayfası mı.</summary>
    static bool IsAppUrl(string file)
    {
        try
        {
            foreach (var line in File.ReadLines(file))
                if (line.StartsWith("URL=", StringComparison.OrdinalIgnoreCase))
                    return !line[4..].StartsWith("http", StringComparison.OrdinalIgnoreCase);
        }
        catch { }
        return false;
    }

    public static List<SearchEntry> Query(string text)
    {
        var results = new List<SearchEntry>();
        var q = Normalize(text.Trim());
        if (q.Length == 0) return results;

        if (TryCalculate(text, out var value))
            results.Add(new SearchEntry
            {
                Name = "= " + value, Subtitle = "Hesap Makinesi — Enter ile kopyala", Kind = SearchKind.Calculator,
                Launch = value, Glyph = "",
            });

        results.AddRange(apps
            .Select(a => (a, s: Score(q, a.Norm)))
            .Where(x => x.s > 0)
            .OrderByDescending(x => x.s).ThenBy(x => x.a.Name.Length)
            .Take(6).Select(x => x.a));

        results.AddRange(Settings
            .Select(s => (s, score: Math.Max(Score(q, Normalize(s.name)), Score(q, Normalize(s.keywords)) - 15)))
            .Where(x => x.score > 0)
            .OrderByDescending(x => x.score)
            .Take(3)
            .Select(x => new SearchEntry { Name = x.s.name, Subtitle = "Sistem Ayarları", Kind = SearchKind.Setting, Launch = x.s.uri, Glyph = "" }));

        var t = text.Trim();
        results.Add(new SearchEntry { Name = $"“{t}” için dosyalarda ara", Subtitle = "Dosya Gezgini", Kind = SearchKind.Files, Launch = t, Glyph = "" });
        results.Add(new SearchEntry { Name = $"“{t}” için web'de ara", Subtitle = "Tarayıcı", Kind = SearchKind.Web, Launch = t, Glyph = "" });
        return results;
    }

    /// <summary>0 = eşleşme yok. Baş harfleri ("vsc" → Visual Studio Code) ve Türkçe karakterleri ("sifre" → şifre) tanır.</summary>
    static int Score(string q, string n)
    {
        if (n == q) return 100;
        if (n.StartsWith(q)) return 85;
        var words = n.Split(new[] { ' ', '-', '_', '.', '(', ')' }, StringSplitOptions.RemoveEmptyEntries);
        if (words.Any(w => w.StartsWith(q))) return 70;
        if (q.Length >= 2 && new string(words.Select(w => w[0]).ToArray()).StartsWith(q)) return 60;
        if (n.Contains(q)) return 45;
        // sırayla geçen harfler (ör. "spfy" → spotify)
        int i = 0;
        foreach (var c in n) if (i < q.Length && c == q[i]) i++;
        return i == q.Length && q.Length >= 3 ? 20 : 0;
    }

    static readonly CultureInfo Tr = new("tr-TR");

    public static string Normalize(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s.ToLower(Tr))
            sb.Append(ch switch { 'ı' => 'i', 'ş' => 's', 'ğ' => 'g', 'ü' => 'u', 'ö' => 'o', 'ç' => 'c', 'â' => 'a', 'î' => 'i', 'û' => 'u', _ => ch });
        return sb.ToString();
    }

    static readonly Regex MathExpr = new(@"^[\d\s+\-*/().,%^]+$");

    static bool TryCalculate(string text, out string result)
    {
        result = "";
        var t = text.Trim();
        if (!MathExpr.IsMatch(t) || !t.Any(c => "+-*/%".Contains(c)) || !t.Any(char.IsDigit)) return false;
        try
        {
            var expr = t.Replace(',', '.');
            var v = Convert.ToDouble(new DataTable().Compute(expr, null), CultureInfo.InvariantCulture);
            if (double.IsNaN(v) || double.IsInfinity(v)) return false;
            result = v.ToString("0.##########", CultureInfo.CurrentCulture);
            return true;
        }
        catch { return false; }
    }
}
