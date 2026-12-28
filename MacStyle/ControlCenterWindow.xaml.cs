using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Windows.Devices.Radios;
using Windows.Devices.WiFi;
using Windows.Networking.Connectivity;
using Windows.Security.Credentials;
using static MacStyle.Native;

namespace MacStyle;

public sealed class NetItem : System.ComponentModel.INotifyPropertyChanged
{
    public required string Ssid { get; init; }
    public int Bars { get; init; }
    public bool Secure { get; init; }
    public bool Connected { get; init; }
    /// <summary>Örnek veride (README görselleri) yok.</summary>
    public WiFiAvailableNetwork? Network { get; init; }

    string state = "";
    /// <summary>"" | "Connecting" | "Done" | "Failed" — satırdaki animasyonu sürer.</summary>
    public string State
    {
        get => state;
        set { state = value; PropertyChanged?.Invoke(this, new(nameof(State))); }
    }
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

    public string SignalGlyph => Bars switch { >= 4 => "", 3 => "", 2 => "", _ => "" };
    public Visibility LockVisibility => Secure ? Visibility.Visible : Visibility.Collapsed;
    public Visibility CheckVisibility => Connected ? Visibility.Visible : Visibility.Collapsed;
    public FontWeight Weight => Connected ? FontWeights.SemiBold : FontWeights.Normal;
}

/// <summary>
/// macOS Denetim Merkezi benzeri panel. Sadece açıkken çalışır; kapanınca hiçbir şey arka planda kalmaz.
/// Wi-Fi taraması yalnızca ağ listesi açıldığında yapılır (tarama radyoyu çalıştırır, pil harcar).
/// </summary>
public partial class ControlCenterWindow : Window
{
    bool expandWifi;
    /// <summary>Bir sonraki açılışta Wi-Fi ağ listesi açık mı gelsin.</summary>
    public bool ExpandWifi { set => expandWifi = value; }
    Radio? wifiRadio, btRadio;
    bool loading = true;
    readonly DispatcherTimer brightnessDebounce = new() { Interval = TimeSpan.FromMilliseconds(60) };

    public ControlCenterWindow(bool expandWifi = false)
    {
        this.expandWifi = expandWifi;
        InitializeComponent();
        PopupPanel.Attach(this, Root);
        WifiList.ResizeTarget = WifiPanel;
        WifiList.Connected += UpdateWifiSubtitle;
        brightnessDebounce.Tick += (_, _) =>
        {
            brightnessDebounce.Stop();
            int v = (int)BrightnessSlider.Value;
            Task.Run(() => Brightness.Set(v));
        };
        UpdateFocusTile();
        bool first = true;
        PopupPanel.OnOpen(this, async () => { UpdateFocusTile(); if (first) { first = false; await InitAsync(); } else await RefreshAsync(); });
        Closed += (_, _) => brightnessDebounce.Stop();
    }

    // ---------------------------------------------------------------- Odak
    void UpdateFocusTile()
    {
        var m = MacStyle.Focus.Current;
        FocusToggle.IsChecked = m != null;
        FocusIcon.Kind = m?.Icon ?? "moon";
        FocusName.Text = m?.Name ?? "Odak";
        FocusSub.Text = MacStyle.Focus.Status;
    }
    void FocusToggle_Click(object sender, RoutedEventArgs e) { MacStyle.Focus.Set(MacStyle.Focus.On ? null : "dnd", null); UpdateFocusTile(); }
    void FocusOpen_Click(object sender, RoutedEventArgs e) => MenuBarWindow.Instance?.OpenFocus();

    // ---------------------------------------------------------------- Ses çıkışı ve uygulama sesleri
    async void AudioExpand_Click(object sender, RoutedEventArgs e)
    {
        if (AudioPanel.Visibility == Visibility.Visible) { Smooth.Collapse(AudioPanel); AudioChevron.Text = "\uE76C"; return; }
        await FillAudioAsync();
        AudioChevron.Text = "\uE70D";
        Smooth.Expand(AudioPanel);
    }

    void UpdateAudioDevice(List<AudioMixer.Device> devices) => AudioDeviceName.Text = devices.FirstOrDefault(d => d.IsDefault)?.Name ?? "";

