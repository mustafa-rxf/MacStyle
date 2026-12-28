using System.Runtime.InteropServices;

namespace MacStyle;

/// <summary>
/// Sanal masaüstleri: ekle, sil, pencereyi başka masaüstüne taşı. Windows'un bunun için açık bir arabirimi yok; Görev
/// Görünümü'nün kullandığı iç arabirim çağrılır. Sürümden sürüme değiştiği için sadece bilinen Windows 10 sürümlerinde
/// (2004 - 22H2) kullanılır; diğerlerinde <see cref="Works"/> false olur ve klavye kısayollarıyla yetinilir.
/// </summary>
internal static class VirtualDesktops
{
    [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IServices { [PreserveSig] int QueryService(ref Guid service, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object? found); }

    [ComImport, Guid("F31574D6-B682-4CDC-BD56-1827860ABEC6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IManager
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int MoveViewToDesktop(IntPtr view, IntPtr desktop);
        [PreserveSig] int CanViewMoveDesktops(IntPtr view, out int can);
        [PreserveSig] int GetCurrentDesktop(out IntPtr desktop);
        [PreserveSig] int GetDesktops(out IntPtr array);
        [PreserveSig] int GetAdjacentDesktop(IntPtr from, int direction, out IntPtr desktop);
        [PreserveSig] int SwitchDesktop(IntPtr desktop);
        [PreserveSig] int CreateDesktop(out IntPtr desktop);
        [PreserveSig] int RemoveDesktop(IntPtr desktop, IntPtr fallback);
        [PreserveSig] int FindDesktop(ref Guid id, out IntPtr desktop);
    }

    [ComImport, Guid("1841C6D7-4F9D-42C0-AF41-8747538F10E5"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IViews
    {
        [PreserveSig] int GetViews(out IntPtr array);
        [PreserveSig] int GetViewsByZOrder(out IntPtr array);
        [PreserveSig] int GetViewsByAppUserModelId([MarshalAs(UnmanagedType.LPWStr)] string id, out IntPtr array);
        [PreserveSig] int GetViewForHwnd(IntPtr hwnd, out IntPtr view);
    }

    // Bu ikisi Windows'un belgelenmiş arabirimi
    [ComImport, Guid("A5CD92FF-29BE-454C-8D04-D82879FB3F1B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPublic
    {
        [PreserveSig] int IsWindowOnCurrentVirtualDesktop(IntPtr hwnd, out int on);
        [PreserveSig] int GetWindowDesktopId(IntPtr hwnd, out Guid id);
    }

    public static bool Works => Environment.OSVersion.Version.Build is >= 19041 and <= 19045;

    static object Create(string clsid) => Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid(clsid), true)!)!;

    static T Service<T>(string service) where T : class
    {
        var shell = (IServices)Create("C2F03A33-21F5-47FA-B4BB-156362A2F239"); // Explorer yeniden başlayabilir: her seferinde taze alınır
        Guid s = new(service), iid = typeof(T).GUID;
        Marshal.ThrowExceptionForHR(shell.QueryService(ref s, ref iid, out var o));
        return (T)o!;
    }
    static IManager Manager() => Service<IManager>("C5E0CDCA-7B6E-41B2-9FC4-D93975CC467B");

    static void Free(params IntPtr[] all) { foreach (var p in all) if (p != IntPtr.Zero) Marshal.Release(p); }

    static bool Try(Func<int> act)
    {
        if (!Works) return false;
        try { Marshal.ThrowExceptionForHR(act()); return true; }
        catch (Exception ex) { App.Log(ex); return false; }
    }

    /// <summary>Yeni masaüstü açar, ona geçmez.</summary>
    public static bool Add() => Try(() => { int hr = Manager().CreateDesktop(out var d); Free(d); return hr; });

    /// <summary>Masaüstünü siler; içindeki pencereler <paramref name="fallback"/> masaüstüne geçer.</summary>
    public static bool Remove(Guid id, Guid fallback) => Try(() =>
    {
        var m = Manager(); IntPtr a = IntPtr.Zero, b = IntPtr.Zero;
        try
        {
            int hr = m.FindDesktop(ref id, out a);
            if (hr >= 0) hr = m.FindDesktop(ref fallback, out b);
            return hr < 0 ? hr : m.RemoveDesktop(a, b);
        }
        finally { Free(a, b); }
    });

    public static bool Move(IntPtr hwnd, Guid to) => Try(() =>
    {
        IntPtr view = IntPtr.Zero, desk = IntPtr.Zero;
        try
        {
            int hr = Service<IViews>("1841C6D7-4F9D-42C0-AF41-8747538F10E5").GetViewForHwnd(hwnd, out view);
            if (hr < 0) return hr;
            var m = Manager();
            hr = m.FindDesktop(ref to, out desk);
            return hr < 0 ? hr : m.MoveViewToDesktop(view, desk);
        }
        finally { Free(view, desk); }
    });

    static IPublic? known;
    /// <summary>Pencerenin masaüstü; bilinmiyorsa boş.</summary>
    public static Guid Of(IntPtr hwnd)
    {
        try
        {
            known ??= (IPublic)Create("AA509086-5CA9-4C25-8F95-589D3C07B48A");
            return known.GetWindowDesktopId(hwnd, out var id) >= 0 ? id : Guid.Empty;
        }
        catch { known = null; return Guid.Empty; }
    }
}
