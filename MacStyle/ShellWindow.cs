using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using static MacStyle.Native;

namespace MacStyle;

/// <summary>Menü çubuğu, Dock ve paneller için ortak pencere hazırlığı.</summary>
internal static class ShellWindow
{
    public static void Prepare(IntPtr hwnd, bool rounded, bool noActivate = true)
    {
        if (Showcase.Active) Showcase.Cloak(hwnd); // README görselleri üretilirken pencere ekranda görünmesin
        // Alt+Tab'da görünmesin, (menü çubuğu ve Dock) tıklanınca odağı çalmasın.
        long ex = (long)GetWindowLongPtr(hwnd, GWL_EXSTYLE);
        ex |= WS_EX_TOOLWINDOW;
        if (noActivate) ex |= WS_EX_NOACTIVATE;
        ex &= ~WS_EX_APPWINDOW;
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(ex));

        int dark = 1;
        DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, 4);
        // Pencereler şeffaf (katmanlı); köşeleri WPF çiziyor. DWM'in köşesini ve kenarlığını kapat.
        int corner = 1 /*DONOTROUND*/;
        DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, 4);
        int border = unchecked((int)0xFFFFFFFE); // DWMWA_COLOR_NONE
        DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref border, 4);
    }

    public static double Scale(Visual v) => VisualTreeHelper.GetDpi(v).DpiScaleY;
}
