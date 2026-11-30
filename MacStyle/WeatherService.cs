using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Windows.Media;

namespace MacStyle;

/// <summary>
/// Hava durumu (Open-Meteo: ücretsiz, API anahtarı gerektirmez). Sadece bir hava widget'ı varken ve
/// veri 30 dakikadan eskiyse indirilir; tüm widget'lar aynı veriyi paylaşır.
/// </summary>
internal static class WeatherService
{
    public sealed record Now(double Temp, int Code, bool IsDay, double Max, double Min, DateTime At);

    static readonly HttpClient http = CreateClient();
    static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(30);
    static Task? fetching;
    static DateTime lastAttempt;

    public static Now? Current { get; private set; }
    public static string? LastError { get; private set; }
    /// <summary>Yeni veri geldi ya da indirme başarısız oldu (arayüz iş parçacığında olmayabilir).</summary>
    public static event Action? Updated;

    static HttpClient CreateClient()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("MacStyle");
        return h;
    }

    /// <summary>Veri eskiyse (ya da <paramref name="force"/>) arka planda yeniden indirir.</summary>
    public static void Refresh(bool force = false)
    {
        if (App.Config.WeatherLat is null || App.Config.WeatherLon is null) return;
        if (fetching is { IsCompleted: false }) return;
        if (!force && Current != null && DateTime.Now - Current.At < MaxAge) return;
        // Bağlantı yokken her dakika denemesin
        if (!force && Current == null && DateTime.Now - lastAttempt < TimeSpan.FromMinutes(5)) return;
        fetching = FetchAsync();
    }

    static async Task FetchAsync()
    {
        lastAttempt = DateTime.Now;
        try
        {
            var inv = CultureInfo.InvariantCulture;
            string url = "https://api.open-meteo.com/v1/forecast" +
                $"?latitude={App.Config.WeatherLat!.Value.ToString(inv)}&longitude={App.Config.WeatherLon!.Value.ToString(inv)}" +
                "&current=temperature_2m,weather_code,is_day&daily=temperature_2m_max,temperature_2m_min&timezone=auto&forecast_days=1";
            using var doc = JsonDocument.Parse(await http.GetStringAsync(url).ConfigureAwait(false));
            var cur = doc.RootElement.GetProperty("current");
            var daily = doc.RootElement.GetProperty("daily");
            Current = new Now(
                cur.GetProperty("temperature_2m").GetDouble(),
                cur.GetProperty("weather_code").GetInt32(),
                cur.GetProperty("is_day").GetInt32() == 1,
                daily.GetProperty("temperature_2m_max")[0].GetDouble(),
                daily.GetProperty("temperature_2m_min")[0].GetDouble(),
                DateTime.Now);
            LastError = null;
        }
        catch (Exception ex)
        {
            App.Log(ex);
            LastError = "Bağlantı yok";
        }
        Updated?.Invoke();
    }

    /// <summary>Şehri bulur ve kaydeder. Sorun varsa kullanıcıya gösterilecek kısa açıklamayı döner.</summary>
    public static async Task<string?> SetCityAsync(string city)
    {
        try
        {
            string url = $"https://geocoding-api.open-meteo.com/v1/search?name={Uri.EscapeDataString(city)}&count=1&language=tr&format=json";
            using var doc = JsonDocument.Parse(await http.GetStringAsync(url));
            if (!doc.RootElement.TryGetProperty("results", out var results) || results.GetArrayLength() == 0)
                return "Şehir bulunamadı.";
            var r = results[0];
            App.Config.WeatherPlace = r.GetProperty("name").GetString() ?? city;
            App.Config.WeatherLat = r.GetProperty("latitude").GetDouble();
            App.Config.WeatherLon = r.GetProperty("longitude").GetDouble();
            App.Config.Save();
        }
        catch (Exception ex)
        {
            App.Log(ex);
            return "İnternete bağlanılamadı.";
        }
        Current = null;
        fetching = FetchAsync();
        await fetching;
        return null;
    }

    /// <summary>WMO hava kodu → simge (Segoe UI Symbol), Türkçe açıklama ve simge rengi.</summary>
    public static (string Symbol, string Text, Color Color) Describe(int code, bool day)
    {
        var sun = Color.FromRgb(0xFF, 0xD6, 0x0A);
        var cloud = Color.FromRgb(0xE5, 0xE5, 0xEA);
        var rain = Color.FromRgb(0x64, 0xD2, 0xFF);
        return code switch
        {
            0 => day ? ("☀", "Açık", sun) : ("☾", "Açık", cloud),
            1 => day ? ("⛅", "Az bulutlu", sun) : ("☾", "Az bulutlu", cloud),
            2 => ("⛅", "Parçalı bulutlu", day ? sun : cloud),
            3 => ("☁", "Kapalı", cloud),
            45 or 48 => ("☁", "Sisli", cloud),
            >= 51 and <= 57 => ("☂", "Çisenti", rain),
            >= 61 and <= 67 => ("☔", "Yağmurlu", rain),
            >= 71 and <= 77 => ("❄", "Karlı", cloud),
            >= 80 and <= 82 => ("☔", "Sağanak", rain),
            85 or 86 => ("❄", "Kar sağanağı", cloud),
            >= 95 => ("⚡", "Gök gürültülü", sun),
            _ => ("☁", "Bulutlu", cloud),
        };
    }
}
