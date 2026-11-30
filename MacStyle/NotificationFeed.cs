using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace MacStyle;

public sealed record NotificationItem(uint Id, string App, string? Aumid, string Title, string Body, DateTimeOffset Time, ImageSource? Icon);

/// <summary>
/// Windows bildirimlerini okur (UserNotificationListener). Paketsiz masaüstü uygulamalarında Windows
/// "bildirim değişti" olayını vermez; onun yerine kabuğun bildirim sayacı (WNF durumu) dinlenir: bildirim
/// gelince ya da silinince Windows bu sayacı günceller ve bize haber verir. Yoklama yok.
/// </summary>
internal static class NotificationFeed
{
    // Kabuğun bildirim sayısı (oturum kapsamlı WNF durumu; değeri listedeki bildirim sayısı)
    const ulong WNF_SHEL_NOTIFICATION_COUNT = 0x0D83063EA3BC1035;
    delegate int WnfCallback(ulong stateName, uint changeStamp, IntPtr typeId, IntPtr context, IntPtr buffer, uint length);
    [DllImport("ntdll.dll")] static extern int RtlSubscribeWnfStateChangeNotification(out IntPtr subscription, ulong stateName, uint changeStamp,
        WnfCallback callback, IntPtr context, IntPtr typeId, uint serializationGroup, uint unknown);
    [DllImport("ntdll.dll")] static extern int RtlUnsubscribeWnfStateChangeNotification(IntPtr subscription);
    [DllImport("ntdll.dll")] static extern int NtQueryWnfStateData(ref ulong name, IntPtr typeId, IntPtr scope, out uint changeStamp, byte[] buffer, ref uint length);
    static WnfCallback? wnfCallback;
    static IntPtr wnfSubscription;
    static Action? changed;
    static bool pendingChange;

    /// <summary>Bildirim geldi ya da silindi (arayüz iş parçacığında, art arda gelenler tek olaya toplanır).</summary>
    public static event Action Changed
    {
        add { changed += value; EnsureWatching(); }
        remove { changed -= value; }
    }

    static void EnsureWatching()
    {
        if (wnfSubscription != IntPtr.Zero) return;
        try
        {
            ulong name = WNF_SHEL_NOTIFICATION_COUNT;
            var buf = new byte[16]; uint len = (uint)buf.Length;
            NtQueryWnfStateData(ref name, IntPtr.Zero, IntPtr.Zero, out uint stamp, buf, ref len);
            var dispatcher = Application.Current.Dispatcher;
            wnfCallback = (_, _, _, _, _, _) =>
            {
                if (pendingChange) return 0;
                pendingChange = true;
                dispatcher.BeginInvoke(() => { pendingChange = false; changed?.Invoke(); }, System.Windows.Threading.DispatcherPriority.Background);
                return 0;
            };
            // Şu anki değişim numarası verilir: sadece bundan sonraki değişiklikler bildirilir
            int st = RtlSubscribeWnfStateChangeNotification(out wnfSubscription, WNF_SHEL_NOTIFICATION_COUNT, stamp, wnfCallback, IntPtr.Zero, IntPtr.Zero, 0, 0);
            if (st != 0) { App.Log($"Bildirim sayacı dinlenemedi: 0x{st:X8}"); wnfSubscription = IntPtr.Zero; }
        }
        catch (Exception ex) { App.Log(ex); }
    }

    public enum Access { Allowed, Denied, Unsupported }

    static UserNotificationListener? listener;
    static readonly Dictionary<string, ImageSource?> icons = new();

    /// <summary>Gerekirse kullanıcıdan izin ister (ilk seferde Windows bir izin penceresi gösterir).</summary>
    public static async Task<Access> EnsureAccessAsync()
    {
        try
        {
            listener ??= UserNotificationListener.Current;
            var st = listener.GetAccessStatus();
            if (st == UserNotificationListenerAccessStatus.Unspecified) st = await listener.RequestAccessAsync();
            return st == UserNotificationListenerAccessStatus.Allowed ? Access.Allowed : Access.Denied;
        }
        catch (Exception ex)
        {
            App.Log(ex);
            return Access.Unsupported;
        }
    }

    /// <summary>Bildirimler, en yenisi önce.</summary>
    public static async Task<List<NotificationItem>> ReadAsync()
    {
        var result = new List<NotificationItem>();
        if (listener == null) return result;
        IReadOnlyList<UserNotification> list;
        try { list = await listener.GetNotificationsAsync(NotificationKinds.Toast); }
        catch (Exception ex) { App.Log(ex); return result; }

        foreach (var n in list)
        {
            try
            {
                string app = "", aumid = "";
                try { app = n.AppInfo.DisplayInfo.DisplayName; aumid = n.AppInfo.AppUserModelId; } catch { }
                var texts = n.Notification.Visual.GetBinding(KnownNotificationBindings.ToastGeneric)?
                    .GetTextElements().Select(t => t.Text).Where(t => !string.IsNullOrWhiteSpace(t)).ToList() ?? new();
                string title = texts.Count > 0 ? texts[0] : app;
                string body = string.Join("\n", texts.Skip(1));
                var icon = await IconAsync(n, aumid);
                result.Add(new NotificationItem(n.Id, app, aumid.Length > 0 ? aumid : null, title, body, n.CreationTime, icon));
            }
            catch (Exception ex) { App.Log(ex); }
        }
        return result.OrderByDescending(r => r.Time).ToList();
    }

    static async Task<ImageSource?> IconAsync(UserNotification n, string aumid)
    {
        if (icons.TryGetValue(aumid, out var cached)) return cached;
        ImageSource? img = null;
        try
        {
            var logo = n.AppInfo.DisplayInfo.GetLogo(new Windows.Foundation.Size(64, 64));
            using var s = await logo.OpenReadAsync();
            using var stream = s.AsStreamForRead();
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 64;
            bmp.StreamSource = stream;
            bmp.EndInit();
            bmp.Freeze();
            img = bmp;
        }
        catch { }
        if (img == null && aumid.Length > 0)
        {
            try { img = IconLoader.ForApp("aumid:" + aumid, null, @"shell:AppsFolder\" + aumid, IntPtr.Zero, 64); }
            catch (Exception ex) { App.Log(ex); }
        }
        icons[aumid] = img;
        return img;
    }

    public static void Remove(uint id)
    {
        try { listener?.RemoveNotification(id); } catch (Exception ex) { App.Log(ex); }
    }

    /// <summary>
    /// Hepsini siler. ClearNotifications paketsiz uygulamalarda hata veriyor (0x80070490) ve bildirimler
    /// geri geliyordu; bu yüzden tek tek silinir.
    /// </summary>
    public static async void Clear()
    {
        if (listener == null) return;
        try
        {
            foreach (var n in await listener.GetNotificationsAsync(NotificationKinds.Toast))
                try { listener.RemoveNotification(n.Id); } catch (Exception ex) { App.Log(ex); }
        }
        catch (Exception ex) { App.Log(ex); }
    }
}
