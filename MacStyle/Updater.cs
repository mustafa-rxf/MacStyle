using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace MacStyle;

/// <summary>
/// GitHub Releases üzerinden otomatik güncelleme. Pil dostu: kendi zamanlayıcısı yok.
///  • Açılıştan ~1 dk sonra, sonra ekran açıkken saatte bir (menü çubuğu saatinin dakika tikiyle) son sürüme bakar.
///    İstek ETag ile yapılır; değişiklik yoksa GitHub boş "304" döner.
///  • Yeni sürüm varsa kurulum dosyasını arka planda indirir; boyutunu ve SHA-256 özetini doğrular.
///  • Kullanıcı birkaç dakika boşta kalınca (ya da bir sonraki açılışta) sessizce kurar. Kurulum çalışan
///    MacStyle'ı kapatır, dosyaları değiştirir ve yeni sürümü yeniden başlatır.
/// Sadece kurulumla yüklenmiş kopyada çalışır; geliştirme derlemesi kendini güncellemez.
/// </summary>
internal static class Updater
{
    public const string Repo = "mustafa-rxf/MacStyle";
    const string LatestApi = "https://api.github.com/repos/" + Repo + "/releases/latest";
    const int CheckEveryMinutes = 60;
    const double IdleMinutesBeforeInstall = 2;

    // Geliştirme/test: başka bir sürüm kaynağı (ör. http://127.0.0.1:8765/latest.json) ve hemen denetle
    static readonly string? FeedOverride = Environment.GetEnvironmentVariable("MACSTYLE_UPDATE_FEED");
    static string Feed => FeedOverride ?? LatestApi;

    static readonly HttpClient http = CreateClient();
    static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MacStyle", "updates");
    static string AttemptFile => Path.Combine(Dir, "attempt.txt");

    static EntityTagHeaderValue? etag;
    static int minutesSinceCheck;
    static bool started, busy;

    public static Version Current { get; } = Normalize(Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(0, 0, 0));
    /// <summary>Kurulumla yüklenmiş mi (klasörde Inno Setup kaldırıcısı var).</summary>
    public static bool Installed { get; } = File.Exists(Path.Combine(AppContext.BaseDirectory, "unins000.exe"));
    /// <summary>İndirilmiş, kurulmayı bekleyen güncelleme.</summary>
    public static (Version Version, string File)? Pending { get; private set; }

