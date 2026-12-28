namespace MacStyle;

/// <summary>
/// Dinamik duvar kağıdı: Kıyı Dalgası sabah, gündüz, akşam ve gece hâlleriyle gün boyunca değişir. Hava durumu widget'ında
/// şehir seçiliyse o yerin gerçek gün doğumu ve batımı kullanılır, değilse 07:00 ve 19:00. Dakikada bir saate bakar.
/// </summary>
internal static class DynamicWallpaper
{
    static readonly string[] Files = { "kiyi-dalgasi-sabah.jpg", "kiyi-dalgasi.jpg", "kiyi-dalgasi-aksam.jpg", "kiyi-dalgasi-gece.jpg" };
    static bool wired;

    public static void Start()
    {
        if (!wired) { wired = true; App.MinuteTick += Tick; }
        Tick();
    }

    public static void Set(bool on)
    {
        App.Config.DynamicWallpaper = on;
        App.Config.Save();
        if (on) Apply();
    }

    static void Tick()
    {
        if (!App.Config.DynamicWallpaper) return;
        // Kullanıcı bu arada (Windows'tan da olsa) başka bir resim seçtiyse karışma
        if (!Files.Contains(Wallpapers.CurrentName, StringComparer.OrdinalIgnoreCase)) { Set(false); return; }
        Apply();
    }

    static void Apply()
    {
        try
        {
            string file = FileFor(DateTime.Now, App.Config.WeatherLat, App.Config.WeatherLon);
            if (!string.Equals(Wallpapers.CurrentName, file, StringComparison.OrdinalIgnoreCase)) Wallpapers.Apply(file);
        }
        catch (Exception ex) { App.Log(ex); }
    }

    internal static string FileFor(DateTime now, double? lat, double? lon)
    {
        var (rise, set) = lat is { } a && lon is { } b ? SunTimes(now.Date, a, b, TimeZoneInfo.Local.GetUtcOffset(now).TotalHours) : (7.0, 19.0);
        double h = now.TimeOfDay.TotalHours;
        return h < rise - 0.5 || h >= set + 0.75 ? Files[3] : h < rise + 2 ? Files[0] : h < set - 1.25 ? Files[1] : Files[2];
    }

    /// <summary>Gün doğumu ve batımı (yerel saat, saat cinsinden). Kutuplardaki kesintisiz gündüz/gece için de anlamlı sınır verir.</summary>
    internal static (double Rise, double Set) SunTimes(DateTime day, double lat, double lon, double utcOffset)
    {
        double g = 2 * Math.PI / 365 * (day.DayOfYear - 1 + 0.5), rad = Math.PI / 180;
        double eq = 229.18 * (0.000075 + 0.001868 * Math.Cos(g) - 0.032077 * Math.Sin(g) - 0.014615 * Math.Cos(2 * g) - 0.040849 * Math.Sin(2 * g));
        double dec = 0.006918 - 0.399912 * Math.Cos(g) + 0.070257 * Math.Sin(g) - 0.006758 * Math.Cos(2 * g) + 0.000907 * Math.Sin(2 * g) - 0.002697 * Math.Cos(3 * g) + 0.00148 * Math.Sin(3 * g);
        double cos = (Math.Cos(90.833 * rad) - Math.Sin(lat * rad) * Math.Sin(dec)) / (Math.Cos(lat * rad) * Math.Cos(dec));
        double half = Math.Acos(Math.Clamp(cos, -1, 1)) / rad * 4; // dakika
        double noon = 720 - 4 * lon - eq + utcOffset * 60;
        return ((noon - half) / 60, (noon + half) / 60);
    }
}