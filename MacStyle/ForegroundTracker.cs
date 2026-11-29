using static MacStyle.Native;

namespace MacStyle;

/// <summary>
/// Öndeki pencere değişince Windows'tan bildirim alır (polling yok).
/// Kendi pencerelerimizi yok sayar, böylece Dock'a tıklamak "aktif uygulamayı" değiştirmez.
/// </summary>
internal sealed class ForegroundTracker
{
    WinEventProc? proc; // GC toplamasın diye alan olarak tutuluyor
    IntPtr hook;

    public IntPtr LastExternal { get; private set; }
    public event Action<IntPtr>? Changed;

    public void Start()
    {
        proc = OnEvent;
        // SKIPOWNPROCESS kullanılmaz: pencereyi bizim Alt+Tab'ımız ya da Dock öne getirdiğinde olay bizim
        // iş parçacığımızda üretilir ve atlanırdı (menü çubuğundaki ad, tıklanana kadar değişmezdi).
        // Kendi pencerelerimiz OnEvent içinde ayrıca eleniyor.
        hook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, proc, 0, 0,
                               WINEVENT_OUTOFCONTEXT);
        var fg = GetForegroundWindow();
        if (fg != IntPtr.Zero && !WindowTracker.IsOwn(fg)) LastExternal = fg;
    }

    public void Stop()
    {
        if (hook != IntPtr.Zero) UnhookWinEvent(hook);
        hook = IntPtr.Zero;
    }

    void OnEvent(IntPtr h, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (hwnd == IntPtr.Zero || WindowTracker.IsOwn(hwnd)) return;
        LastExternal = hwnd;
        Changed?.Invoke(hwnd);
    }

    /// <summary>Şu an öndeki (bizim olmayan) pencere.</summary>
    public IntPtr Current
    {
        get
        {
            var fg = GetForegroundWindow();
            return fg != IntPtr.Zero && !WindowTracker.IsOwn(fg) ? fg : LastExternal;
        }
    }
}
