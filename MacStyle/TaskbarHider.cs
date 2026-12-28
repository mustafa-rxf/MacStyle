using static MacStyle.Native;

namespace MacStyle;

/// <summary>
/// Windows görev çubuğunu gizler (otomatik gizle + pencereyi sakla) ve çıkışta eski haline getirir.
/// Uygulama çökse bile asıl durum dosyada tutulur; bir sonraki açılış/çıkışta doğru geri yüklenir.
/// </summary>
internal static class TaskbarHider
{
    static bool hidden;
    static int originalState = -1;
    static string StateFile => Path.Combine(Config.Dir, "taskbar-state.txt");

    public static bool IsHidden => hidden;

    public static void Hide()
    {
        var tray = FindWindow("Shell_TrayWnd", null);
        if (tray == IntPtr.Zero) return;

        if (originalState < 0)
        {
            if (File.Exists(StateFile) && int.TryParse(File.ReadAllText(StateFile), out var saved))
                originalState = saved; // önceki oturum düzgün kapanmamış
            else
            {
                originalState = GetState(tray);
                try { File.WriteAllText(StateFile, originalState.ToString()); } catch { }
            }
        }

        SetState(tray, ABS_AUTOHIDE | (originalState & ABS_ALWAYSONTOP));
        // Dock sadece ana ekranda: ikinci ekranın görev çubuğu tamamen gizlenmez, kenara gelince çıkar
        ShowWindow(tray, SW_HIDE);
        hidden = true;
        StartGuard(tray);
    }

    // Windows 11, fare alt kenara gelince otomatik gizlenen görev çubuğunu yeniden gösterir.
    // Sadece görev çubuğunun iş parçacığından gelen "pencere gösterildi" olaylarını dinleyip
    // anında tekrar gizliyoruz (polling yok, sadece olay olduğunda uyanır).
    static WinEventProc? guardProc;
    static IntPtr guardHook;
    const uint EVENT_OBJECT_SHOW = 0x8002;

    static void StartGuard(IntPtr tray)
    {
        StopGuard();
        uint tid = GetWindowThreadProcessId(tray, out uint pid);
        guardProc = (_, _, hwnd, idObject, _, _, _) =>
        {
            if (!hidden || peeking || idObject != 0 /*OBJID_WINDOW*/) return;
            if (ClassName(hwnd) == "Shell_TrayWnd") ShowWindow(hwnd, SW_HIDE);
        };
        guardHook = SetWinEventHook(EVENT_OBJECT_SHOW, EVENT_OBJECT_SHOW, IntPtr.Zero, guardProc, pid, tid, WINEVENT_OUTOFCONTEXT);
    }

    static bool peeking;
    static System.Windows.Threading.DispatcherTimer? peekTimer;

    /// <summary>Gerçek görev çubuğunu kısa süreliğine gösterir (simgelerin okunamadığı Windows sürümleri için).</summary>
    public static void Peek(double seconds = 8)
    {
        var tray = FindWindow("Shell_TrayWnd", null);
        if (!hidden || tray == IntPtr.Zero) return;
        peeking = true;
        SetState(tray, ABS_ALWAYSONTOP);
        ShowWindow(tray, SW_SHOWNA);
        peekTimer?.Stop();
        peekTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        peekTimer.Tick += (_, _) =>
        {
            // Fare görev çubuğundaysa bekle: tıklarken altından kaybolmasın
            if (GetCursorPos(out var p) && GetWindowRect(tray, out var r) && p.Y >= r.Top && p.Y <= r.Bottom && p.X >= r.Left && p.X <= r.Right) return;
            peekTimer!.Stop();
            peeking = false;
            if (!hidden) return;
            SetState(tray, ABS_AUTOHIDE | (originalState & ABS_ALWAYSONTOP));
            ShowWindow(tray, SW_HIDE);
        };
        peekTimer.Start();
    }

    static void StopGuard()
    {
        if (guardHook != IntPtr.Zero) UnhookWinEvent(guardHook);
        guardHook = IntPtr.Zero;
    }

    public static void Restore()
    {
        if (!hidden) return;
        hidden = false;
        peeking = false;
        peekTimer?.Stop();
        StopGuard();
        var tray = FindWindow("Shell_TrayWnd", null);
        if (tray != IntPtr.Zero)
            SetState(tray, originalState >= 0 ? originalState : ABS_ALWAYSONTOP);
        foreach (var h in TrayWindows()) ShowWindow(h, SW_SHOWNA);
        try { File.Delete(StateFile); } catch { }
    }

    /// <summary>Başka bir süreçten (kaldırıcı) çağrılır: görev çubuğunu kayıtlı orijinal durumuna döndürür.</summary>
    public static void ForceRestore()
    {
        if (File.Exists(StateFile) && int.TryParse(File.ReadAllText(StateFile), out var saved))
        {
            originalState = saved; hidden = true;
            Restore();
        }
        else foreach (var h in TrayWindows()) ShowWindow(h, SW_SHOWNA);
    }

    static IEnumerable<IntPtr> TrayWindows()
    {
        var main = FindWindow("Shell_TrayWnd", null);
        if (main != IntPtr.Zero) yield return main;
        IntPtr h = IntPtr.Zero;
        while ((h = FindWindowEx(IntPtr.Zero, h, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
            yield return h;
    }

    static int GetState(IntPtr tray)
    {
        var d = new APPBARDATA { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<APPBARDATA>(), hWnd = tray };
        return (int)SHAppBarMessage(ABM_GETSTATE, ref d);
    }

    static void SetState(IntPtr tray, int state)
    {
        var d = new APPBARDATA { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<APPBARDATA>(), hWnd = tray, lParam = new IntPtr(state) };
        SHAppBarMessage(ABM_SETSTATE, ref d);
    }
}
