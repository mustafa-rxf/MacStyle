using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Windows.Devices.WiFi;
using Windows.Networking.Connectivity;
using Windows.Security.Credentials;

namespace MacStyle;

/// <summary>
/// Wi-Fi ağ listesi: tarama, bağlanma (şifre, onay/yanlış şifre animasyonları), "diğer ağlar".
/// Hem Denetim Merkezi'nde hem ayrı Wi-Fi menüsünde kullanılır. Tarama sadece istenince yapılır.
/// </summary>
public partial class WifiList : UserControl
{
    WiFiAdapter? adapter;
    NetItem? pendingNetwork;

    /// <summary>Liste uzayıp kısalırken yüksekliği yumuşakça değişen öğe (varsayılan: listenin kendisi).</summary>
    public FrameworkElement? ResizeTarget { get; set; }
    /// <summary>Bir ağa bağlanıldı.</summary>
    public event Action? Connected;

    public WifiList() => InitializeComponent();

    /// <summary>Önce önbellekteki ağları gösterir, sonra tarar.</summary>
    public async Task ScanAsync()
    {
        if (Showcase.Active) { ShowDemo(); return; }
        ScanState.Text = "Taranıyor…";
        WifiHint.Visibility = Visibility.Collapsed;
        try
        {
            if (adapter == null)
            {
                if (await WiFiAdapter.RequestAccessAsync() != WiFiAccessStatus.Allowed)
                {
                    ShowHint("Wi-Fi erişimine izin verilmedi.");
                    return;
                }
                adapter = (await WiFiAdapter.FindAllAdaptersAsync()).FirstOrDefault();
                if (adapter == null) { ShowHint("Wi-Fi kartı bulunamadı."); return; }
            }

            // Önce önbellekteki sonucu hemen göster, sonra tara.
            FillNetworks();
            await adapter.ScanAsync();
            FillNetworks();
            ScanState.Text = "";

            if (Networks.Items.Count == 0)
                ShowHint("Ağ adlarını görmek için Windows'ta konum izni gerekebilir: Ayarlar › Gizlilik › Konum › \"Masaüstü uygulamalarının konuma erişmesine izin ver\".");
        }
        catch (Exception ex)
        {
            App.Log(ex);
            ShowHint("Ağlar taranamadı.");
        }
    }

    void FillNetworks()
    {
        if (adapter == null) return;
        string? current = null;
        try
        {
            var p = NetworkInformation.GetInternetConnectionProfile();
            if (p is { IsWlanConnectionProfile: true }) current = p.WlanConnectionProfileDetails.GetConnectedSsid();
        }
        catch { }

        var list = adapter.NetworkReport.AvailableNetworks
            .Where(n => !string.IsNullOrWhiteSpace(n.Ssid))
            .GroupBy(n => n.Ssid)
            .Select(g => g.OrderByDescending(n => n.SignalBars).First())
            .Select(n => new NetItem
            {
                Ssid = n.Ssid,
                Bars = n.SignalBars,
                Secure = n.SecuritySettings.NetworkAuthenticationType is not (NetworkAuthenticationType.Open80211 or NetworkAuthenticationType.None),
                Connected = n.Ssid == current,
                Network = n,
            })
            .OrderByDescending(n => n.Connected).ThenByDescending(n => n.Bars).ThenBy(n => n.Ssid)
            .ToList();
        allNetworks = list;
        Smooth.Resize(ResizeTarget ?? this, ShowNetworkList);
    }

    const int NetworksShown = 4;
    List<NetItem> allNetworks = new();
    bool showAllNetworks;

    void ShowNetworkList()
    {
        Networks.ItemsSource = showAllNetworks ? allNetworks.Take(15).ToList() : allNetworks.Take(NetworksShown).ToList();
        int more = Math.Min(allNetworks.Count, 15) - NetworksShown;
        MoreNetworks.Visibility = more > 0 ? Visibility.Visible : Visibility.Collapsed;
        MoreText.Text = showAllNetworks ? "Daha Az Göster" : $"Diğer Ağlar ({more})";
        MoreChevron.Text = showAllNetworks ? "" : "";
    }

    void MoreNetworks_Click(object sender, RoutedEventArgs e)
    {
        showAllNetworks = !showAllNetworks;
        Smooth.Resize(ResizeTarget ?? this, ShowNetworkList, 320);
    }

