using System.Diagnostics;
using static MacStyle.Native;

namespace MacStyle;

/// <summary>Bir uygulamaya ait, görev çubuğunda görünecek türden pencereler.</summary>
internal sealed class AppWindowGroup
{
    public required string Id { get; init; }        // exe yolu veya "aumid:..."
    public string? ExePath { get; init; }
    public List<IntPtr> Windows { get; } = new();   // Z-sırasına göre (en üstteki ilk)
}

internal static class WindowTracker
{
    static readonly uint OwnPid = (uint)Environment.ProcessId;

    static readonly HashSet<string> Ignored = new(StringComparer.OrdinalIgnoreCase)
    {
        "TextInputHost.exe", "ShellExperienceHost.exe", "StartMenuExperienceHost.exe",
        "SearchHost.exe", "LockApp.exe", "ShellHost.exe",
    };

    public static bool IsOwn(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out var pid);
        return pid == OwnPid;
    }

    /// <summary>Görev çubuğunun göstereceği pencerelerle aynı kural seti.</summary>
    /// <param name="elsewhere">Başka sanal masaüstündeki (Windows'un gizlediği) pencereler de sayılsın.</param>
    public static bool IsTaskbarWindow(IntPtr h, bool elsewhere = false)
    {
        if (!IsWindowVisible(h)) return false;
        long ex = (long)GetWindowLongPtr(h, GWL_EXSTYLE);
        bool appWindow = (ex & WS_EX_APPWINDOW) != 0;
        if (!appWindow)
        {
            if (GetWindow(h, GW_OWNER) != IntPtr.Zero) return false;
            if ((ex & WS_EX_TOOLWINDOW) != 0) return false;
            if ((ex & WS_EX_NOACTIVATE) != 0) return false;
        }
        if (DwmGetWindowAttribute(h, DWMWA_CLOAKED, out int cloaked, 4) == 0 && cloaked != 0 && !(elsewhere && cloaked == 2 /*SHELL*/)) return false;
        return GetWindowTextLength(h) > 0;
    }

    /// <summary>Pencerenin hangi uygulamaya ait olduğunu bulur.</summary>
    public static (string? id, string? exe) Identify(IntPtr hwnd, Dictionary<uint, (string? path, string? aumid)>? cache = null)
    {
        GetWindowThreadProcessId(hwnd, out var pid);
        (string? path, string? aumid) info;
        if (cache == null || !cache.TryGetValue(pid, out info))
        {
            info = (ProcessPath(pid), ProcessAumid(pid));
            if (cache != null) cache[pid] = info;
        }
        if (info.path == null) return (null, null);

        // Store uygulamaları ApplicationFrameHost içinde çalışır; kimliği pencereden al.
        if (info.path.EndsWith(@"\ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
        {
            var aumid = WindowAumid(hwnd);
            return aumid == null ? (null, null) : ("aumid:" + aumid, null);
        }
        if (info.aumid != null) return ("aumid:" + info.aumid, info.path);
        return (info.path, info.path);
    }

    public static List<AppWindowGroup> Enumerate()
    {
        var list = new List<AppWindowGroup>();
        var map = new Dictionary<string, AppWindowGroup>(StringComparer.OrdinalIgnoreCase);
        var cache = new Dictionary<uint, (string?, string?)>();

        EnumWindows((h, _) =>
        {
            if (!IsTaskbarWindow(h)) return true;
            GetWindowThreadProcessId(h, out var pid);
            if (pid == OwnPid) return true;
            var (id, exe) = Identify(h, cache);
            if (id == null) return true;
            if (exe != null && Ignored.Contains(Path.GetFileName(exe))) return true;
            if (!map.TryGetValue(id, out var g))
            {
                g = new AppWindowGroup { Id = id, ExePath = exe };
                map[id] = g;
                list.Add(g);
            }
            g.Windows.Add(h);
            return true;
        }, IntPtr.Zero);

        return list;
    }
}

/// <summary>Uygulama adları (önbellekli).</summary>
internal static class AppNames
{
    static Dictionary<string, string>? cache;
    static bool saveQueued;
    static string FilePath => Path.Combine(Config.Dir, "names.json");

    /// <summary>Uygulama adları diskte saklanır (her açılışta dosya sürüm bilgisi/kabuk okunmasın).</summary>
    static Dictionary<string, string> Cache()
    {
        if (cache != null) return cache;
        cache = new(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (File.Exists(FilePath) &&
                System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(FilePath)) is { } d)
                foreach (var (k, v) in d) cache[k] = v;
        }
        catch { }
        return cache;
    }

    static void QueueSave()
    {
        if (saveQueued || System.Windows.Application.Current is not { } app) return;
        saveQueued = true;
        app.Dispatcher.BeginInvoke(() =>
        {
            saveQueued = false;
            try { Directory.CreateDirectory(Config.Dir); File.WriteAllText(FilePath, System.Text.Json.JsonSerializer.Serialize(cache)); } catch { }
        }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    public static string For(string id, string? exe, IntPtr hwnd)
    {
        var cache = Cache();
        if (cache.TryGetValue(id, out var n)) return n;
        string? name = null;
        if (id.StartsWith("aumid:"))
            name = IconLoader.ShellDisplayName(@"shell:AppsFolder\" + id[6..]);
        else if (exe != null)
        {
            try
            {
                var vi = FileVersionInfo.GetVersionInfo(exe);
                name = !string.IsNullOrWhiteSpace(vi.FileDescription) ? vi.FileDescription
                     : !string.IsNullOrWhiteSpace(vi.ProductName) ? vi.ProductName : null;
            }
            catch { }
            name ??= Path.GetFileNameWithoutExtension(exe);
        }
        if (string.IsNullOrWhiteSpace(name))
            return hwnd != IntPtr.Zero ? WindowTitle(hwnd) : id; // önbelleğe alma, sonra tekrar dene
        name = name.Trim();
        cache[id] = name;
        QueueSave();
        return name;
    }
}
