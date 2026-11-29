using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using static MacStyle.Native;

namespace MacStyle;

/// <summary>
/// macOS Cmd+Tab benzeri uygulama değiştirici: ekranın ortasında cam panel, uygulama başına bir büyük simge,
/// seçili olanın arkasında yumuşak vurgu ve altında adı. Odak çalmaz (klavyeyi kanca yönetir).
/// </summary>
public partial class AppSwitcherWindow : Window
{
    const double IconDip = 64, Cell = 84;
    readonly List<AppWindowGroup> apps;
    readonly List<Border> cells = new();
    IntPtr hwnd;
    int index;
    Backdrop? backdrop;

    internal AppSwitcherWindow(List<AppWindowGroup> apps, int start)
    {
        InitializeComponent();
        this.apps = apps;
        index = start;

        int px = (int)Math.Ceiling(IconDip * 1.5);
        foreach (var g in apps)
        {
            var img = new Image
            {
                Width = IconDip, Height = IconDip,
                Source = IconLoader.ForApp(g.Id, g.ExePath, null, g.Windows[0], px),
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            var cell = new Border
            {
                Width = Cell, Height = Cell, CornerRadius = new CornerRadius(18),
                Child = img, Background = Brushes.Transparent,
            };
            cells.Add(cell);
            Apps.Items.Add(cell);
        }

        SourceInitialized += (_, _) =>
        {
            hwnd = new WindowInteropHelper(this).Handle;
            ShellWindow.Prepare(hwnd, rounded: true, noActivate: true);
            bool on = App.UseTranslucency;
            // Ekranın ortasını (pencere henüz görünmeden) kopyala: cam arka planı + yazı rengi buna uyar
            double s = ShellWindow.Scale(this);
            int sw = GetSystemMetrics(SM_CXSCREEN), sh = GetSystemMetrics(SM_CYSCREEN);
            int bw = Math.Min(sw, (int)((apps.Count * Cell + 110) * s)), bh = (int)(230 * s);
            backdrop = on ? Backdrop.Capture((sw - bw) / 2, (sh - bh) / 2, bw, bh) : null;
            GlassPalette.Apply(this, backdrop?.IsDark ?? true, on);
            if (backdrop != null) Surface.Background = backdrop.BrushFor(Surface); // yerleşim zaten yapılmış olabilir
            Select(index);
        };
        SizeChanged += (_, _) =>
        {
            Left = (SystemParameters.PrimaryScreenWidth - ActualWidth) / 2;
            Top = (SystemParameters.PrimaryScreenHeight - ActualHeight) / 2;

        };
        Loaded += (_, _) =>
        {
            // Hafif büyüyerek belirme
            var s = new ScaleTransform(0.96, 0.96);
            Content.RenderTransform = s;
            Content.RenderTransformOrigin = new Point(0.5, 0.5);
            var d = TimeSpan.FromMilliseconds(140);
            s.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, d) { EasingFunction = new CubicEase() });
            s.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, d) { EasingFunction = new CubicEase() });
        };
        Backdrop.Bind(this, Surface, () => backdrop);
        Select(start);
    }

    internal void Select(int i)
    {
        index = i;
        for (int k = 0; k < cells.Count; k++)
            if (k == i) cells[k].SetResourceReference(Border.BackgroundProperty, "SubtleStrong");
            else cells[k].Background = Brushes.Transparent;
        var g = apps[i];
        AppName.Text = AppNames.For(g.Id, g.ExePath, g.Windows[0]);
    }
}

/// <summary>
/// Alt+Tab'ı yakalar. Düşük seviye klavye kancası sadece tuş olaylarında çalışır; boşta hiç uyanmaz.
/// Alt+Tab / Alt+Shift+Tab: sonraki/önceki uygulama, Alt bırakılınca geçiş, Esc: iptal.
/// Hızlı bir Alt+Tab'da panel hiç gösterilmez, doğrudan önceki uygulamaya geçilir (macOS'taki gibi).
/// </summary>
internal static class AppSwitcher
{
    const int WH_KEYBOARD_LL = 13, WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105;
    const uint LLKHF_INJECTED = 0x10, LLKHF_ALTDOWN = 0x20;
    const int VK_TAB = 0x09, VK_SHIFT = 0x10, VK_MENU = 0x12, VK_LMENU = 0xA4, VK_RMENU = 0xA5, VK_ESCAPE = 0x1B,
              VK_LEFT = 0x25, VK_RIGHT = 0x27;

