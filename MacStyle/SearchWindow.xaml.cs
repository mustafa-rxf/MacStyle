using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace MacStyle;

/// <summary>Spotlight benzeri arama (Alt+Boşluk veya menü çubuğundaki büyüteç).</summary>
public partial class SearchWindow : Window
{
    public SearchWindow()
    {
        InitializeComponent();
        // İki ayrı cam: hap biçimli çubuk + altındaki sonuç kartı. Aradaki boşluk tamamen şeffaf.
        PopupPanel.Attach(this, Root, PopupPanel.Anchor.ScreenCenterTop, new[] { Bar, Card });

        PopupPanel.OnOpen(this, async () =>
        {
            if (Query.Text.Length > 0) Query.Text = "";
            Query.Focus();
            Keyboard.Focus(Query);
            SearchIndex.RefreshInBackground();
            await SearchIndex.EnsureLoaded();
            if (Query.Text.Length > 0) Update(); // dizin yüklenirken yazılanları yeniden ara
        });
    }

    void Query_TextChanged(object sender, TextChangedEventArgs e) => Update();

    void Update()
    {
        Placeholder.Visibility = Query.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var results = SearchIndex.Query(Query.Text);
        Results.ItemsSource = results;
        Card.Visibility = results.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (results.Count > 0) Results.SelectedIndex = 0;

        // Simgeler sadece gösterilen sonuçlar için yüklenir (önbellekli).
        int px = (int)Math.Ceiling(32 * ShellWindow.Scale(this));
        foreach (var r in results.Where(r => r.Kind == SearchKind.App && r.Icon == null))
            r.Icon = IconLoader.ForApp(r.Id ?? r.Launch, null, r.Launch, IntPtr.Zero, px);
    }

    void Query_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        int n = Results.Items.Count;
        switch (e.Key)
        {
            case Key.Down when n > 0:
                Results.SelectedIndex = (Results.SelectedIndex + 1) % n; e.Handled = true; break;
            case Key.Up when n > 0:
                Results.SelectedIndex = (Results.SelectedIndex - 1 + n) % n; e.Handled = true; break;
            case Key.Enter:
                if (Results.SelectedItem is SearchEntry s) Run(s);
                e.Handled = true; break;
        }
    }

    void Results_Click(object sender, MouseButtonEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is SearchEntry s) Run(s);
    }

    void Run(SearchEntry s)
    {
        try
        {
            switch (s.Kind)
            {
                case SearchKind.Calculator:
                    Clipboard.SetText(s.Launch);
                    break;
                case SearchKind.Files:
                    Start("search-ms:query=" + Uri.EscapeDataString(s.Launch));
                    break;
                case SearchKind.Web:
                    Start("https://www.google.com/search?q=" + Uri.EscapeDataString(s.Launch));
                    break;
                default:
                    if (s.Launch.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
                        Process.Start(new ProcessStartInfo("explorer.exe", s.Launch) { UseShellExecute = true });
                    else Start(s.Launch);
                    break;
            }
        }
        catch (Exception ex) { App.Log(ex); }
        PopupPanel.HideNow(this); // Spotlight gibi: Enter'a basınca hemen kaybolur
    }

    static void Start(string target) => Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
}
