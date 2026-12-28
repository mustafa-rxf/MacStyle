using static MacStyle.Native;

namespace MacStyle;

/// <summary>
/// Öndeki pencere değişince Windows'tan bildirim alır (polling yok).
/// Kendi pencerelerimizi yok sayar, böylece Dock'a tıklamak "aktif uygulamayı" değiştirmez.
/// </summary>
internal sealed class ForegroundTracker
{
    WinEventProc? proc, moveProc; // GC toplamasın diye alan olarak tutuluyor
    IntPtr hook, moves;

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
        // Pencere taşınıyor/boyutlanıyor (0x0A-0x0B) ya da küçülüp açılıyor (0x16-0x17): açık camlar hemen baksın
        moves = SetWinEventHook(0x000A, 0x0017, IntPtr.Zero, moveProc = (_, ev, _, _, _, _, _) =>
        {
            if (ev is 0x000A) LiveGlass.Stir(20000); else if (ev is 0x000B or 0x0016 or 0x0017) LiveGlass.Settle();
        }, 0, 0, WINEVENT_OUTOFCONTEXT);
        var fg = GetForegroundWindow();
        if (fg != IntPtr.Zero && !WindowTracker.IsOwn(fg)) LastExternal = fg;
    }

    public void Stop()
    {
        if (hook != IntPtr.Zero) UnhookWinEvent(hook);
        if (moves != IntPtr.Zero) UnhookWinEvent(moves);
        hook = moves = IntPtr.Zero;
    }

    void OnEvent(IntPtr h, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (hwnd == IntPtr.Zero || WindowTracker.IsOwn(hwnd)) return;
        LastExternal = hwnd;
        if (!App.PerfOn) { Changed?.Invoke(hwnd); return; }
        foreach (Action<IntPtr> d in Changed?.GetInvocationList() ?? Array.Empty<Delegate>())
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            d(hwnd);
            double ms = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            if (ms >= 4) App.Perf($"YAVAŞ {ms:F0}ms öndeki pencere → {d.Method.DeclaringType?.Name}.{d.Method.Name}");
        }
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