    static IntPtr hook;
    static LowLevelKeyboardProc? proc; // GC'ye karşı tutulur
    static List<AppWindowGroup>? apps;
    static int index;
    static AppSwitcherWindow? window;
    static System.Windows.Threading.DispatcherTimer? showTimer;

    public static void Start()
    {
        if (hook != IntPtr.Zero) return;
        proc = Hook;
        hook = SetWindowsHookEx(WH_KEYBOARD_LL, proc, GetModuleHandle(null), 0);
        if (hook == IntPtr.Zero) App.Log(new Exception("Klavye kancası kurulamadı"));
    }

    public static void Stop()
    {
        if (hook != IntPtr.Zero) { UnhookWindowsHookEx(hook); hook = IntPtr.Zero; }
        Cancel();
    }

    static bool Active => apps != null;

    static IntPtr Hook(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            var k = System.Runtime.InteropServices.Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            int msg = (int)wParam;
            bool down = msg is WM_KEYDOWN or WM_SYSKEYDOWN, up = msg is WM_KEYUP or WM_SYSKEYUP;
            try
            {
                if ((k.flags & LLKHF_INJECTED) == 0)
                {
                    if (k.vkCode == VK_TAB && down && (k.flags & LLKHF_ALTDOWN) != 0)
                    {
                        bool back = GetAsyncKeyState(VK_SHIFT) < 0;
                        if (!Active) Begin(back); else Step(back ? -1 : 1);
                        return (IntPtr)1; // Windows'un Alt+Tab'ı açılmasın
                    }
                    if (Active)
                    {
                        if (up && k.vkCode is VK_MENU or VK_LMENU or VK_RMENU) { Commit(); }
                        else if (down && k.vkCode == VK_ESCAPE) { Cancel(); return (IntPtr)1; }
                        else if (down && k.vkCode == VK_RIGHT) { Step(1); return (IntPtr)1; }
                        else if (down && k.vkCode == VK_LEFT) { Step(-1); return (IntPtr)1; }
                    }
                }
            }
            catch (Exception ex) { App.Log(ex); Cancel(); }
        }
        return CallNextHookEx(hook, code, wParam, lParam);
    }

    static void Begin(bool back)
    {
        var list = WindowTracker.Enumerate(); // pencere sırasına göre: en son kullanılan önde
        if (list.Count == 0) return;
        apps = list;
        // Alt bırakılınca ön plandaki uygulamanın menüsü açılmasın: anlamsız bir tuş gönder.
        keybd_event(0xE8, 0, 0, UIntPtr.Zero);
        keybd_event(0xE8, 0, 2, UIntPtr.Zero);

        index = list.Count > 1 ? (back ? list.Count - 1 : 1) : 0;
        // Hızlı Alt+Tab'da panel görünmesin; Alt basılı tutulursa kısa süre sonra açılsın.
        showTimer ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(110) };
        showTimer.Tick -= ShowTick;
        showTimer.Tick += ShowTick;
        showTimer.Start();
    }

    static void ShowTick(object? s, EventArgs e)
    {
        showTimer!.Stop();
        if (!Active || window != null) return;
        window = new AppSwitcherWindow(apps!, index);
        window.Show();
    }

    static void Step(int dir)
    {
        if (apps == null || apps.Count == 0) return;
        index = (index + dir + apps.Count) % apps.Count;
        if (window == null) ShowTick(null, EventArgs.Empty); // ikinci Tab: hemen göster
        window?.Select(index);
    }

    static void Commit()
    {
        var target = apps != null && apps.Count > 0 ? apps[index].Windows[0] : IntPtr.Zero;
        Cancel();
        // Kanca içinde Alt hâlâ basılı sayılır; bu sırada Windows ön plana geçmeye izin verir.
        if (target != IntPtr.Zero) ActivateWindow(target);
    }

    static void Cancel()
    {
        showTimer?.Stop();
        apps = null;
        window?.Close();
        window = null;
    }
}
