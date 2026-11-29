using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using static MacStyle.Native;

namespace MacStyle;

/// <summary>macOS pil menüsü benzeri ayrıntılı pil paneli (menü çubuğundaki pil simgesi).</summary>
public partial class BatteryWindow : Window
{
    bool loading = true;

    public BatteryWindow()
    {
        InitializeComponent();
        PopupPanel.Attach(this, Root);
        Refresh();

        Action onSaver = () => Dispatcher.BeginInvoke(UpdateSaver);
        App.EnergySaverChanged += onSaver;
        Closed += (_, _) => App.EnergySaverChanged -= onSaver;

        PopupPanel.OnOpen(this, () => { Refresh(); LoadDetails(); });
    }

    /// <summary>Hızlı bilgiler (her açılışta).</summary>
    void Refresh()
    {
        loading = true;
        UpdateStatus();
        var mode = PowerControl.CurrentMode;
        (mode == PowerControl.Mode.Efficiency ? ModeEff : mode == PowerControl.Mode.Performance ? ModePerf : ModeBal).IsChecked = true;
        UpdateSaver();
        loading = false;
    }

    async void LoadDetails()
    {
        {
            // Ayrıntılar ve enerji ölçümü arka planda (panel hemen açılsın)
            var info = await Task.Run(PowerControl.ReadBattery);
            HealthText.Text = info.HealthPercent is int h ? $"%{h}" + (h >= 80 ? " · Normal" : " · Bakım önerilir") : "—";
            CyclesText.Text = info.Cycles?.ToString(CultureInfo.CurrentCulture) ?? "—";
            WattsText.Text = info.Watts is double w ? $"{w:0.0} W" + (info.Charging ? " (şarj)" : "") : "—";

            var apps = await PowerControl.TopEnergyAppsAsync();
            EnergyApps.Children.Clear();
            if (apps.Count == 0)
                EnergyApps.Children.Add(new TextBlock { Text = "Yok — her şey sakin.", Style = (Style)FindResource("Sub") });
            int px = (int)Math.Ceiling(18 * ShellWindow.Scale(this));
            foreach (var (name, exe, pct) in apps)
            {
                var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
                var icon = new Image { Width = 18, Height = 18, Margin = new Thickness(0, 0, 8, 0),
                                       Source = exe != null ? IconLoader.ForPath(exe, px) : null };
                row.Children.Add(icon);
                var p = new TextBlock { Text = $"%{pct:0}", Style = (Style)FindResource("Sub") };
                DockPanel.SetDock(p, Dock.Right);
                row.Children.Add(p);
                row.Children.Add(new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis });
                row.Opacity = 0;
                EnergyApps.Children.Add(row);
                row.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(250)));
            }
        }
    }

    void UpdateStatus()
    {
        if (!GetSystemPowerStatus(out var st) || st.BatteryLifePercent > 100)
        {
            PercentText.Text = "—"; StateText.Text = "Pil bulunamadı";
            return;
        }
        int pct = st.BatteryLifePercent;
        bool plugged = st.ACLineStatus == 1, charging = (st.BatteryFlag & 8) != 0;
        PercentText.Text = $"%{pct}";
        StateText.Text = plugged ? (charging ? "Şarj oluyor" : pct >= 99 ? "Tamamen dolu" : "Prize takılı · şarj beklemede")
                       : st.BatteryLifeTime > 0 ? $"Pilde · {TimeSpan.FromSeconds(st.BatteryLifeTime):h' sa 'mm' dk'} kaldı" : "Pilde";

        Level.Background = new SolidColorBrush(pct <= 20 && !plugged ? Color.FromRgb(0xFF, 0x3B, 0x30)
                                             : App.EnergySaver ? Color.FromRgb(0xFF, 0xCC, 0x00) : Color.FromRgb(0x34, 0xC7, 0x59));
        // Dolum çubuğu her açılışta yumuşakça dolsun
        void Fill()
        {
            double full = ((FrameworkElement)Level.Parent).ActualWidth;
            Level.BeginAnimation(WidthProperty, new DoubleAnimation(0, Math.Max(14, full * pct / 100.0), TimeSpan.FromMilliseconds(500))
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }
        if (IsLoaded) Fill(); else Loaded += (_, _) => Fill();
    }

    void UpdateSaver()
    {
        SaverToggle.IsChecked = App.EnergySaver;
        GetSystemPowerStatus(out var st);
        SaverText.Text = App.EnergySaver ? "Açık · arka plan işleri ve efektler azaltıldı"
                       : st.ACLineStatus == 1 ? "Prize takılıyken kapalı" : "Kapalı · pil ömrünü uzatmak için aç";
    }

    async void Saver_Click(object sender, RoutedEventArgs e)
    {
        bool on = SaverToggle.IsChecked == true;
        SaverText.Text = on ? "Açılıyor…" : "Kapatılıyor…";
        bool ok = await Task.Run(() => PowerControl.SetEnergySaver(on));
        App.RefreshEnergySaver();
        UpdateSaver();
        GetSystemPowerStatus(out var st);
        if (on && !ok && st.ACLineStatus == 1) SaverText.Text = "Prize takılı: fişten çekince otomatik açılacak";
        else if (on && !ok)
        {
            SaverText.Text = "Windows izin vermedi · açılan Windows ayarından açın";
            PowerControl.OpenEnergySaverSettings();
        }
        // Gerçek durum değişince (güç bildirimi) UpdateSaver tekrar çalışır.
    }

    void Mode_Checked(object sender, RoutedEventArgs e)
    {
        if (loading) return;
        var m = sender == ModeEff ? PowerControl.Mode.Efficiency : sender == ModePerf ? PowerControl.Mode.Performance : PowerControl.Mode.Balanced;
        if (!PowerControl.SetMode(m)) App.Log(new Exception("Güç modu değiştirilemedi"));
    }

    void Settings_Click(object sender, RoutedEventArgs e)
    {
        Close();
        try { Process.Start(new ProcessStartInfo("ms-settings:batterysaver") { UseShellExecute = true }); } catch { }
    }
}
