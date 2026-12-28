using System.Windows.Threading;
using static MacStyle.Native;

namespace MacStyle;

/// <summary>
/// Sıcak köşeler: fare ekranın köşesine gidince seçilen iş yapılır. Köşelerde birer görünmez, 2 piksellik pencere durur;
/// fare sürekli izlenmez. Tam ekran oyun ve videoda, fare düğmesi basılıyken (sürükleme) çalışmaz.
/// </summary>
internal static class HotCorners
{
    public static readonly (string Key, string Name)[] Actions =
    {
        ("", "Yok"), ("mission", "Mission Control"), ("desktop", "Masaüstünü göster"), ("launchpad", "Launchpad"),
        ("center", "Bildirim Merkezi"), ("clipboard", "Pano geçmişi"), ("lock", "Kilitle"), ("sleep", "Uyku"),
    };
    public static readonly string[] Corners = { "Sol üst", "Sağ üst", "Sol alt", "Sağ alt" };

    static readonly EdgeTrigger?[] windows = new EdgeTrigger?[4];
    static readonly DispatcherTimer dwell = new() { Interval = TimeSpan.FromMilliseconds(170) };
    static int pending = -1;
    static bool ready;

    public static string Get(int corner) => App.Config.HotCorners.ElementAtOrDefault(corner) ?? "";
    public static string NameOf(string key) => Actions.FirstOrDefault(a => a.Key == key).Name ?? "Yok";

    public static void Set(int corner, string key)
    {
        var l = Enumerable.Range(0, 4).Select(Get).ToList();
        l[corner] = key;
        App.Config.HotCorners = l;
        App.Config.Save();
        Refresh();
    }

    public static void Start()
    {
        if (!ready)
        {
            ready = true;
            dwell.Tick += (_, _) => Fire();
            App.FullscreenChanged += _ => Refresh();
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplay;
        }
        Refresh();
    }

    static void OnDisplay(object? s, EventArgs e) => System.Windows.Application.Current?.Dispatcher.BeginInvoke(Refresh, DispatcherPriority.Background);

    public static void Stop()
    {
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplay;
        dwell.Stop();
        for (int i = 0; i < 4; i++) { windows[i]?.Close(); windows[i] = null; }
        ready = false;
    }

    static POINT Corner(int i)
    {
        int w = GetSystemMetrics(SM_CXSCREEN), h = GetSystemMetrics(SM_CYSCREEN);
        return new POINT { X = i % 2 == 0 ? 0 : w - 2, Y = i < 2 ? 0 : h - 2 };
    }

    static void Refresh()
    {
        for (int i = 0; i < 4; i++)
        {
            if (Get(i).Length == 0 || App.IsFullscreen) { windows[i]?.Close(); windows[i] = null; continue; }
            if (windows[i] == null)
            {
                int c = i;
                var w = windows[i] = new EdgeTrigger { Title = "MacStyle Köşe" };
                w.MouseEnter += (_, _) => { pending = c; dwell.Stop(); dwell.Start(); };
                w.MouseLeave += (_, _) => { if (pending == c) { pending = -1; dwell.Stop(); } };
                w.Show();
            }
            var p = Corner(i);
            windows[i]!.PlaceAt(p.X, p.Y, 2, 2);
        }
    }

    static void Fire()
    {
        dwell.Stop();
        int c = pending; pending = -1;
        if (c < 0 || App.IsFullscreen || GetAsyncKeyState(1) < 0 || GetAsyncKeyState(2) < 0) return;
        Run(Get(c));
    }

    static void Run(string key)
    {
        try
        {
            switch (key)
            {
                case "mission": MissionControl.Toggle(); break;
                case "desktop": SendWinKey('D'); break;
                case "launchpad": LaunchpadWindow.Toggle(); break;
                case "center": MenuBarWindow.Instance?.OpenNotificationCenter(); break;
                case "clipboard": MenuBarWindow.Instance?.OpenClipboard(); break;
                case "lock": LockWorkStation(); break;
                case "sleep": MenuBarWindow.Sleep(); break;
            }
        }
        catch (Exception ex) { App.Log(ex); }
    }
}
