using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MacStyle;

/// <summary>
/// Odak modları: açıkken bildirim balonları ve sesleri gelmez, Dock simgeleri zıplayıp dikkat dağıtmaz. Bildirimler kaybolmaz,
/// Bildirim Merkezi'nde birikir. Süresi dolunca kendiliğinden kapanır; bilgisayar yeniden açılsa da süre korunur.
/// </summary>
internal static class Focus
{
    public sealed record Mode(string Key, string Name, string Icon, uint Top, uint Bottom);
    public static readonly Mode[] Modes =
    {
        new("dnd", "Rahatsız Etme", "moon", 0xFF8E8BFF, 0xFF4B45D6),
        new("work", "Ders / Çalışma", "book", 0xFF5AC8FA, 0xFF0A6CFF),
        new("game", "Oyun", "game", 0xFFB88AFA, 0xFF804AD6),
        new("sleep", "Uyku", "bed", 0xFF7CCBF5, 0xFF3A86D0),
    };

    public static event Action? Changed;
    /// <summary>Bu odak süresince susturulan bildirim sayısı.</summary>
    public static int Silenced;

    public static Mode? Current => Modes.FirstOrDefault(m => m.Key == App.Config.FocusMode);
    public static bool On => Current != null;

    /// <summary>Açılışta: önceki odak sürüyorsa devam eder, süresi geçtiyse kapanır.</summary>
    public static void Start()
    {
        App.MinuteTick += Check;
        if (On) { Check(); if (On) MacNotifications.Quiet(true); }
        Changed?.Invoke();
    }

    static void Check() { if (On && App.Config.FocusUntil is { } u && DateTime.Now >= u) Set(null, null); }

    public static void Set(string? mode, DateTime? until)
    {
        bool was = On;
        App.Config.FocusMode = mode;
        App.Config.FocusUntil = mode == null ? null : until;
        App.Config.Save();
        if (On && !was) Silenced = 0;
        if (On != was) MacNotifications.Quiet(On);
        Changed?.Invoke();
    }

    /// <summary>Seçilen modun olağan süresi: Uyku sabah 7'ye kadar, diğerleri elle kapatılana kadar.</summary>
    public static DateTime? DefaultUntil(string mode) => mode == "sleep" ? NextAt(7) : null;
    public static void Count(int n) { Silenced += n; Changed?.Invoke(); }
    static DateTime NextAt(int hour) { var t = DateTime.Today.AddHours(hour); return t > DateTime.Now ? t : t.AddDays(1); }

    public static string Status
    {
        get
        {
            if (Current is not { } m) return "Kapalı";
            string s = App.Config.FocusUntil is { } u ? $"Bitiş {u:HH:mm}" : "Açık";
            return Silenced > 0 ? $"{s}, {Silenced} bildirim susturuldu" : s;
        }
    }

    // ---------------------------------------------------------------- Seçim arayüzü (logo menüsü ve Denetim Merkezi)
    public static void Fill(Panel host)
    {
        host.Children.Clear();
        void Again() => Fill(host);
        foreach (var m in Modes)
        {
            bool on = Current == m;
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            var badge = Badge(m, 34);
            badge.Margin = new Thickness(0, 0, 12, 0);
            g.Children.Add(badge);
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(new TextBlock { Text = m.Name, FontWeight = on ? FontWeights.Bold : FontWeights.SemiBold });
            if (on) sp.Children.Add(SpeedWindow.Text(Status, 11.5, "PanelSub"));
            Grid.SetColumn(sp, 1);
            g.Children.Add(sp);
            var row = new Button { Style = (Style)Application.Current.Resources["PlainButton"], Content = g, Padding = new Thickness(8, 6, 8, 6) };
            System.Windows.Automation.AutomationProperties.SetName(row, m.Name + (on ? ", açık" : ""));
            row.Click += (_, _) => { if (on) Set(null, null); else Set(m.Key, DefaultUntil(m.Key)); Again(); };
            var back = new Border { Child = row, CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 0, 0, 2) };
            if (on) back.SetResourceReference(Border.BackgroundProperty, "Subtle");
            host.Children.Add(back);
        }
        if (Current is not { } cur) return;
        var times = new WrapPanel { Margin = new Thickness(6, 8, 0, 2) };
        foreach (var (name, until) in new (string, Func<DateTime?>)[]
                 { ("30 dk", () => DateTime.Now.AddMinutes(30)), ("1 saat", () => DateTime.Now.AddHours(1)), ("2 saat", () => DateTime.Now.AddHours(2)), ("Kapatana kadar", () => null) })
        {
            var b = SpeedWindow.Button(name, () => { Set(cur.Key, until()); Again(); });
            b.Margin = new Thickness(0, 0, 4, 4);
            times.Children.Add(b);
        }
        host.Children.Add(times);
        host.Children.Add(new Border { Margin = new Thickness(6, 4, 0, 0), Child = SpeedWindow.Text("Bildirimler kaybolmaz, saate tıklayınca açılan Bildirim Merkezi'nde birikir.", 11.5, "PanelSub") });
    }

    public static Border Badge(Mode m, double size) => MainMenuWindow.Circle(m.Icon, size, m.Top, m.Bottom);
}

/// <summary>Menü çubuğundaki odak simgesinden açılan küçük panel.</summary>
internal sealed class FocusWindow : Window
{
    readonly StackPanel list = new();

    public FocusWindow()
    {
        Title = "Odak";
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true;
        Width = 300; SizeToContent = SizeToContent.Height;
        FontFamily = (FontFamily)Application.Current.Resources["UiFont"]; FontSize = 13; UseLayoutRounding = true;
        SetResourceReference(ForegroundProperty, "PanelFg");
        var root = new Grid { Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)) };
        var sp = new StackPanel { Margin = new Thickness(14, 14, 14, 14) };
        sp.Children.Add(new TextBlock { Text = "Odak", FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new Thickness(8, 0, 0, 8) });
        sp.Children.Add(list);
        root.Children.Add(sp);
        Content = root;
        PopupPanel.Attach(this, root);
        PopupPanel.OnOpen(this, () => MacStyle.Focus.Fill(list));
        MacStyle.Focus.Fill(list);
    }
}