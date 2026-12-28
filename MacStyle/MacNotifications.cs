using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

namespace MacStyle;

/// <summary>
/// macOS gibi bildirimler: Windows'un sağ alttaki balonları gizlenir (Rahatsız Etme, "yalnızca alarmlar"),
/// yeni bildirimler sağ üstte menü çubuğunun altında Mac tarzı balon olarak gösterilir. Bildirimler yine Windows'un
/// listesine (ve Bildirim Merkezi'ne) düşer. Kullanıcının önceki Rahatsız Etme ayarı yedeklenir, kapanınca geri yüklenir.
/// </summary>
internal static class MacNotifications
{
    const string Unrestricted = "Microsoft.QuietHoursProfile.Unrestricted";
    const string AlarmsOnly = "Microsoft.QuietHoursProfile.AlarmsOnly";

    // Windows'un Ayarlar uygulamasının Rahatsız Etme için kullandığı bildirim servisi arayüzü (belgelenmemiş)
    [ComImport, Guid("6bff4732-81ec-4ffb-ae67-b6c1bc29631f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IQuietHoursSettings
    {
        [PreserveSig] int get_UserSelectedProfile([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int put_UserSelectedProfile([MarshalAs(UnmanagedType.LPWStr)] string id);
    }

    static IQuietHoursSettings? Settings()
    {
        try
        {
            var t = Type.GetTypeFromCLSID(new Guid("f53321fa-34f8-4b7f-b9a3-361877cb94cf"));
            return t == null ? null : Activator.CreateInstance(t) as IQuietHoursSettings;
        }
        catch (Exception ex) { App.Log(ex); return null; }
    }

    static string? GetProfile()
    {
        try { return Settings() is { } s && s.get_UserSelectedProfile(out var id) == 0 ? id : null; }
        catch (Exception ex) { App.Log(ex); return null; }
    }

    static bool SetProfile(string id)
    {
        try { return Settings() is { } s && s.put_UserSelectedProfile(id) == 0; }
        catch (Exception ex) { App.Log(ex); return false; }
    }

    static readonly HashSet<uint> seen = new();
    static bool running, reading, again;

    public static bool Active => running;

    /// <summary>Açılışta (ayar açıksa). Ayar kapalıysa ve önceden kalmış bir yedek varsa onu geri yükler.</summary>
    public static async void Start()
    {
        if (!App.Config.MacNotifications) { if (!Focus.On) Restore(); return; }
        if (running) return;
        try
        {
            if (await NotificationFeed.EnsureAccessAsync() != NotificationFeed.Access.Allowed) return;
            foreach (var n in await NotificationFeed.ReadAsync()) seen.Add(n.Id);
            if (!App.Config.MacNotifications) return;
            running = true;
            Suppress();
            NotificationFeed.Changed += OnChanged;
        }
        catch (Exception ex) { App.Log(ex); }
    }

    public static void Stop()
    {
        if (running) NotificationFeed.Changed -= OnChanged;
        running = false;
        NotificationBanner.DismissAll();
        Restore();
    }

    /// <summary>Odak modu: Mac tarzı bildirimler kapalıysa Windows balonlarını da susturur, odak bitince geri getirir.</summary>
    public static void Quiet(bool on)
    {
        if (running) return; // Windows balonları zaten gizli, bizim balonu CheckAsync göstermez
        if (on) Suppress(); else if (!App.Config.MacNotifications) Restore();
    }

    /// <summary>Windows balonlarını gizle (önceki ayarı bir kez yedekle).</summary>
    static void Suppress()
    {
        var cur = GetProfile();
        if (cur == null || cur == AlarmsOnly) return;
        if (App.Config.QuietHoursBackup == null) { App.Config.QuietHoursBackup = cur; App.Config.Save(); }
        SetProfile(AlarmsOnly);
    }

    /// <summary>Kullanıcının önceki Rahatsız Etme ayarını geri yükler (kapanış, ayar kapatma, kaldırma).</summary>
    public static void Restore()
    {
        try
        {
            var cfg = App.Config ?? Config.Load();
            if (cfg.QuietHoursBackup is not { } backup) return;
            if (GetProfile() == AlarmsOnly) SetProfile(backup); // kullanıcı bu arada kendisi değiştirdiyse dokunma
            cfg.QuietHoursBackup = null;
            cfg.Save();
        }
        catch (Exception ex) { App.Log(ex); }
    }

    static void OnChanged()
    {
        if (!running) return;
        if (reading) { again = true; return; }
        _ = CheckAsync();
    }

    static async Task CheckAsync()
    {
        reading = true;
        try
        {
            do
            {
                again = false;
                var items = await NotificationFeed.ReadAsync();
                var fresh = items.Where(n => !seen.Contains(n.Id)).ToList();
                seen.Clear();
                foreach (var n in items) seen.Add(n.Id);
                if (fresh.Count == 0 || !running) continue;

                // Kullanıcı Windows'tan Rahatsız Etme'yi açtıysa (öncelikli profil) sessiz kal;
                // kapattıysa (kısıtlamasız) Windows balonları geri gelir: yeniden gizle.
                var profile = GetProfile();
                if (profile != null && profile != AlarmsOnly && profile != Unrestricted) continue;
                if (profile == Unrestricted) { App.Config.QuietHoursBackup = null; Suppress(); }

                // Eski bildirimler (ör. eşitlemeyle gelenler) balon olmasın
                var now = DateTimeOffset.Now;
                var show = fresh.Where(n => now - n.Time < TimeSpan.FromMinutes(2)).OrderBy(n => n.Time).TakeLast(3).ToList();
                if (show.Count == 0) continue;
                if (Focus.On) { Focus.Count(show.Count); continue; }
                PlaySound("Notification.Default", IntPtr.Zero, 0x00010000 /*SND_ALIAS*/ | 0x0001 /*SND_ASYNC*/ | 0x0002 /*SND_NODEFAULT*/);
                foreach (var n in show) if (!DynamicIsland.Notify(n)) NotificationBanner.Show(n);
            }
            while (again);
        }
        catch (Exception ex) { App.Log(ex); }
        finally { reading = false; }
    }

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern bool PlaySound(string sound, IntPtr module, uint flags);
}
