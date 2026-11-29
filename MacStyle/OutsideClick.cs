using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

namespace MacStyle;

/// <summary>
/// Panel/menü açıkken dışarıya yapılan tıklamayı yakalar ve kapatır. Windows odak vermediğinde
/// (Deactivated hiç gelmediğinde) bile çalışır. Fare kancası sadece bir şey açıkken kuruludur; boşta yoktur.
/// </summary>
internal static class OutsideClick
{
    sealed class Watch { public required Func<IntPtr, bool> IsInside; public required Action Close; }

    const int WH_MOUSE_LL = 14;
    const int WM_LBUTTONDOWN = 0x201, WM_RBUTTONDOWN = 0x204, WM_MBUTTONDOWN = 0x207, WM_NCLBUTTONDOWN = 0xA1;
    const uint GA_ROOT = 2;

    delegate IntPtr Proc(int code, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, Proc proc, IntPtr mod, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Native.POINT p);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flags);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [StructLayout(LayoutKind.Sequential)] struct MSLL { public Native.POINT pt; public uint data, flags, time; public UIntPtr extra; }

    static readonly List<Watch> watches = new();
    static IntPtr hook;
    static Proc? proc;
    static readonly uint OwnPid = (uint)Environment.ProcessId;

    /// <summary>Kök pencere (hwnd) "içeride" değilse kapatır. Dönen Action izlemeyi bırakır.</summary>
    public static Action Add(Func<IntPtr, bool> isInside, Action close)
    {
        var w = new Watch { IsInside = isInside, Close = close };
        watches.Add(w);
        if (hook == IntPtr.Zero)
        {
            proc ??= Hook;
            hook = SetWindowsHookEx(WH_MOUSE_LL, proc, Native.GetModuleHandle(null), 0);
        }
        return () => Remove(w);
    }

    static void Remove(Watch w)
    {
        watches.Remove(w);
        if (watches.Count == 0 && hook != IntPtr.Zero) { UnhookWindowsHookEx(hook); hook = IntPtr.Zero; }
    }

    /// <summary>Uygulamamıza ait bir pencere mi?</summary>
    public static bool IsOwn(IntPtr root)
    {
        GetWindowThreadProcessId(root, out var pid);
        return pid == OwnPid;
    }

    static IntPtr Hook(int code, IntPtr wParam, IntPtr lParam)
    {
        int msg = (int)wParam;
        if (code >= 0 && msg is WM_LBUTTONDOWN or WM_RBUTTONDOWN or WM_MBUTTONDOWN or WM_NCLBUTTONDOWN && watches.Count > 0)
        {
            var m = Marshal.PtrToStructure<MSLL>(lParam);
            var root = GetAncestor(WindowFromPoint(m.pt), GA_ROOT);
            // Kancada iş yapma; kapatmayı hemen sonraya bırak (tıklama normal şekilde iletilsin).
            foreach (var w in watches.ToArray())
                if (!w.IsInside(root))
                    Application.Current.Dispatcher.BeginInvoke(w.Close, DispatcherPriority.Input);
        }
        return CallNextHookEx(hook, code, wParam, lParam);
    }
}