    static HttpClient CreateClient()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("MacStyle-Updater");
        return h;
    }

    static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    public static void Start()
    {
        if (started || !Installed) return;
        started = true;
        CleanUp();
        FindPending();
        minutesSinceCheck = CheckEveryMinutes - 1; // ilk denetim ~1 dk sonra
        App.MinuteTick += OnMinute;
        // Önceki oturumda inmiş güncelleme: hemen kur (oturum açılışında kesinti en kısa)
        if (Pending is { } p && App.Config.AutoUpdate && !RecentlyAttempted(p.Version)) Install();
        else if (Environment.GetEnvironmentVariable("MACSTYLE_UPDATE_NOW") == "1") _ = CheckAsync(manual: true);
    }

    static void OnMinute()
    {
        if (!App.Config.AutoUpdate) return;
        if (Pending is { } p)
        {
            // Kullanıcı çalışırken menü çubuğu/Dock birkaç saniye kaybolmasın: boşta kalmasını bekle
            if (IdleMinutes() >= IdleMinutesBeforeInstall && !App.IsFullscreen && !RecentlyAttempted(p.Version)) Install();
            return;
        }
        if (++minutesSinceCheck >= CheckEveryMinutes) { minutesSinceCheck = 0; _ = CheckAsync(manual: false); }
    }

    /// <summary>
    /// Son sürüme bakar, yeniyse indirir. Elle denetimde inen güncelleme hemen kurulur.
    /// Kullanıcıya gösterilecek kısa bir sonuç döner (kurulum başladıysa null).
    /// </summary>
    public static async Task<string?> CheckAsync(bool manual, Action<Version>? downloading = null)
    {
        if (busy) return "Güncelleme zaten denetleniyor.";
        busy = true;
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, Feed);
            req.Headers.Accept.ParseAdd("application/vnd.github+json");
            if (etag != null) req.Headers.IfNoneMatch.Add(etag);
            using var res = await http.SendAsync(req);
            if (res.StatusCode == HttpStatusCode.NotModified) return UpToDate();
            res.EnsureSuccessStatusCode();
            var tag = res.Headers.ETag;

            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            var root = doc.RootElement;
            if (!Version.TryParse(root.GetProperty("tag_name").GetString()?.TrimStart('v', 'V'), out var latest))
                return "Sürüm bilgisi okunamadı.";
            latest = Normalize(latest);
            if (latest <= Current) { etag = tag; return UpToDate(); }

            foreach (var a in root.GetProperty("assets").EnumerateArray())
            {
                string name = a.GetProperty("name").GetString() ?? "";
                string url = a.GetProperty("browser_download_url").GetString() ?? "";
                if (!name.StartsWith("MacStyle-Setup", StringComparison.OrdinalIgnoreCase) ||
                    !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !Trusted(url)) continue;
                long size = a.GetProperty("size").GetInt64();
                string? digest = a.TryGetProperty("digest", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null;

                downloading?.Invoke(latest);
                var file = await DownloadAsync(url, latest, size, digest);
                Pending = (latest, file);
                App.Log($"Güncelleme indirildi: {latest.ToString(3)}");
                if (manual) { Install(); return null; }
                return $"MacStyle {latest.ToString(3)} indirildi; bilgisayar boştayken kurulacak.";
            }
            return "Yeni sürümün kurulum dosyası bulunamadı.";
        }
        catch (Exception ex)
        {
            App.Log(ex);
            return "Güncelleme denetlenemedi. İnternet bağlantınızı kontrol edin.";
        }
        finally { busy = false; }
    }

    static string UpToDate() => $"MacStyle güncel (sürüm {Current.ToString(3)}).";

    /// <summary>Sadece bu projenin GitHub sürüm dosyaları (testte yerel kaynak).</summary>
    static bool Trusted(string url) =>
        url.StartsWith($"https://github.com/{Repo}/releases/download/", StringComparison.OrdinalIgnoreCase)
        || FeedOverride != null && url.StartsWith("http://127.0.0.1:", StringComparison.OrdinalIgnoreCase);

    static async Task<string> DownloadAsync(string url, Version v, long size, string? digest)
    {
        Directory.CreateDirectory(Dir);
        string file = Path.Combine(Dir, $"MacStyle-Setup-{v.ToString(3)}.exe");
        if (File.Exists(file) && new FileInfo(file).Length == size && await VerifyAsync(file, digest).ConfigureAwait(false)) return file;

        string part = file + ".part";
        using (var res = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false))
        {
            res.EnsureSuccessStatusCode();
            await using var src = await res.Content.ReadAsStreamAsync().ConfigureAwait(false);
            await using var dst = File.Create(part);
            await src.CopyToAsync(dst).ConfigureAwait(false);
        }
        if (new FileInfo(part).Length != size) { File.Delete(part); throw new InvalidDataException("Güncelleme eksik indi."); }
        if (!await VerifyAsync(part, digest).ConfigureAwait(false)) { File.Delete(part); throw new InvalidDataException("Güncellemenin özeti tutmuyor."); }
        File.Move(part, file, overwrite: true);
        return file;
    }

    /// <summary>GitHub'ın verdiği SHA-256 özetiyle karşılaştırır (özet yoksa HTTPS'e güvenilir).</summary>
    static async Task<bool> VerifyAsync(string file, string? digest)
    {
        if (string.IsNullOrEmpty(digest) || !digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) return true;
        await using var f = File.OpenRead(file);
        var hash = Convert.ToHexString(await SHA256.HashDataAsync(f).ConfigureAwait(false));
        return hash.Equals(digest[7..], StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// İnen kurulumu sessizce çalıştırır. Kurulum çalışan MacStyle'ı kapatır (görev çubuğu geri gelir),
    /// dosyaları değiştirir ve bitince MacStyle'ı yeniden başlatır (başarısız olsa bile eski sürümü).
    /// </summary>
    public static void Install()
    {
        if (Pending is not { } p || !File.Exists(p.File)) return;
        try
        {
            File.WriteAllText(AttemptFile, $"{p.Version.ToString(3)}|{DateTime.UtcNow:o}");
            string log = Path.Combine(Dir, "install.log");
            Process.Start(new ProcessStartInfo(p.File, $"/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /restart=1 /LOG=\"{log}\"") { UseShellExecute = true });
        }
        catch (Exception ex) { App.Log(ex); }
    }

    /// <summary>Aynı sürüm son 6 saatte denendiyse tekrar deneme (kurulum başarısızsa sürekli yeniden başlamasın).</summary>
    static bool RecentlyAttempted(Version v)
    {
        try
        {
            var parts = File.ReadAllText(AttemptFile).Split('|');
            return parts.Length == 2 && parts[0] == v.ToString(3)
                && DateTime.TryParse(parts[1], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t)
                && DateTime.UtcNow - t < TimeSpan.FromHours(6);
        }
        catch { return false; }
    }

    /// <summary>Kurulmuş (eski) güncelleme dosyalarını ve yarım inenleri siler.</summary>
    static void CleanUp()
    {
        try
        {
            if (!Directory.Exists(Dir)) return;
            foreach (var f in Directory.GetFiles(Dir, "*.part")) File.Delete(f);
            foreach (var f in Directory.GetFiles(Dir, "MacStyle-Setup-*.exe"))
                if (VersionOf(f) is not { } v || v <= Current) File.Delete(f);
        }
        catch (Exception ex) { App.Log(ex); }
    }

    static void FindPending()
    {
        try
        {
            if (!Directory.Exists(Dir)) return;
            foreach (var f in Directory.GetFiles(Dir, "MacStyle-Setup-*.exe"))
                if (VersionOf(f) is { } v && v > Current && (Pending == null || v > Pending.Value.Version))
                    Pending = (v, f);
        }
        catch { }
    }

    static Version? VersionOf(string file) =>
        Version.TryParse(Path.GetFileNameWithoutExtension(file)["MacStyle-Setup-".Length..], out var v) ? Normalize(v) : null;

    [StructLayout(LayoutKind.Sequential)] struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO info);

    static double IdleMinutes()
    {
        var li = new LASTINPUTINFO { cbSize = 8 };
        return GetLastInputInfo(ref li) ? unchecked((uint)Environment.TickCount - li.dwTime) / 60000.0 : 0;
    }
}