    async Task FillAudioAsync()
    {
        var devices = await Task.Run(AudioMixer.Devices);
        var apps = AudioMixer.Apps(); // oturum nesneleri kaydırıcılar için arayüz iş parçacığında kalır
        UpdateAudioDevice(devices);
        AudioPanel.Children.Clear();
        AudioPanel.Children.Add(Caption(devices.Count == 0 ? "Ses çıkışı bulunamadı" : "Çıkış"));
        foreach (var d in devices)
        {
            var row = new DockPanel();
            var tick = new TextBlock { Text = "✓", Width = 18, Visibility = d.IsDefault ? Visibility.Visible : Visibility.Hidden };
            row.Children.Add(tick);
            row.Children.Add(new TextBlock { Text = d.Name, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 12.5 });
            var b = new Button { Style = (Style)FindResource("PlainButton"), Padding = new Thickness(6, 4, 6, 4), Content = row, ToolTip = d.Name };
            b.Click += async (_, _) =>
            {
                if (d.IsDefault || !AudioMixer.SetDefault(d.Id)) return;
                await FillAudioAsync();
                loading = true;
                if (Audio.Get() is double v) VolumeSlider.Value = v;
                loading = false;
            };
            AudioPanel.Children.Add(b);
        }
        if (apps.Count == 0) return;
        AudioPanel.Children.Add(Caption("Uygulamalar"));
        foreach (var a in apps.Take(6))
        {
            var g = new Grid { Margin = new Thickness(2, 3, 2, 5) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.Children.Add(new TextBlock { Text = a.Name, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 8, 0), ToolTip = a.Name });
            var s = new Slider { Style = (Style)FindResource("MacSlider"), Tag = "\uE767", Value = a.Volume };
            s.ValueChanged += (_, ev) => a.Volume = ev.NewValue;
            Grid.SetColumn(s, 1);
            g.Children.Add(s);
            AudioPanel.Children.Add(g);
        }

        TextBlock Caption(string t) => new() { Text = t, Style = (Style)FindResource("Sub"), Margin = new Thickness(2, 10, 0, 4) };
    }

    async Task InitAsync()
    {
        _ = Task.Run(AudioMixer.Devices).ContinueWith(t => UpdateAudioDevice(t.Result), TaskScheduler.FromCurrentSynchronizationContext());
        UpdateBattery();
        UpdateSaverTile();
        Action onSaver = () => Dispatcher.BeginInvoke(() => { UpdateSaverTile(); UpdateBattery(); });
        App.EnergySaverChanged += onSaver;
        Closed += (_, _) => App.EnergySaverChanged -= onSaver;
        _ = UpdateWifiSubtitleAsync();
        var vol = Audio.Get();
        if (vol is double v) VolumeSlider.Value = v; else VolumeTile.Visibility = Visibility.Collapsed;

        var br = await Task.Run(Brightness.Get);
        if (br is int b) BrightnessSlider.Value = b; else BrightnessTile.Visibility = Visibility.Collapsed;
        loading = false;

        try
        {
            if (await Radio.RequestAccessAsync() == RadioAccessStatus.Allowed)
            {
                var radios = await Radio.GetRadiosAsync();
                wifiRadio = radios.FirstOrDefault(r => r.Kind == RadioKind.WiFi);
                btRadio = radios.FirstOrDefault(r => r.Kind == RadioKind.Bluetooth);
            }
        }
        catch (Exception ex) { App.Log(ex); }

        WifiToggle.IsChecked = wifiRadio?.State == RadioState.On;
        WifiToggle.IsEnabled = wifiRadio != null;
        BtToggle.IsChecked = btRadio?.State == RadioState.On;
        BtToggle.IsEnabled = btRadio != null;
        BtSub.Text = btRadio == null ? "Yok" : btRadio.State == RadioState.On ? "Açık" : "Kapalı";

        if (expandWifi) await ShowNetworksAsync();
    }

    /// <summary>Yeniden açılışta (pencere önceden oluşturulmuş) değerleri tazeler.</summary>
    async Task RefreshAsync()
    {
        loading = true;
        UpdateBattery();
        UpdateSaverTile();
        _ = UpdateWifiSubtitleAsync();
        WifiList.ResetPassword();
        AudioPanel.Visibility = Visibility.Collapsed;
        AudioChevron.Text = "\uE76C";
        _ = Task.Run(AudioMixer.Devices).ContinueWith(t => UpdateAudioDevice(t.Result), TaskScheduler.FromCurrentSynchronizationContext());
        var vol = Audio.Get();
        if (vol is double v) VolumeSlider.Value = v;
        var br = await Task.Run(Brightness.Get);
        if (br is int b) BrightnessSlider.Value = b;
        loading = false;
        WifiToggle.IsChecked = wifiRadio?.State == RadioState.On;
        BtToggle.IsChecked = btRadio?.State == RadioState.On;
        BtSub.Text = btRadio == null ? "Yok" : btRadio.State == RadioState.On ? "Açık" : "Kapalı";
        if (expandWifi) await ShowNetworksAsync();
        else { WifiPanel.Visibility = Visibility.Collapsed; WifiChevron.Text = "\uE76C"; }
    }

    // ---------------------------------------------------------------- Pil
    void UpdateBattery()
    {
        if (!GetSystemPowerStatus(out var st) || st.BatteryLifePercent > 100)
        {
            BatteryBig.Text = "—";
            BatteryState.Text = "Pil yok";
            return;
        }
        BatteryBig.Text = string.Format(CultureInfo.CurrentCulture, "{0:P0}", st.BatteryLifePercent / 100.0);
        bool plugged = st.ACLineStatus == 1, charging = (st.BatteryFlag & 8) != 0;
        BatteryState.Text = plugged ? (charging ? "Şarj oluyor" : "Prize takılı")
                          : st.BatteryLifeTime > 0 ? $"{TimeSpan.FromSeconds(st.BatteryLifeTime):h' sa 'mm' dk'} kaldı" : "Pilde";
        SaverState.Text = App.EnergySaver ? "Enerji tasarrufu açık" : "";
    }

