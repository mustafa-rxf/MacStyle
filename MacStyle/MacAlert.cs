using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace MacStyle;

/// <summary>
/// macOS uyarı kutusu (Windows MessageBox yerine): ekranın ortasında Liquid Glass kart, üstte uygulama simgesi,
/// kalın başlık, açıklama ve yan yana yuvarlak düğmeler (ana düğme mavi; tehlikeli işlemde kırmızı).
/// Enter ana düğme, Esc vazgeç. Açılırken hafifçe büyüyerek belirir.
/// </summary>
internal sealed class MacAlert : Window
{
    [DllImport("dwmapi.dll")] static extern int DwmFlush();

    readonly Border surface;
    readonly Grid root = new();
    readonly ScaleTransform zoom = new(0.92, 0.92);
    bool result;

    /// <summary>Bilgi kutusu (tek "Tamam").</summary>
    public static void Info(string title, string message = "") => Ask(title, message, "Tamam", null);

    /// <summary>Onay kutusu. Ana düğmeye basılırsa true.</summary>
    public static bool Ask(string title, string message, string primary, string? cancel = "Vazgeç", bool destructive = false)
    {
        try
        {
            var w = new MacAlert(title, message, primary, cancel, destructive);
            w.ShowDialog();
            return w.result;
        }
        catch (Exception ex)
        {
            App.Log(ex);
            return MessageBox.Show(message.Length > 0 ? $"{title}\n\n{message}" : title, "MacStyle",
                cancel == null ? MessageBoxButton.OK : MessageBoxButton.OKCancel) == MessageBoxResult.OK;
        }
    }

    MacAlert(string title, string message, string primary, string? cancel, bool destructive)
    {
        Title = "MacStyle";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        Width = 280;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = (FontFamily)Application.Current.Resources["UiFont"];
        Foreground = (Brush)Application.Current.Resources["MenuFg"];
        UseLayoutRounding = true;

        surface = new Border
        {
            CornerRadius = new CornerRadius(20), BorderThickness = new Thickness(0.5),
            BorderBrush = (Brush)Application.Current.Resources["MenuBorder"],
            Background = (Brush)Application.Current.Resources["MenuBg"],
        };
        var tint = new Border { CornerRadius = new CornerRadius(20), Background = (Brush)Application.Current.Resources["MenuTint"], Padding = new Thickness(20, 20, 20, 16) };
        surface.Child = tint;

        var stack = new StackPanel();
        var icon = new Image { Width = 56, Height = 56, Margin = new Thickness(0, 0, 0, 12), HorizontalAlignment = HorizontalAlignment.Center };
        try { icon.Source = IconLoader.ForPath(Environment.ProcessPath ?? "", 112); } catch { }
        RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
        stack.Children.Add(icon);
        stack.Children.Add(new TextBlock
        {
            Text = title, FontSize = 13.5, FontWeight = FontWeights.Bold, TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, message.Length > 0 ? 6 : 16),
        });
        if (message.Length > 0)
            stack.Children.Add(new TextBlock
            {
                Text = message, FontSize = 11.5, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap,
                Opacity = 0.85, Margin = new Thickness(0, 0, 0, 16),
            });

        var buttons = new Grid();
        buttons.ColumnDefinitions.Add(new ColumnDefinition());
        if (cancel != null)
        {
            buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            buttons.ColumnDefinitions.Add(new ColumnDefinition());
            buttons.Children.Add(MakeButton(cancel, false, false, () => Finish(false)));
        }
        var main = MakeButton(primary, true, destructive, () => Finish(true));
        Grid.SetColumn(main, cancel != null ? 2 : 0);
        buttons.Children.Add(main);
        stack.Children.Add(buttons);
        tint.Child = stack;

        root.Children.Add(surface);
        root.Margin = new Thickness(12); // gölge payı
        root.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 28, ShadowDepth = 8, Opacity = 0.35, Color = Colors.Black };
        root.RenderTransform = zoom;
        root.RenderTransformOrigin = new Point(0.5, 0.5);
        root.Opacity = 0;
        Content = root;
        Width = 280 + 24;

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { Finish(false); e.Handled = true; }
            else if (e.Key == Key.Enter) { Finish(true); e.Handled = true; }
        };
        SourceInitialized += (_, _) => ShellWindow.Prepare(new WindowInteropHelper(this).Handle, rounded: true, noActivate: false);
        ContentRendered += (_, _) => Dispatcher.BeginInvoke(Appear, DispatcherPriority.Render);
    }

    Border MakeButton(string text, bool primary, bool destructive, Action click)
    {
        var accent = destructive ? Color.FromRgb(0xFF, 0x3B, 0x30) : Color.FromRgb(0x00, 0x7A, 0xFF);
        var normal = primary ? new SolidColorBrush(accent) : new SolidColorBrush(Color.FromArgb(0x1F, 0, 0, 0));
        var label = new TextBlock
        {
            Text = text, FontSize = 12.5, FontWeight = primary ? FontWeights.SemiBold : FontWeights.Normal,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Foreground = primary ? Brushes.White : (Brush)Application.Current.Resources["MenuFg"],
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var b = new Border { Height = 28, CornerRadius = new CornerRadius(14), Background = normal, Child = label, Cursor = Cursors.Hand };
        b.MouseEnter += (_, _) => b.Opacity = 0.9;
        b.MouseLeave += (_, _) => b.Opacity = 1;
        b.MouseLeftButtonDown += (_, e) => { b.Opacity = 0.7; e.Handled = true; };
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
        return b;
    }

    void Finish(bool ok)
    {
        result = ok;
        var d = TimeSpan.FromMilliseconds(130);
        var fade = new DoubleAnimation(0, d);
        fade.Completed += (_, _) => Close();
        root.BeginAnimation(OpacityProperty, fade);
        zoom.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.96, d));
        zoom.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.96, d));
    }

    /// <summary>Cam: pencere bir anlığına görünmez yapılıp arkası kopyalanır (MenuGlass ile aynı yol), sonra belirir.</summary>
    void Appear()
    {
        try
        {
            if (App.UseTranslucency)
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                var tl = surface.PointToScreen(new Point(0, 0));
                var br = surface.PointToScreen(new Point(surface.ActualWidth, surface.ActualHeight));
                int on = 1, off = 0;
                Native.DwmSetWindowAttribute(hwnd, 13 /*DWMWA_CLOAK*/, ref on, 4);
                DwmFlush();
                Backdrop? bd;
                try { bd = Backdrop.Capture((int)tl.X - 30, (int)tl.Y - 30, (int)(br.X - tl.X) + 60, (int)(br.Y - tl.Y) + 60, Backdrop.Tone.Auto, 3); }
                finally { Native.DwmSetWindowAttribute(hwnd, 13, ref off, 4); }
                if (bd != null)
                {
                    surface.Background = bd.BrushFor(surface);
                    var shown = DateTime.UtcNow;
                    var live = LiveGlass.Start(new[] { surface }, () => bd, n => bd = n,
                        () => (DateTime.UtcNow - shown).TotalMilliseconds > 300, Backdrop.Tone.Auto, 3);
                    Closed += (_, _) => live?.Stop();
                }
            }
            Native.ForceForeground(new WindowInteropHelper(this).Handle);
        }
        catch (Exception ex) { App.Log(ex); }
        var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.35 };
        var d = TimeSpan.FromMilliseconds(260);
        root.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
        zoom.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.92, 1, d) { EasingFunction = ease });
        zoom.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.92, 1, d) { EasingFunction = ease });
    }
}
