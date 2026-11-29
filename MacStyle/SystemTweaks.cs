using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace MacStyle;

/// <summary>
/// macOS davranışları için küçük sistem ayarları (anında uygulanır, Gezgin yeniden başlatılmaz, geri alınabilir).
/// </summary>
internal static class SystemTweaks
{
    // ---------------------------------------------------------------- Pencere yapıştırma (Snap)
    const uint SPI_GETWINARRANGING = 0x0082, SPI_SETWINARRANGING = 0x0083, SPIF_UPDATEINIFILE = 1, SPIF_SENDCHANGE = 2;
    [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint action, uint param, ref int value, uint ini);
    [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint action, uint param, IntPtr value, uint ini);

    /// <summary>Pencereler kenara sürüklenince ekranı bölen yapıştırma / düzen önerileri açık mı?</summary>
    public static bool SnapEnabled
    {
        get { int v = 1; SystemParametersInfo(SPI_GETWINARRANGING, 0, ref v, 0); return v != 0; }
        set
        {
            SystemParametersInfo(SPI_SETWINARRANGING, value ? 1u : 0u, IntPtr.Zero, SPIF_UPDATEINIFILE | SPIF_SENDCHANGE);
            // Ekranın üstündeki "düzen" çubuğu ve büyüt düğmesindeki düzen menüsü
            using var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
            k.SetValue("EnableSnapAssistFlyout", value ? 1 : 0, RegistryValueKind.DWord);
            k.SetValue("EnableSnapBar", value ? 1 : 0, RegistryValueKind.DWord);
            k.SetValue("SnapAssist", value ? 1 : 0, RegistryValueKind.DWord);
        }
    }

    // ---------------------------------------------------------------- Masaüstü simgeleri ızgarası
    const string BagKey = @"Software\Microsoft\Windows\Shell\Bags\1\Desktop";
    const int AlignToGridBit = 0x4, AutoArrangeBit = 0x1;
    const int CmdAutoArrange = 0x7071, CmdAlignToGrid = 0x7074; // Masaüstü sağ tık > Görünüm menüsü komutları

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string? cls, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? cls, string? title);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

    static int Flags()
    {
        using var k = Registry.CurrentUser.OpenSubKey(BagKey);
        return k?.GetValue("FFlags") is int f ? f : 0;
    }

    const int LVM_GETEXTENDEDLISTVIEWSTYLE = 0x1037, LVS_EX_SNAPTOGRID = 0x80000;

    /// <summary>Masaüstü simgeleri ızgaraya oturuyor mu? (Gezgin'in canlı durumundan; kayıt değeri gecikmeli yazılır)</summary>
    public static bool DesktopGrid
    {
        get
        {
            var lv = FindWindowEx(DesktopView(), IntPtr.Zero, "SysListView32", null);
            if (lv == IntPtr.Zero) return (Flags() & AlignToGridBit) != 0;
            return ((long)SendMessage(lv, LVM_GETEXTENDEDLISTVIEWSTYLE, IntPtr.Zero, IntPtr.Zero) & LVS_EX_SNAPTOGRID) != 0;
        }
    }

    public static string Diagnose()
    {
        var v = DesktopView();
        var lv = FindWindowEx(v, IntPtr.Zero, "SysListView32", null);
        return $"progman={FindWindow("Progman", null)} view={v} lv={lv} grid={DesktopGrid} flags=0x{Flags():X} snap={SnapEnabled}";
    }

    /// <summary>Masaüstü simgelerini serbest bırakır (macOS'taki gibi istenen yere konur) ya da ızgarayı geri açar.</summary>
    public static void SetDesktopGrid(bool on)
    {
        var view = DesktopView();
        if (view == IntPtr.Zero) return;
        // Komutlar aç/kapa şeklinde çalışır: sadece canlı durum farklıysa gönder.
        if (((Flags() & AutoArrangeBit) != 0) && !on) SendMessage(view, 0x111, (IntPtr)CmdAutoArrange, IntPtr.Zero);
        if (DesktopGrid != on) SendMessage(view, 0x111, (IntPtr)CmdAlignToGrid, IntPtr.Zero);
    }

    static IntPtr DesktopView()
    {
        var progman = FindWindow("Progman", null);
        var view = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        if (view != IntPtr.Zero) return view;
        // Duvar kağıdı geçişleri sonrası görünüm bir WorkerW altında olabilir
        IntPtr w = IntPtr.Zero;
        while ((w = FindWindowEx(IntPtr.Zero, w, "WorkerW", null)) != IntPtr.Zero)
        {
            view = FindWindowEx(w, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (view != IntPtr.Zero) return view;
        }
        return IntPtr.Zero;
    }
}
