using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace MacStyle;

/// <summary>Hızlandırma ve temizlik paneli: eski PC modu, Windows ayarları, başlangıç programları, geçici dosyalar, geri al.</summary>
internal sealed class SpeedWindow : Window
{
    readonly StackPanel list = new();
    readonly TextBlock cleanText;

    public SpeedWindow()
    {
        Title = "Hızlandırma";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Width = 460;
        SizeToContent = SizeToContent.Height;
        FontFamily = (FontFamily)Application.Current.Resources["UiFont"];
        FontSize = 13;
        UseLayoutRounding = true;
        SetResourceReference(ForegroundProperty, "PanelFg");

        cleanText = Text("2 günden eski geçici dosyalar", 11.5, "PanelSub");
        var root = new Grid { Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)) };
        root.Children.Add(new ScrollViewer
        {
            Content = list, Margin = new Thickness(14, 14, 8, 14), MaxHeight = SystemParameters.PrimaryScreenHeight * 0.66,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false,
        });
        Content = root;
        PopupPanel.Attach(this, root, PopupPanel.Anchor.ScreenCenterTop);
        PopupPanel.OnOpen(this, Fill);
        Fill();
    }

    void Fill()
    {
        list.Children.Clear();
        list.Children.Add(new TextBlock { Text = "Hızlandırma ve Temizlik", FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new Thickness(4, 0, 0, 10) });

        list.Children.Add(Group(Row("Eski PC modu", "Cam, büyütme ve önizleme kapanır. Dock ve menü çubuğu kalır.", Switch("Eski PC modu", App.Config.LowPower, App.SetLowPower))));

        list.Children.Add(Caption("Windows"));
        list.Children.Add(Group(SpeedTweak.All.Select(t => Row(t.Title, t.Desc,
            Switch(t.Title, t.IsOn, on => { t.Apply(on); SpeedTweak.Sync(); UpdateUndo(); }))).ToArray()));

        var apps = StartupApps.List();
        if (apps.Length > 0)
        {
            list.Children.Add(Caption("Windows'la birlikte açılanlar"));
            list.Children.Add(Group(apps.Select(a => Row(a, null, Switch(a, StartupApps.IsOn(a), on => { StartupApps.Set(a, on); UpdateUndo(); }))).ToArray()));
        }

        list.Children.Add(Caption("Temizlik"));
        if (cleanText.Parent is Panel old) old.Children.Remove(cleanText);
        var scan = Button("Tara", Scan);
        list.Children.Add(Group(Row("Geçici dosyalar", null, scan, cleanText)));

        undoRow = Group(Row("Windows ayarlarını geri al", "Buradan değişen her ayar ilk haline döner. Silinen dosyalar geri gelmez.", Button("Geri al", Undo)));
        undoRow.Margin = new Thickness(0, 12, 0, 0);
        list.Children.Add(undoRow);
        UpdateUndo();
    }

    Border? undoRow;
    void UpdateUndo() { if (undoRow != null) undoRow.Visibility = SpeedReg.BackupCount() > 0 ? Visibility.Visible : Visibility.Collapsed; }

    async void Scan()
    {
        cleanText.Text = "Taranıyor…";
        var r = await Task.Run(() => TempCleaner.Run(TempCleaner.Root, delete: false));
        cleanText.Text = r.Files == 0 ? "Silinecek eski dosya yok" : $"{r.Files} dosya, {Size(r.Bytes)}";
        if (r.Files == 0) return;
        // Onay kutusu odağı alınca panel kapanır; sonuç ayrı bir kutuda gösterilir
        if (!MacAlert.Ask($"{Size(r.Bytes)} geçici dosya silinsin mi?", "2 günden eski dosyalar kalıcı olarak silinir ve geri getirilemez.", "Sil", destructive: true)) return;
        var d = await Task.Run(() => TempCleaner.Run(TempCleaner.Root, delete: true));
        cleanText.Text = $"{Size(d.Bytes)} yer açıldı";
        MacAlert.Info($"{Size(d.Bytes)} yer açıldı", d.Skipped > 0 ? $"{d.Files} dosya silindi. Kullanımda olan {d.Skipped} öğe atlandı." : $"{d.Files} dosya silindi.");
    }

    void Undo()
    {
        if (!MacAlert.Ask("Windows ayarları geri alınsın mı?", "Bu panelden değiştirilen ayarlar ve başlangıç programları ilk haline döner.", "Geri al")) return;
        int failed = SpeedReg.RestoreAll();
        SpeedTweak.Sync();
        MacAlert.Info(failed == 0 ? "Ayarlar eski haline döndü" : $"{failed} ayar geri alınamadı", failed == 0 ? "" : "Yedekleri duruyor, tekrar deneyebilirsin.");
    }

    static string Size(long b) => b >= 1L << 30 ? $"{b / 1073741824.0:0.0} GB" : $"{Math.Max(1, b / 1048576)} MB";

    // ---------------------------------------------------------------- Yapı taşları
    internal static TextBlock Text(string s, double size, string brush)
    {
        var t = new TextBlock { Text = s, FontSize = size, TextWrapping = TextWrapping.Wrap };
        t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return t;
    }

    internal static TextBlock Caption(string s) { var t = Text(s, 11.5, "PanelSub"); t.Margin = new Thickness(6, 12, 0, 5); return t; }

    internal static Border Group(params UIElement[] rows)
    {
        var sp = new StackPanel();
        for (int i = 0; i < rows.Length; i++)
        {
            if (i > 0)
            {
                var line = new Border { Height = 1, Margin = new Thickness(0, 7, 0, 7) };
                line.SetResourceReference(Border.BackgroundProperty, "Line");
                sp.Children.Add(line);
            }
            sp.Children.Add(rows[i]);
        }
        return new Border { Style = (Style)Application.Current.Resources["Tile"], CornerRadius = new CornerRadius(14), Margin = new Thickness(0, 0, 6, 0), Child = sp };
    }

    internal static Grid Row(string title, string? desc, UIElement right, TextBlock? status = null)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
        sp.Children.Add(Text(title, 13, "PanelFg"));
        if (desc != null) sp.Children.Add(Text(desc, 11.5, "PanelSub"));
        if (status != null) sp.Children.Add(status);
        g.Children.Add(sp);
        Grid.SetColumn(right, 1);
        g.Children.Add(right);
        return g;
    }

    internal static ToggleButton Switch(string name, bool on, Action<bool> apply)
    {
        var t = new ToggleButton { Style = (Style)Application.Current.Resources["MacSwitch"], IsChecked = on, VerticalAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(t, name);
        t.Click += (_, _) =>
        {
            bool want = t.IsChecked == true;
            try { apply(want); }
            catch (Exception ex) { App.Log(ex); t.IsChecked = !want; }
        };
        return t;
    }

    internal static Button Button(string text, Action click)
    {
        var label = new TextBlock { Text = text, FontWeight = FontWeights.SemiBold, FontSize = 12.5 };
        var box = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 4, 12, 5), Child = label };
        box.SetResourceReference(Border.BackgroundProperty, "SubtleStrong");
        var b = new Button { Style = (Style)Application.Current.Resources["PlainButton"], Content = box, VerticalAlignment = VerticalAlignment.Center };
        b.Click += (_, _) => { try { click(); } catch (Exception ex) { App.Log(ex); } };
        return b;
    }
}