    /// <summary>README görselleri için örnek ağlar (gerçek ağ adları görünmesin).</summary>
    void ShowDemo()
    {
        ScanState.Text = "";
        WifiHint.Visibility = Visibility.Collapsed;
        allNetworks = new()
        {
            new NetItem { Ssid = Showcase.WifiName, Bars = 4, Secure = true, Connected = true },
            new NetItem { Ssid = "Studio 5G", Bars = 4, Secure = true },
            new NetItem { Ssid = "Café Guest", Bars = 3, Secure = false },
            new NetItem { Ssid = "Library", Bars = 2, Secure = true },
            new NetItem { Ssid = "Office", Bars = 2, Secure = true },
            new NetItem { Ssid = "Neighbor 2.4G", Bars = 1, Secure = true },
        };
        ShowNetworkList();
    }

    void ShowHint(string text)
    {
        ScanState.Text = "";
        WifiHint.Text = text;
        WifiHint.Visibility = Visibility.Visible;
    }

    async void Network_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not NetItem item || item.Connected || adapter == null || item.Network == null) return;
        PasswordRow.Visibility = Visibility.Collapsed;
        ScanState.Text = "Bağlanıyor…";
        item.State = "Connecting";
        try
        {
            // Kayıtlı ağsa şifresiz bağlanır.
            var r = await adapter.ConnectAsync(item.Network, WiFiReconnectionKind.Automatic);
            if (r.ConnectionStatus == WiFiConnectionStatus.Success) { item.State = "Done"; await AfterConnect(); return; }
            item.State = "";
            if (item.Secure)
            {
                pendingNetwork = item;
                PasswordLabel.Text = $"\"{item.Ssid}\" için şifre:";
                Password.Password = "";
                PasswordRow.Visibility = Visibility.Visible;
                ScanState.Text = "";
                Password.Focus();
                return;
            }
            item.State = "Failed";
            ScanState.Text = "Bağlanamadı";
        }
        catch (Exception ex) { App.Log(ex); item.State = "Failed"; ScanState.Text = "Bağlanamadı"; }
    }

    void Password_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Connect_Click(sender, e);
    }

    async void Connect_Click(object sender, RoutedEventArgs e)
    {
        if (pendingNetwork == null || adapter == null) return;
        var item = pendingNetwork;
        ScanState.Text = "Bağlanıyor…";
        item.State = "Connecting";
        ConnectButton.IsEnabled = false;
        try
        {
            var cred = new PasswordCredential { Password = Password.Password };
            var r = await adapter.ConnectAsync(item.Network, WiFiReconnectionKind.Automatic, cred);
            if (r.ConnectionStatus == WiFiConnectionStatus.Success)
            {
                item.State = "Done";
                PasswordRow.Visibility = Visibility.Collapsed;
                pendingNetwork = null;
                await AfterConnect();
            }
            else
            {
                item.State = "";
                ScanState.Text = r.ConnectionStatus == WiFiConnectionStatus.InvalidCredential ? "Şifre yanlış" : "Bağlanamadı";
                Shake(PasswordBox);
                Password.SelectAll();
                Password.Focus();
            }
        }
        catch (Exception ex) { App.Log(ex); item.State = "Failed"; ScanState.Text = "Bağlanamadı"; }
        finally { ConnectButton.IsEnabled = true; }
    }

    /// <summary>macOS'taki "yanlış şifre" sallanması.</summary>
    static void Shake(FrameworkElement el)
    {
        var t = new System.Windows.Media.TranslateTransform();
        el.RenderTransform = t;
        var a = new System.Windows.Media.Animation.DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(420) };
        double[] xs = { -10, 9, -7, 5, -3, 1, 0 };
        for (int i = 0; i < xs.Length; i++)
            a.KeyFrames.Add(new System.Windows.Media.Animation.EasingDoubleKeyFrame(xs[i],
                System.Windows.Media.Animation.KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(60 * (i + 1)))));
        t.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, a);
    }

    /// <summary>Geliştirme: ilk ağın durum animasyonunu tetikler.</summary>
    internal void DebugState(string st) { if (allNetworks.Count > 0) allNetworks[0].State = st; }

    public void ResetPassword() { PasswordRow.Visibility = Visibility.Collapsed; pendingNetwork = null; }

    async Task AfterConnect()
    {
        ScanState.Text = "Bağlandı";
        await Task.Delay(1500); // onay animasyonu görünsün
        Connected?.Invoke();
        FillNetworks();
        ScanState.Text = "";
    }

    void NetSettings_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:network-wifi") { UseShellExecute = true }); } catch { }
        Window.GetWindow(this)?.Close();
    }

}
