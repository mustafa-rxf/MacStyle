using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace MacStyle;

/// <summary>
/// Dock simgesinin üstündeki uygulama adı etiketi. WPF'in ToolTip'i her gösterimde yeni bir pencere oluşturuyordu
/// (her seferinde 30-220 ms arayüz donması); bu etiket tek bir penceredir, bir kez oluşturulur, sadece yazısı ve
/// yeri değişip gösterilir/gizlenir. Odak almaz, fareyi geçirir.
/// </summary>
internal sealed class DockLabel : Window
{
    static DockLabel? instance;
    static FrameworkElement? target;
    static readonly DispatcherTimer delay = new(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(120) };

    readonly TextBlock text = new() { FontSize = 12.5 };
    readonly Border box;

    /// <summary>Pencereyi önceden hazırlar (ilk gösterimde de takılma olmasın).</summary>
    public static void Prewarm()
    {
        if (instance != null) return;
        instance = new DockLabel();
        instance.box.Visibility = Visibility.Hidden;
        instance.Left = -10000; instance.Top = -10000; instance.Width = 40; instance.Height = 20;
        instance.Show();
    }

    /// <summary>Fare bir simgeye girdi: kısa bir beklemeden sonra (fare hâlâ oradaysa) adı göster.</summary>
    public static void Hover(FrameworkElement element, string? name)
    {
        if (string.IsNullOrEmpty(name)) { HideNow(); return; }
        target = element;

        delay.Stop();
        if (Shown) { ShowFor(element, name); return; } // simgeler arasında gezerken beklemeden
        delay.Tick -= OnDelay;
        delay.Tick += OnDelay;
        pendingName = name;
        delay.Start();
    }

    static string? pendingName;
    static bool Shown => instance?.box.Visibility == Visibility.Visible;

    static void OnDelay(object? sender, EventArgs e)
    {
        delay.Stop();
        if (target is { IsMouseOver: true } t && pendingName != null) ShowFor(t, pendingName);
    }

    public static void Leave(FrameworkElement element)
    {
        if (target != element) return;
        HideNow();
    }

    public static void HideNow()
    {
        delay.Stop();
        target = null;
        if (Shown) instance!.box.Visibility = Visibility.Hidden;
    }

    static void ShowFor(FrameworkElement element, string name)
    {
        if (PresentationSource.FromVisual(element) == null) return;
        Prewarm();
        var w = instance!;
        w.text.Text = name;
        w.box.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = w.box.DesiredSize;
        double s = ShellWindow.Scale(element);
        var tl = element.PointToScreen(new Point(0, 0));
        // Yer ve boyut tek çağrıda (Left/Top/Width/Height ayrı ayrı verilince pencere dört kez yeniden çiziliyordu);
        // aynı zamanda en üste alınır ki Dock'un altında kalmasın
        double cx = tl.X + element.ActualWidth * s / 2;
        int wPx = (int)Math.Ceiling(size.Width * s), hPx = (int)Math.Ceiling(size.Height * s);
        if (!w.IsVisible) w.Show();
        SetWindowPos(new WindowInteropHelper(w).Handle, (IntPtr)(-1) /*HWND_TOPMOST*/, (int)Math.Round(cx - wPx / 2.0), (int)Math.Round(tl.Y - hPx - 4 * s),
                     wPx, hPx, 0x0010 /*SWP_NOACTIVATE*/ | 0x0200 /*SWP_NOOWNERZORDER*/);
        w.box.Visibility = Visibility.Visible;
    }

    DockLabel()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        IsHitTestVisible = false;
        UseLayoutRounding = true;
        text.FontFamily = (FontFamily)Application.Current.Resources["UiFont"];
        text.Foreground = (Brush)Application.Current.Resources["MenuFg"];
        box = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xF2, 0xF6, 0xF6, 0xF8)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x24, 0, 0, 0)),
            BorderThickness = new Thickness(0.5), CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 4, 10, 5),
            Child = text,
        };
        Content = box;
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            ShellWindow.Prepare(hwnd, rounded: false, noActivate: true);
            // Fareyi geçirsin: etiket simgelerin üstüne binerse Dock fareyi kaybetmesin
            SetWindowLongPtr(hwnd, -20 /*GWL_EXSTYLE*/, (IntPtr)((long)GetWindowLongPtr(hwnd, -20) | 0x20 /*WS_EX_TRANSPARENT*/));
        };
    }

    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
    [DllImport("user32.dll")] static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);
}
