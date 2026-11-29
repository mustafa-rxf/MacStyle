using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using static MacStyle.Native;

namespace MacStyle;

/// <summary>
/// Ekranın en altındaki 2 piksellik görünmez şerit. Fare buraya değince Windows bize
/// fare olayı gönderir ve Dock çıkar. Fareyi sürekli izleyen bir kanca (hook) ya da
/// zamanlayıcı yok: fare şeridin dışındayken uygulama hiç uyanmaz.
/// </summary>
internal sealed class EdgeTrigger : Window
{
    IntPtr hwnd;

    public EdgeTrigger()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Width = 1; Height = 1;
        // Tamamen saydam (alfa=0) pencereler fareyi almaz; alfa=1 gözle görülmez ama tıklanabilir.
        Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
        Title = "MacStyle Dock Tetikleyici";
        SourceInitialized += (_, _) =>
        {
            hwnd = new WindowInteropHelper(this).Handle;
            long ex = (long)GetWindowLongPtr(hwnd, GWL_EXSTYLE);
            SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(ex | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE));
        };
    }

    public void PlaceAt(int x, int y, int w, int h)
    {
        if (hwnd == IntPtr.Zero) return;
        SetWindowPos(hwnd, HWND_TOPMOST, x, y, w, h, SWP_NOACTIVATE | SWP_SHOWWINDOW);
    }
}
