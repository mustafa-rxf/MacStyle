using System.Windows;
using System.Windows.Media.Animation;

namespace MacStyle;

/// <summary>
/// Panel içi bölümlerin (Wi-Fi listesi gibi) yükseklik değişimlerini yumuşak yapar: açılırken aşağı doğru uzar
/// ve içerik soluklanarak belirir, kapanırken yukarı doğru toplanır. Animasyon boyunca pencerenin cam arka planı
/// her karede yeniden hesaplanmaz; sonunda bir kez hesaplanır.
/// </summary>
internal static class Smooth
{
    static readonly Dictionary<FrameworkElement, DoubleAnimation> running = new();
    static readonly IEasingFunction Ease = new CubicEase { EasingMode = EasingMode.EaseInOut };

    /// <summary>Gizli bölümü açar.</summary>
    public static void Expand(FrameworkElement el, int ms = 300)
    {
        if (el.Visibility == Visibility.Visible && el.Height is double.NaN) return;
        double from = el.Visibility == Visibility.Visible ? el.ActualHeight : 0;
        el.Visibility = Visibility.Visible;
        Animate(el, from, Natural(el), ms, fadeIn: from < 1);
    }

    /// <summary>Bölümü toplayıp gizler.</summary>
    public static void Collapse(FrameworkElement el, int ms = 240)
    {
        if (el.Visibility != Visibility.Visible) return;
        Animate(el, el.ActualHeight, 0, ms, fadeIn: false, collapseAtEnd: true);
    }

    /// <summary>İçeriği değiştirir (liste dolması, "daha fazla" vb.) ve yükseklik farkını yumuşakça geçer.</summary>
    public static void Resize(FrameworkElement el, Action change, int ms = 260)
    {
        if (el.Visibility != Visibility.Visible || el.ActualHeight <= 0) { change(); return; }
        double from = el.ActualHeight;
        change();
        double to = Natural(el);
        if (Math.Abs(to - from) < 1)
        {
            if (running.Remove(el) && Window.GetWindow(el) is { } w0) Backdrop.Resume(w0);
            el.Height = double.NaN;
            return;
        }
        Animate(el, from, to, ms, fadeIn: false);
    }

    /// <summary>Kısıtsız (doğal) yükseklik.</summary>
    static double Natural(FrameworkElement el)
    {
        el.BeginAnimation(FrameworkElement.HeightProperty, null);
        el.Height = double.NaN;
        double width = el.ActualWidth > 0 ? el.ActualWidth + el.Margin.Left + el.Margin.Right : double.PositiveInfinity;
        el.Measure(new Size(width, double.PositiveInfinity));
        return Math.Max(0, el.DesiredSize.Height - el.Margin.Top - el.Margin.Bottom);
    }

    static void Animate(FrameworkElement el, double from, double to, int ms, bool fadeIn, bool collapseAtEnd = false)
    {
        var w = Window.GetWindow(el);
        // Aynı öğede süren animasyon varsa onun yerini alır (cam askıya alma sayısı bir kez tutulur)
        bool already = running.ContainsKey(el);
        if (w != null && !already) Backdrop.Suspend(w);
        // Cam son boyuta göre bir kez hesaplanıp üste sabitlenir (esnemesin)
        if (w != null) Backdrop.PrepareResize(w, to - from);
        el.ClipToBounds = true;
        var a = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = Ease, FillBehavior = FillBehavior.Stop };
        running[el] = a;
        a.Completed += (_, _) =>
        {
            if (!running.TryGetValue(el, out var cur) || cur != a) return; // yerini yenisi aldı
            running.Remove(el);
            // Animasyon bitince doğal yüksekliğe bırak (içerik sonradan değişirse kendiliğinden uyar)
            el.Height = double.NaN;
            if (collapseAtEnd) { el.Visibility = Visibility.Collapsed; el.BeginAnimation(UIElement.OpacityProperty, null); }
            if (w != null) Backdrop.Resume(w);
        };
        el.Height = to;
        el.BeginAnimation(FrameworkElement.HeightProperty, a);
        if (fadeIn)
            el.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(ms + 80))
            { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
        else if (collapseAtEnd)
            el.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(ms * 0.7)));
    }
}