    void Battery_Click(object sender, RoutedEventArgs e) => MenuBarWindow.Instance?.OpenBattery();

    async void Saver_Click(object sender, RoutedEventArgs e)
    {
        bool on = SaverToggle.IsChecked == true;
        SaverSub.Text = on ? "Açılıyor…" : "Kapatılıyor…";
        bool ok = await Task.Run(() => PowerControl.SetEnergySaver(on));
        App.RefreshEnergySaver();
        UpdateSaverTile();
        // Windows izin vermediyse kendi anahtarını göster (prizdeyken açılmaması normal)
        GetSystemPowerStatus(out var st);
        if (!ok && on && st.ACLineStatus != 1) { SaverSub.Text = "Windows ayarından açın"; PowerControl.OpenEnergySaverSettings(); }
    }

    void UpdateSaverTile()
    {
        SaverToggle.IsChecked = App.EnergySaver;
        SaverSub.Text = App.EnergySaver ? "Açık" : "Kapalı";
        var m = PowerControl.CurrentMode;
        ModeText.Text = m == PowerControl.Mode.Efficiency ? "Verimli" : m == PowerControl.Mode.Performance ? "Performans" : "Dengeli";
    }

    void Mode_Click(object sender, RoutedEventArgs e)
    {
        // Verimli → Dengeli → Performans → Verimli
        var next = PowerControl.CurrentMode switch
        {
            PowerControl.Mode.Efficiency => PowerControl.Mode.Balanced,
            PowerControl.Mode.Balanced => PowerControl.Mode.Performance,
            _ => PowerControl.Mode.Efficiency,
        };
        PowerControl.SetMode(next);
        UpdateSaverTile();
    }

    // ---------------------------------------------------------------- Wi-Fi
    async Task UpdateWifiSubtitleAsync()
    {
        string text = await Task.Run(() =>
        {
            try
            {
                var p = NetworkInformation.GetInternetConnectionProfile();
                return p is { IsWlanConnectionProfile: true } ? p.WlanConnectionProfileDetails.GetConnectedSsid()
                     : p != null ? "Ethernet" : "Bağlı değil";
            }
            catch { return ""; }
        });
        WifiSub.Text = Showcase.Active ? Showcase.WifiName : text;
    }

    void UpdateWifiSubtitle()
    {
        if (Showcase.Active) { WifiSub.Text = Showcase.WifiName; return; }
        try
        {
            var p = NetworkInformation.GetInternetConnectionProfile();
            if (p is { IsWlanConnectionProfile: true })
                WifiSub.Text = p.WlanConnectionProfileDetails.GetConnectedSsid();
            else if (p != null)
                WifiSub.Text = "Ethernet";
            else
                WifiSub.Text = "Bağlı değil";
        }
        catch { WifiSub.Text = ""; }
    }

    async void WifiToggle_Click(object sender, RoutedEventArgs e)
    {
        if (wifiRadio == null) return;
        bool on = WifiToggle.IsChecked == true;
        await wifiRadio.SetStateAsync(on ? RadioState.On : RadioState.Off);
        WifiSub.Text = on ? "Bağlanıyor…" : "Kapalı";
        if (!on) Smooth.Collapse(WifiPanel);
        else { await Task.Delay(2500); UpdateWifiSubtitle(); }
    }

    async void WifiExpand_Click(object sender, RoutedEventArgs e)
    {
        if (WifiPanel.Visibility == Visibility.Visible)
        {
            Smooth.Collapse(WifiPanel);
            WifiChevron.Text = "";
            return;
        }
        await ShowNetworksAsync();
    }

    async Task ShowNetworksAsync()
    {
        Smooth.Expand(WifiPanel);
        WifiChevron.Text = "\uE70D";
        await WifiList.ScanAsync();
    }

    /// <summary>Geliştirme: ilk ağın durum animasyonunu tetikler.</summary>
    internal void DebugState(string st) => WifiList.DebugState(st);
    internal void DebugExpandWifi() => _ = ShowNetworksAsync();

    // ---------------------------------------------------------------- Bluetooth
    async void BtToggle_Click(object sender, RoutedEventArgs e)
    {
        if (btRadio == null) return;
        bool on = BtToggle.IsChecked == true;
        await btRadio.SetStateAsync(on ? RadioState.On : RadioState.Off);
        BtSub.Text = on ? "Açık" : "Kapalı";
    }

    void BtSettings_Click(object sender, RoutedEventArgs e) => Open("ms-settings:bluetooth");

    // ---------------------------------------------------------------- Kaydırıcılar
    void Brightness_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (loading) return;
        brightnessDebounce.Stop();
        brightnessDebounce.Start();
    }

    void Volume_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (loading) return;
        Audio.Set(e.NewValue);
    }

    void AllSettings_Click(object sender, RoutedEventArgs e) => Open("ms-settings:");

    void Open(string uri)
    {
        try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); } catch { }
        Close();
    }
}
