using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace MacStyle;

/// <summary>
/// Sağ tık menüleri ve alt menüler Liquid Glass olur: menü açıldığı an penceresi bir anlığına görünmez yapılır
/// (DWM "cloak", titreme yok), arkasındaki ekran kopyalanıp bulanıklaştırılır, kenarları kırılan cam olarak
/// menünün zemini yapılır. Sonra menü macOS gibi hafifçe büyüyerek belirir. Cam sadece açılışta bir kez hesaplanır.
/// </summary>
internal static class MenuGlass
{
    [DllImport("dwmapi.dll")] static extern int DwmFlush();
    const int DWMWA_CLOAK = 13;

    public static void Register()
    {
        EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent,
            new RoutedEventHandler((s, _) =>
            {
                var menu = (ContextMenu)s;
                if (menu.Template?.FindName("Surface", menu) is Border surface) Apply(menu, surface);
            }));
        EventManager.RegisterClassHandler(typeof(MenuItem), MenuItem.SubmenuOpenedEvent,
            new RoutedEventHandler((s, e) =>
            {
                if (e.OriginalSource != s) return; // iç içe alt menülerde her biri kendi için
                var item = (MenuItem)s;
                if (item.Template?.FindName("PART_Popup", item) is Popup { Child: Border surface }) Apply(surface, surface);
            }));
    }

    /// <param name="host">Animasyonu yapılacak öğe (menünün kendisi ya da alt menünün kutusu).</param>
    /// <param name="surface">Cam ile boyanacak dış kenarlık.</param>
    static void Apply(FrameworkElement host, Border surface)
    {
        host.BeginAnimation(UIElement.OpacityProperty, null); // önceki açılışın animasyonu kalmasın
        // Cam hazır olana kadar görünmesin; tam 0 değil: saydam pencere fareyi geçirir, menü fareyi kaybedip kapanır
        host.Opacity = 0.02;
        host.Dispatcher.BeginInvoke(() =>
        {
            try { Glass(surface); }
            catch (Exception ex) { App.Log(ex); }
            Appear(host);
        }, DispatcherPriority.Render);
    }

    static void Glass(Border surface)
    {
        if (!App.UseTranslucency || surface.ActualWidth <= 0) return;
        if (PresentationSource.FromVisual(surface) is not HwndSource src) return;
        IntPtr hwnd = src.Handle;
        var tl = surface.PointToScreen(new Point(0, 0));
        var br = surface.PointToScreen(new Point(surface.ActualWidth, surface.ActualHeight));
        int on = 1, off = 0;
        // Menü penceresi ekrandan anlık çekilir: kopyada kendisi görünmesin
        Native.DwmSetWindowAttribute(hwnd, DWMWA_CLOAK, ref on, 4);
        var dock = DockWindow.Instance;
        bool dockHidden = dock?.HideFromCapture(true) ?? false;
        DwmFlush();
        Backdrop? bd;
        try
        {
            const int m = 24; // kenarda kırılma: biraz dışını da kopyala
            bd = Backdrop.Capture((int)tl.X - m, (int)tl.Y - m, (int)(br.X - tl.X) + 2 * m, (int)(br.Y - tl.Y) + 2 * m, Backdrop.Tone.Auto, 3);
        }
        finally
        {
            Native.DwmSetWindowAttribute(hwnd, DWMWA_CLOAK, ref off, 4);
            if (dockHidden) dock!.HideFromCapture(false);
        }
        if (bd != null) surface.Background = bd.BrushFor(surface);
    }

    static void Appear(FrameworkElement host)
    {
        var scale = new ScaleTransform(0.96, 0.96);
        host.RenderTransform = scale;
        host.RenderTransformOrigin = new Point(0.5, 0);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var d = TimeSpan.FromMilliseconds(150);
        host.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.02, 1, TimeSpan.FromMilliseconds(110)));
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.96, 1, d) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.96, 1, d) { EasingFunction = ease });
    }
}
