using static MacStyle.Native;

namespace MacStyle;

/// <summary>
/// Pencereyi Windows'a "AppBar" olarak kaydeder: ekranın kenarında yer ayrılır,
/// büyütülmüş pencereler menü çubuğunun / Dock'un altına girmez.
/// </summary>
internal sealed class AppBar
{
    readonly IntPtr hwnd;
    readonly uint edge;
    bool registered;
    /// <summary>Tanıtım görüntüsü üretirken: ekranda yer ayırma (kullanıcının pencereleri yerinden oynamasın).</summary>
    public static bool Disabled;

    public uint CallbackMessage { get; }
    public event Action? PositionChanged;
    public event Action<bool>? FullscreenChanged;

    public AppBar(IntPtr hwnd, uint edge)
    {
        this.hwnd = hwnd;
        this.edge = edge;
        CallbackMessage = RegisterWindowMessage("MacStyle.AppBar." + edge);
    }

    APPBARDATA Data() => new() { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<APPBARDATA>(), hWnd = hwnd };

    public void Register()
    {
        if (registered || Disabled) return;
        var d = Data();
        d.uCallbackMessage = CallbackMessage;
        SHAppBarMessage(ABM_NEW, ref d);
        registered = true;
    }

    public void Unregister()
    {
        if (!registered) return;
        var d = Data();
        SHAppBarMessage(ABM_REMOVE, ref d);
        registered = false;
    }

    /// <summary>Kenarda <paramref name="thicknessPx"/> kadar yer ayırır; ayrılan dikdörtgeni döner (fiziksel piksel).</summary>
    public RECT Reserve(int thicknessPx)
    {
        int sw = GetSystemMetrics(SM_CXSCREEN), sh = GetSystemMetrics(SM_CYSCREEN);
        var d = Data();
        d.uEdge = edge;
        d.rc = new RECT { Left = 0, Top = 0, Right = sw, Bottom = sh };
        if (edge == ABE_TOP) d.rc.Bottom = thicknessPx; else d.rc.Top = sh - thicknessPx;
        if (Disabled) return d.rc;

        SHAppBarMessage(ABM_QUERYPOS, ref d);
        if (edge == ABE_TOP) d.rc.Bottom = d.rc.Top + thicknessPx; else d.rc.Top = d.rc.Bottom - thicknessPx;
        SHAppBarMessage(ABM_SETPOS, ref d);
        return d.rc;
    }

    public bool HandleMessage(int msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg != CallbackMessage) return false;
        switch ((int)wParam)
        {
            case ABN_POSCHANGED: PositionChanged?.Invoke(); break;
            case ABN_FULLSCREENAPP: FullscreenChanged?.Invoke(lParam != IntPtr.Zero); break;
        }
        return true;
    }
}
