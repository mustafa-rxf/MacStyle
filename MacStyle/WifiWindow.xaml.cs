using System.Windows;
using Windows.Devices.Radios;
using Windows.Networking.Connectivity;

namespace MacStyle;

/// <summary>
/// Menü çubuğundaki Wi-Fi simgesinin menüsü (macOS'taki gibi): üstte Wi-Fi anahtarı, altında ağlar.
/// Ağ taraması sadece menü açıkken yapılır.
/// </summary>
public partial class WifiWindow : Window
{
    Radio? radio;
    bool radioLoaded;

    public WifiWindow()
    {
        InitializeComponent();
        PopupPanel.Attach(this, Root);
        List.Connected += UpdateStatus;
        PopupPanel.OnOpen(this, async () =>
        {
            List.ResetPassword();
            UpdateStatus();
            if (!radioLoaded)
            {
                radioLoaded = true;
                try
                {
                    if (await Radio.RequestAccessAsync() == RadioAccessStatus.Allowed)
                        radio = (await Radio.GetRadiosAsync()).FirstOrDefault(r => r.Kind == RadioKind.WiFi);
                }
                catch (Exception ex) { App.Log(ex); }
            }
            bool on = radio == null || radio.State == RadioState.On;
            WifiSwitch.IsChecked = on;
            WifiSwitch.IsEnabled = radio != null;
            List.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (on) await List.ScanAsync();
        });
    }

    void UpdateStatus()
    {
        if (Showcase.Active) { Status.Text = Showcase.WifiName; return; }
        try
        {
            var p = NetworkInformation.GetInternetConnectionProfile();
            Status.Text = p is { IsWlanConnectionProfile: true } ? p.WlanConnectionProfileDetails.GetConnectedSsid()
                        : radio?.State == RadioState.Off ? "Kapalı"
                        : p != null ? "Ethernet ile bağlı" : "Bağlı değil";
        }
        catch { Status.Text = ""; }
    }

    async void WifiSwitch_Click(object sender, RoutedEventArgs e)
    {
        if (radio == null) return;
        bool on = WifiSwitch.IsChecked == true;
        if (on) Smooth.Expand(List); else Smooth.Collapse(List);
        Status.Text = on ? "Açılıyor…" : "Kapalı";
        await radio.SetStateAsync(on ? RadioState.On : RadioState.Off);
        if (on)
        {
            await Task.Delay(1500); // kart ağları görsün
            await List.ScanAsync();
            UpdateStatus();
        }
    }
}
