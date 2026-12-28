using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using static MacStyle.Native;

namespace MacStyle;

/// <summary>
/// Cam paneller (Denetim Merkezi, Takvim, Arama) için ortak davranış:
/// açık Liquid Glass görünüm, büyük yuvarlak köşeler, açılış animasyonu, dışarı tıklayınca / Esc ile kapanma.
/// Animasyonlar sadece açılırken ~0,25 sn çalışır.
/// </summary>
internal static class PopupPanel
{
    public const double Radius = 24;
    /// <summary>Geliştirme/test: paneller odağı almasın (kullanıcının yazdığı yeri bölmesin).</summary>
    public static bool TestMode;
    static readonly List<Window> open = new();

    public enum Anchor { MenuBarRight, MenuBarLeft, ScreenCenterTop, AboveDock }

    /// <summary>AboveDock panelinin dayandığı nokta (DIP): Dock'taki simgenin ortası (X) ve Dock'un üstü (Y).</summary>
    public static Point DockAnchor;
    const double DockGap = 10;

    /// <param name="glass">
    /// Cam yüzeyler. Verilmezse tek parça yuvarlak panel oluşturulur (ör. arama: ayrı çubuk + ayrı kart verir).
    /// </param>
    public static void Attach(Window w, Panel root, Anchor anchor = Anchor.MenuBarRight, Border[]? glass = null)
    {
        // Gerçek şeffaf pencere: köşeler istenildiği kadar yuvarlak, dışı tamamen görünmez.
        w.AllowsTransparency = true;
        w.Background = Brushes.Transparent;
        root.Background = Brushes.Transparent;
        IntPtr hwnd = IntPtr.Zero;
        Backdrop? backdrop = null;

        bool single = glass == null;
        if (glass == null)
        {
            var surface = new Border
            {
                CornerRadius = new CornerRadius(Radius),
                IsHitTestVisible = false,
            };
            root.Children.Insert(0, surface);
            glass = new[] { surface };
        }

        // Her cam yüzeye: bulanık arka plan + üstte parlak kenar (ayrı katman: kenar arka planı kırpmasın)
        foreach (var g in glass)
        {
            g.BorderThickness = new Thickness(0);
            Backdrop.Bind(w, g, () => backdrop);
            var rim = new Border
            {
                CornerRadius = g.CornerRadius,
                BorderThickness = new Thickness(1.2),
                BorderBrush = (Brush)Application.Current.Resources["GlassEdge"],
                IsHitTestVisible = false,
                Opacity = 0.7, // parlak kenarın asıl kısmı cam görüntüsünde hesaplanıyor
            };
            if (g.Child is UIElement inner)
            {
                // Kenarı içeriğin altına koymak için içeriği bir Grid'e sar
                g.Child = null;
                var gr = new Grid();
                rim.Margin = new Thickness(-g.Padding.Left, -g.Padding.Top, -g.Padding.Right, -g.Padding.Bottom);
                gr.Children.Add(rim);
                gr.Children.Add(inner);
                g.Child = gr;
            }
            else if (g.Parent is Panel p)
                p.Children.Insert(p.Children.IndexOf(g) + 1, rim); // tek parça panel: kökteki Grid'de camın üstü
        }

        void ApplyGlass()
        {
            bool on = App.UseTranslucency;
            GlassPalette.Apply(w, backdrop?.IsDark ?? true, on);
            foreach (var g in glass!)
                g.Background = on && backdrop != null ? backdrop.BrushFor(g) : (Brush)w.FindResource("PanelTint");
        }

        var st = new State { Window = w, Root = root, Anchor = anchor, Content = single ? root.Children[^1] : null };
        states[w] = st;
        st.ApplyGlass = ApplyGlass;
        st.Capture = () => { if (App.UseTranslucency) backdrop = LiveGlass.Excluding(LiveGlass.Own(), () => CaptureBehind(w, anchor)) ?? CaptureBehind(w, anchor); };
        // Panel açıkken arkası değişirse (video, kaydırma, taşınan pencere) cam da değişsin
        st.StartLive = () => LiveGlass.Start(glass!, () => backdrop, bd =>
        {
            bool dark = backdrop?.IsDark ?? true;
            backdrop = bd;
            if (bd.IsDark != dark) GlassPalette.Apply(w, bd.IsDark, true);
        }, () => w.IsVisible && !st.Hiding && !Backdrop.IsSuspended(w) && (DateTime.UtcNow - st.OpenedAt).TotalMilliseconds > 380);
        AnimateSetup(st);

        w.SourceInitialized += (_, _) =>
        {
            hwnd = new WindowInteropHelper(w).Handle;
            st.Hwnd = hwnd;
            ShellWindow.Prepare(hwnd, rounded: true, noActivate: false);
            if (!st.Prewarming) { HideOthers(w); st.Capture(); }
            ApplyGlass();
            App.EnergySaverChanged += ApplyGlass;
        };

        // İlk gösterim: pencerenin ilk karesi çizilince açılış tamamlanır
        w.ContentRendered += (_, _) =>
        {
            if (st.Prewarming)
            {
                st.Prewarming = false;
                w.Hide();
                return;
            }
            w.Dispatcher.BeginInvoke(() => AfterShown(st), DispatcherPriority.Render);
        };
        // Dock'un üstündeki panel alttan dayanır: boyu değişince de yeniden yerleşir
        w.SizeChanged += (_, e) => { if ((e.WidthChanged || anchor == Anchor.AboveDock && e.HeightChanged) && w.IsVisible && !st.Prewarming) Place(w, anchor); };

        // Açıldıktan hemen sonraki odak dalgalanmalarında kapanmasın.
        w.Deactivated += (_, _) =>
        {
            if (!w.IsVisible || st.Hiding || TestMode) return;
            if ((DateTime.UtcNow - st.OpenedAt).TotalMilliseconds < 400) { w.Dispatcher.BeginInvoke(() => w.Activate()); return; }
            w.Close();
        };
        w.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) w.Close(); };

        // Kapatma = animasyonla gizleme (pencere yok edilmez; bir dahaki açılış anında olur)
        w.Closing += (_, e) =>
        {
            if (Quitting || TestMode) return;
            e.Cancel = true;
            Dismiss(st, animate: true);
        };
        w.Closed += (_, _) => { st.StopOutside?.Invoke(); st.Live?.Stop(); open.Remove(w); states.Remove(w); App.EnergySaverChanged -= ApplyGlass; };
    }

    sealed class State
    {
        public required Window Window;
        public required Panel Root;
        public Anchor Anchor;
        public IntPtr Hwnd;
        public DateTime OpenedAt = DateTime.MaxValue;
        /// <summary>Dışarı tıklama/odak kaybıyla en son ne zaman kapandı.</summary>
        public DateTime DismissedAt = DateTime.MinValue;
        public bool Prewarming, Hiding;
        public Action? StopOutside;
        public Action ApplyGlass = () => { };
        public Action Capture = () => { };
        public Func<LiveGlass?> StartLive = () => null;
        public LiveGlass? Live;
        public Action? OnOpen;
        /// <summary>Camı açan/kapatan yuvarlak kırpma (cam görüntüsü hiç ölçeklenmez/kaymaz).</summary>
        public readonly RectangleGeometry Clip = new() { RadiusX = Radius, RadiusY = Radius };
        /// <summary>Sadece içerik (yazılar, düğmeler) hafifçe kayar.</summary>
        public UIElement? Content;
        public readonly TranslateTransform ContentMove = new();
    }

    static readonly Dictionary<Window, State> states = new();
    /// <summary>Uygulama kapanırken paneller gerçekten kapansın.</summary>
    public static bool Quitting;

    /// <summary>Panel her açıldığında (ilk açılış dahil) içeriğini tazelemek için.</summary>
    /// <summary>Animasyonsuz hemen gizler (ör. Arama'dan uygulama açılınca eski camı yeni pencerenin üstünde kalmasın).</summary>
    public static void HideNow(Window w)
    {
        if (states.TryGetValue(w, out var st)) { if (w.IsVisible) Dismiss(st, animate: false); }
        else w.Hide();
    }

    public static void OnOpen(Window w, Action refresh)
    {
        if (states.TryGetValue(w, out var st)) st.OnOpen += refresh;
    }

    /// <summary>
    /// Pencereyi ekran dışında görünmeden bir kez oluşturur ve çizer (pencere, çizim yüzeyi, yazı tipleri hazır olur),
    /// sonra gizler. Böylece ilk tıklamada da anında açılır.
    /// </summary>
    public static void Prewarm(Window w)
    {
        if (!states.TryGetValue(w, out var st) || w.IsVisible || st.Hwnd != IntPtr.Zero) return;
        st.Prewarming = true;
        st.Root.Opacity = 0;
        w.ShowActivated = false;
        w.Left = -20000; w.Top = -20000;
        w.Show();
    }

    static void HideOthers(Window w)
    {
        // Ekranda görünen tüm paneller (kapanma animasyonu sürenler dahil) anında gizlenir
        bool hidAny = false;
        foreach (var os in states.Values.ToArray())
            if (os.Window != w && (os.Window.IsVisible || open.Contains(os.Window)) && !os.Prewarming)
            {
                os.Hiding = false;
                Dismiss(os, animate: false);
                hidAny = true;
            }
        if (hidAny) { DwmFlush(); DwmFlush(); } // ekran görüntüsü gizlenmiş hali yansıtsın
    }

    /// <summary>Paneli açar (önceden oluşturulmuşsa anında).</summary>
    static void Open(State st)
    {
        var w = st.Window;
        st.Hiding = false;
        st.Root.IsHitTestVisible = true;
        ResetForOpen(st);
        if (st.Hwnd != IntPtr.Zero)
        {
            App.Perf("open");
            // Kapanma animasyonu sürerken yeniden açılıyorsa önce kendini de gizle: kendi camını kopyalamasın
            if (w.IsVisible) { st.Hiding = false; Dismiss(st, animate: false); DwmFlush(); }
            HideOthers(w);
            App.Perf("hid others");
            st.Capture();
            App.Perf("captured");
            Place(w, st.Anchor); // önce yerleştir: cam doğru yerde bir kez hesaplansın
            st.ApplyGlass();
            App.Perf("glass");
            w.ShowActivated = true;
            w.Show();
            App.Perf("shown");
            AfterShown(st);
            App.Perf("after shown");
        }
        else w.Show(); // ilk kez: SourceInitialized'da kopyalanır, ContentRendered'da açılış tamamlanır
    }

    static void AfterShown(State st)
    {
        var w = st.Window;
        if (!w.IsVisible || st.Hiding) return;
        Place(w, st.Anchor);
        st.OpenedAt = DateTime.UtcNow;
        if (!open.Contains(w)) open.Add(w);
        st.StopOutside?.Invoke();
        // Dışarı (boşluğa, başka pencereye, masaüstüne) tıklanınca kapan — odak alamasa bile.
        st.StopOutside = OutsideClick.Add(r => r == st.Hwnd || r == MenuBarWindow.Handle, () => { if (w.IsVisible && !TestMode) w.Close(); });
        if (!TestMode) ForceForeground(st.Hwnd);
        st.Live?.Stop();
        st.Live = st.StartLive();
        App.Perf("fg");
        BeginOpenAnimation(st);
        // İçerik tazeleme animasyon başladıktan sonra: ilk kareyi geciktirmesin
        w.Dispatcher.BeginInvoke(() => { try { st.OnOpen?.Invoke(); } catch (Exception ex) { App.Log(ex); } }, DispatcherPriority.Background);
    }

    static void Dismiss(State st, bool animate)
    {
        var w = st.Window;
        if (w.IsVisible && !st.Hiding) st.DismissedAt = DateTime.UtcNow;
        st.StopOutside?.Invoke();
        st.StopOutside = null;
        st.Live?.Stop();
        st.Live = null;
        open.Remove(w);
        if (!w.IsVisible) return;
        if (!animate)
        {
            st.Hiding = false;
            StopAnimations(st);
            st.Root.Opacity = 0;
            w.Hide();
            return;
        }
        if (st.Hiding) return;
        st.Hiding = true;
        var outDur = TimeSpan.FromMilliseconds(170);
        var ease = new QuadraticEase { EasingMode = EasingMode.EaseIn };
        var fade = new DoubleAnimation(st.Root.Opacity, 0, outDur);
        fade.Completed += (_, _) =>
        {
            if (!st.Hiding) return; // bu arada yeniden açıldı
            st.Hiding = false;
            StopAnimations(st);
            st.Root.Opacity = 0;
            w.Hide();
        };
        st.Root.IsHitTestVisible = false;
        double W = st.Root.ActualWidth, H = st.Root.ActualHeight;
        st.Clip.Rect = new Rect(0, 0, W, H);
        st.Root.Clip = st.Clip;
        st.Root.BeginAnimation(UIElement.OpacityProperty, fade);
        st.Clip.BeginAnimation(RectangleGeometry.RectProperty, new RectAnimation(new Rect(0, 0, W, H), new Rect(0, 0, W, H * 0.9), outDur) { EasingFunction = ease });
        st.ContentMove.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, -4, outDur) { EasingFunction = ease });
    }

    static void StopAnimations(State st)
    {
        st.Root.BeginAnimation(UIElement.OpacityProperty, null);
        st.Clip.BeginAnimation(RectangleGeometry.RectProperty, null);
        st.ContentMove.BeginAnimation(TranslateTransform.YProperty, null);
        st.ContentMove.Y = 0;
        st.Root.Clip = null;
    }

    /// <summary>Panelin açılacağı bölgenin (aşağıya doğru geniş tutulur) bulanık kopyası.</summary>
    static Backdrop? CaptureBehind(Window w, Anchor anchor)
    {
        double s = ShellWindow.Scale(w);
        double width = double.IsNaN(w.Width) ? 340 : w.Width;
        if (anchor == Anchor.AboveDock)
        {
            // Dock'un üstünde, yukarı doğru: panelin olası en büyük boyu kadar kopyala
            double h = w.ActualHeight > 0 ? w.ActualHeight + 40 : 460;
            double l = DockLeft(width), t = Math.Max(MenuBarWindow.BarHeight, DockAnchor.Y - DockGap - h);
            const double mm = 40;
            return Backdrop.Capture((int)((l - mm) * s), (int)((t - mm) * s), (int)((width + 2 * mm) * s), (int)((DockAnchor.Y - t + mm) * s));
        }
        double left = anchor == Anchor.MenuBarLeft ? 10 : anchor == Anchor.MenuBarRight ? SystemParameters.PrimaryScreenWidth - width - 10
                                                    : (SystemParameters.PrimaryScreenWidth - width) / 2;
        double top = anchor is Anchor.MenuBarRight or Anchor.MenuBarLeft ? MenuBarWindow.BarHeight + 6 : SystemParameters.PrimaryScreenHeight * 0.18;
        // Panel daha önce açıldıysa boyu bilinir: sadece o kadarını (+ büyüyebileceği pay) kopyala
        double height = SystemParameters.PrimaryScreenHeight - top;
        if (w.ActualHeight > 0) height = Math.Min(height, w.ActualHeight + 560); // Wi-Fi listesi açılınca uzayabilir
        // Kenarlarda kırılma, panelin biraz dışındaki içeriği de gösterir: kopyayı her yandan genişlet
        const double m = 40;
        return Backdrop.Capture((int)((left - m) * s), (int)((top - m) * s), (int)((width + 2 * m) * s), (int)((height + m) * s));
    }

    static double DockLeft(double width) =>
        Math.Clamp(DockAnchor.X - width / 2, 8, SystemParameters.PrimaryScreenWidth - width - 8);

    static void Place(Window w, Anchor anchor)
    {
        if (anchor == Anchor.AboveDock)
        {
            w.Left = DockLeft(w.ActualWidth);
            w.Top = Math.Max(MenuBarWindow.BarHeight + 6, DockAnchor.Y - DockGap - w.ActualHeight);
            return;
        }
        if (anchor is Anchor.MenuBarRight or Anchor.MenuBarLeft)
        {
            w.Left = anchor == Anchor.MenuBarLeft ? 10 : SystemParameters.PrimaryScreenWidth - w.ActualWidth - 10;
            w.Top = MenuBarWindow.BarHeight + 6;
        }
        else
        {
            w.Left = (SystemParameters.PrimaryScreenWidth - w.ActualWidth) / 2;
            w.Top = SystemParameters.PrimaryScreenHeight * 0.18;
        }
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")] static extern int DwmFlush();

    static void AnimateSetup(State st)
    {
        if (st.Content != null) st.Content.RenderTransform = st.ContentMove;
        ResetForOpen(st);
    }

    /// <summary>Açılış animasyonunun başlangıç hali (görünmez, biraz küçük).</summary>
    static void ResetForOpen(State st)
    {
        StopAnimations(st);
        st.Root.Opacity = 0;
    }

    /// <summary>
    /// Açılış: cam yerinde sabit durur (arka plan görüntüsü ölçeklenmez/kaymaz, yani arkadaki pencere "büyümez");
    /// panel yukarıdan aşağı doğru yumuşakça açılır ve belirir, içindeki yazılar/düğmeler hafifçe aşağı kayarak oturur.
    /// </summary>
    static void BeginOpenAnimation(State st)
    {
        double W = st.Root.ActualWidth, H = st.Root.ActualHeight;
        var dur = TimeSpan.FromMilliseconds(360);
        var ease = new QuinticEase { EasingMode = EasingMode.EaseOut };
        st.Root.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(170)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
        bool up = st.Anchor == Anchor.AboveDock; // Dock'tan yukarı doğru açılır
        if (W > 0 && H > 0)
        {
            double fh = Math.Max(2 * Radius, H * 0.78);
            var from = up ? new Rect(0, H - fh, W, fh) : new Rect(0, 0, W, fh);
            st.Clip.Rect = from;
            st.Root.Clip = st.Clip;
            var clip = new RectAnimation(from, new Rect(0, 0, W, H), dur) { EasingFunction = ease, FillBehavior = FillBehavior.Stop };
            // Bitince kırpma kalksın (panel sonradan uzarsa — Wi-Fi listesi — kesilmesin)
            clip.Completed += (_, _) => { if (!st.Hiding) { st.Clip.Rect = new Rect(0, 0, W, H); st.Root.Clip = null; } };
            st.Clip.BeginAnimation(RectangleGeometry.RectProperty, clip);
        }
        st.ContentMove.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(up ? 10 : -8, 0, dur) { EasingFunction = ease });
    }

    /// <summary>Panel açıksa kapatır, değilse açar. Panel bir kez oluşturulur, sonra hep yeniden kullanılır.</summary>
    public static void Toggle<T>(ref T? current, Func<T> create) where T : Window
    {
        if (current != null && states.TryGetValue(current, out var cs))
        {
            if (current.IsVisible && !cs.Hiding) { current.Close(); return; }
            // Panel açıkken simgesine tıklanınca: aynı tıklama önce "dışarı tıklandı/odak gitti" diye paneli
            // kapatmış olabilir. Hemen ardından gelen bu tıklama tekrar açmasın (aç-kapa titremesi olmasın).
            if ((DateTime.UtcNow - cs.DismissedAt).TotalMilliseconds < 350) return;
        }
        if (current != null && !states.ContainsKey(current)) current = null; // gerçekten kapanmış
        current ??= create();
        if (states.TryGetValue(current, out var st)) Open(st);
        else current.Show();
    }

    /// <summary>Panel önceden oluşturulmadıysa oluşturup ekran dışında hazırlar.</summary>
    public static void Prepare<T>(ref T? current, Func<T> create) where T : Window
    {
        current ??= create();
        Prewarm(current);
    }
}
