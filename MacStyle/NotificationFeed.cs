using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace MacStyle;

public sealed record NotificationItem(uint Id, string App, string? Aumid, string Title, string Body, DateTimeOffset Time, ImageSource? Icon);

/// <summary>
/// Windows bildirimlerini okur (UserNotificationListener). Paketsiz masaüstü uygulamalarında Windows
/// "yeni bildirim" olayını vermez; bu yüzden liste sadece Bildirim Merkezi açıkken okunur.
/// </summary>
internal static class NotificationFeed
{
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

    public static void Clear()
    {
        try { listener?.ClearNotifications(); } catch (Exception ex) { App.Log(ex); }
    }
}
