using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MacStyle;

/// <summary>
/// MacStyle'ın kendi çizgi simgeleri (24×24 ızgara, yuvarlak uçlu). Rengini bulunduğu yerin yazı renginden alır,
/// her boyutta net kalır. XAML'de:  &lt;local:IconView Kind="wifi" Width="16" Height="16"/&gt;
/// </summary>
public sealed class IconView : FrameworkElement
{
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(nameof(Kind), typeof(string), typeof(IconView),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(typeof(IconView),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LineProperty = DependencyProperty.Register(nameof(Line), typeof(double), typeof(IconView),
        new FrameworkPropertyMetadata(2.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public string Kind { get => (string)GetValue(KindProperty); set => SetValue(KindProperty, value); }
    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    /// <summary>24'lük ızgarada çizgi kalınlığı.</summary>
    public double Line { get => (double)GetValue(LineProperty); set => SetValue(LineProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        double s = Math.Min(ActualWidth, ActualHeight) / 24;
        if (s <= 0) return;
        dc.PushTransform(new TranslateTransform((ActualWidth - 24 * s) / 2, (ActualHeight - 24 * s) / 2));
        dc.PushTransform(new ScaleTransform(s, s));
        var pen = new Pen(Foreground, Line) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        foreach (var (geo, fill) in Icons.Get(Kind)) dc.DrawGeometry(fill ? Foreground : null, fill ? null : pen, geo);
        dc.Pop(); dc.Pop();
    }
}

internal static class Icons
{
    static string Dot(double x, double y, double r) => FormattableString.Invariant($"f:M{x - r},{y} a{r},{r} 0 1 0 {2 * r},0 a{r},{r} 0 1 0 {-2 * r},0 Z");
    static string Box(char mode, double x, double y, double w, double h, double r) => FormattableString.Invariant(
        $"{mode}:M{x + r},{y} h{w - 2 * r} a{r},{r} 0 0 1 {r},{r} v{h - 2 * r} a{r},{r} 0 0 1 {-r},{r} h{-(w - 2 * r)} a{r},{r} 0 0 1 {-r},{-r} v{-(h - 2 * r)} a{r},{r} 0 0 1 {r},{-r} Z");

    static string Gear()
    {
        var sb = new StringBuilder("s:");
        const int n = 8;
        for (int i = 0; i < n; i++)
            foreach (var (da, r) in new[] { (-0.24, 6.6), (-0.15, 9.2), (0.15, 9.2), (0.24, 6.6) })
            {
                double a = 2 * Math.PI * i / n + da * 1.25 - Math.PI / 2;
                sb.Append(FormattableString.Invariant($"{(sb.Length == 2 ? "M" : "L")}{12 + r * Math.Cos(a):0.##},{12 + r * Math.Sin(a):0.##} "));
            }
        return sb + "Z|s:M12,9.1 a2.9,2.9 0 1 0 0,5.8 a2.9,2.9 0 1 0 0,-5.8 Z";
    }

    static string Sun()
    {
        var sb = new StringBuilder(Dot(12, 12, 4.2));
        for (int i = 0; i < 8; i++)
        {
            double c = Math.Cos(i * Math.PI / 4), s = Math.Sin(i * Math.PI / 4);
            sb.Append(FormattableString.Invariant($"|s:M{12 + 7.4 * c:0.##},{12 + 7.4 * s:0.##} L{12 + 9.4 * c:0.##},{12 + 9.4 * s:0.##}"));
        }
        return sb.ToString();
    }

    const string Speaker = "f:M4,9.3 h3.3 L12.3,5 V19 L7.3,14.7 H4 a1.2,1.2 0 0 1 -1.2,-1.2 v-3 a1.2,1.2 0 0 1 1.2,-1.2 Z";

    // s: çizgi, f: dolgu
    static readonly Dictionary<string, string> data = new()
    {
        ["wifi"] = "s:M2.6,9.4 A13.4,13.4 0 0 1 21.4,9.4|s:M6,13.2 A8.6,8.6 0 0 1 18,13.2|" + Dot(12, 17.9, 2),
        ["ethernet"] = Box('f', 8.6, 2.8, 6.8, 5.6, 1.4) + "|" + Box('f', 2.4, 15.6, 6.8, 5.6, 1.4) + "|" + Box('f', 14.8, 15.6, 6.8, 5.6, 1.4) + "|s:M12,8.4 V12 M5.8,15.6 V13.4 a1.4,1.4 0 0 1 1.4,-1.4 H16.8 a1.4,1.4 0 0 1 1.4,1.4 V15.6",
        ["search"] = "s:M10.4,3.8 a6.6,6.6 0 1 0 0,13.2 a6.6,6.6 0 1 0 0,-13.2 Z|s:M15.4,15.4 L20.6,20.6",
        ["control"] = "s:M6.9,4.6 H17.1 a2.9,2.9 0 0 1 0,5.8 H6.9 a2.9,2.9 0 0 1 0,-5.8 Z|" + Dot(7, 7.5, 1.7) + "|f:M6.9,12.6 H17.1 a3.9,3.9 0 0 1 0,7.8 H6.9 a3.9,3.9 0 0 1 0,-7.8 Z M17.1,14.3 a2.2,2.2 0 1 0 0,4.4 a2.2,2.2 0 1 0 0,-4.4 Z",
        ["speaker"] = Speaker + "|s:M15.6,9 a4.4,4.4 0 0 1 0,6|s:M18.3,6.4 a8,8 0 0 1 0,11.2",
        ["mute"] = Speaker + "|s:M16.2,9.4 L21.4,14.6|s:M21.4,9.4 L16.2,14.6",
        ["eject"] = "f:M11.1,5.3 a1.2,1.2 0 0 1 1.8,0 L19.3,12.6 a1,1 0 0 1 -0.8,1.7 H5.5 a1,1 0 0 1 -0.8,-1.7 Z|" + Box('f', 4.6, 16.4, 14.8, 2.8, 1.4),
        ["video"] = Box('f', 2.4, 6.4, 13, 11.2, 3) + "|f:M16.8,10.7 L20.4,8.2 a0.9,0.9 0 0 1 1.4,0.7 V15.1 a0.9,0.9 0 0 1 -1.4,0.7 L16.8,13.3 Z",
        ["moon"] = "f:M20.4,14.4 A8.7,8.7 0 1 1 9.6,3.6 A7,7 0 0 0 20.4,14.4 Z",
        ["lock"] = "s:M8,11 V8 a4,4 0 0 1 8,0 V11|" + Box('f', 5, 10.6, 14, 10, 2.4),
        ["power"] = "s:M12,3.4 V11.4|s:M7.2,6.6 A8,8 0 1 0 16.8,6.6",
        ["restart"] = "s:M20,12 A8,8 0 1 1 17.6,6.3 L20,8.6|s:M20,4 V8.6 H15.4",
        ["logout"] = "s:M10,4 H7 a2.4,2.4 0 0 0 -2.4,2.4 V17.6 a2.4,2.4 0 0 0 2.4,2.4 H10|s:M10,12 H20|s:M16,7.8 L20.2,12 L16,16.2",
        ["gear"] = Gear(),
        ["image"] = Box('s', 3, 4.6, 18, 14.8, 3.2) + "|" + Dot(8.4, 9.6, 1.8) + "|f:M5,17.6 L9.6,12.8 a0.9,0.9 0 0 1 1.3,0 L12.8,14.8 L15.4,11.8 a0.9,0.9 0 0 1 1.4,0 L19.2,14.8 V16.4 a1.2,1.2 0 0 1 -1.2,1.2 Z",
        ["gauge"] = "s:M5,18 A9,9 0 1 1 19,18|s:M12,14 L15.8,9|" + Dot(12, 14, 2),
        ["desktop"] = Box('s', 3, 4, 18, 12.4, 2.6) + "|s:M12,16.4 V20|s:M8.2,20.2 H15.8",
        ["mission"] = Box('f', 2.8, 4.4, 8.6, 6.2, 1.8) + "|" + Box('f', 13.2, 4.4, 8, 9, 1.8) + "|" + Box('f', 2.8, 12.4, 8.6, 7.2, 1.8) + "|" + Box('f', 13.2, 15.2, 8, 4.4, 1.8),
        ["activity"] = "s:M2.8,12.6 H7 L9.8,5 L14.2,19.2 L17,12.6 H21.2",
        ["battery"] = Box('s', 2.2, 7, 17, 10, 3) + "|" + Box('f', 4.6, 9.4, 9.2, 5.2, 1.4) + "|s:M22,10.8 V13.2",
        ["widgets"] = Box('f', 3.4, 3.4, 7.8, 7.8, 2.2) + "|" + Dot(16.7, 7.3, 3.9) + "|" + Box('f', 3.4, 12.9, 17.2, 7.7, 2.2),
        ["clipboard"] = "s:M9,4.8 H7.4 a2.4,2.4 0 0 0 -2.4,2.4 V18.4 a2.4,2.4 0 0 0 2.4,2.4 H16.6 a2.4,2.4 0 0 0 2.4,-2.4 V7.2 a2.4,2.4 0 0 0 -2.4,-2.4 H15|" + Box('f', 8.4, 2.6, 7.2, 4.6, 1.5) + "|s:M9,12 H15|s:M9,16 H13",
        ["corners"] = "s:M3.6,9 V6.4 a2.8,2.8 0 0 1 2.8,-2.8 H9|s:M15,3.6 H17.6 a2.8,2.8 0 0 1 2.8,2.8 V9|s:M20.4,15 V17.6 a2.8,2.8 0 0 1 -2.8,2.8 H15|s:M9,20.4 H6.4 a2.8,2.8 0 0 1 -2.8,-2.8 V15|" + Dot(12, 12, 2.4),
        ["book"] = "s:M12,6.6 C10,5 7,4.6 3.6,5 V18 C7,17.6 10,18 12,19.6 C14,18 17,17.6 20.4,18 V5 C17,4.6 14,5 12,6.6 V19.6",
        ["game"] = "s:M8,7 H16 a5,5 0 0 1 4.9,4 L21.7,15.4 a2.5,2.5 0 0 1 -4.4,2.1 L15.6,15.4 H8.4 L6.7,17.5 a2.5,2.5 0 0 1 -4.4,-2.1 L3.1,11 A5,5 0 0 1 8,7 Z|s:M8.6,9.6 V12.8|s:M7,11.2 H10.2|" + Dot(16, 11.2, 1.4),
        ["bed"] = "s:M3,6 V18.4|s:M3,15.4 H21 V18.4|s:M21,15.4 V12.8 a3,3 0 0 0 -3,-3 H11.4 V15.4|" + Dot(7.2, 11.4, 2),
        ["clock"] = "s:M12,3.4 a8.6,8.6 0 1 0 0,17.2 a8.6,8.6 0 1 0 0,-17.2 Z|s:M12,7.4 V12 L15.2,14",
        ["calendar"] = Box('s', 3.4, 4.8, 17.2, 15.8, 3.2) + "|s:M3.4,10 H20.6|s:M8,2.8 V6.4|s:M16,2.8 V6.4|" + Dot(8, 14, 1.2) + "|" + Dot(12, 14, 1.2) + "|" + Dot(16, 14, 1.2) + "|" + Dot(8, 17.4, 1.2) + "|" + Dot(12, 17.4, 1.2),
        ["note"] = "s:M14,20.4 H6.4 a2.8,2.8 0 0 1 -2.8,-2.8 V6.4 a2.8,2.8 0 0 1 2.8,-2.8 H17.6 a2.8,2.8 0 0 1 2.8,2.8 V14 Z|s:M20.4,14 H16.4 a2.4,2.4 0 0 0 -2.4,2.4 V20.4|s:M7.6,8.4 H16.4|s:M7.6,12 H12",
        ["music"] = Dot(6.8, 17.4, 3) + "|" + Dot(17, 15.4, 3) + "|s:M8.9,17.4 V6.4 L19.1,4.2 V15.4",
        ["sun"] = Sun(),
        ["chip"] = Box('s', 5.8, 5.8, 12.4, 12.4, 2.4) + "|" + Box('f', 9.2, 9.2, 5.6, 5.6, 1.2) + "|s:M9,2.8 V5.4 M15,2.8 V5.4 M9,18.6 V21.2 M15,18.6 V21.2 M2.8,9 H5.4 M2.8,15 H5.4 M18.6,9 H21.2 M18.6,15 H21.2",
        ["laptop"] = Box('s', 4.6, 4.6, 14.8, 11, 2.4) + "|s:M2.4,19.2 H21.6",
        ["timer"] = "s:M12,6 a7.4,7.4 0 1 0 0,14.8 a7.4,7.4 0 1 0 0,-14.8 Z|s:M9.6,2.8 H14.4|s:M12,9.6 V13.4",
        ["download"] = "s:M12,3.6 V14.4|s:M7.2,10 L12,14.8 L16.8,10|s:M4.8,19.8 H19.2",
        ["bolt"] = "f:M13.4,2.4 L4.8,13.4 H11 L9.6,21.6 L19.2,9.9 H12.4 Z",
        ["bell"] = "f:M12,2.8 a6.2,6.2 0 0 1 6.2,6.2 V13 L20.2,16.2 a0.9,0.9 0 0 1 -0.8,1.4 H4.6 a0.9,0.9 0 0 1 -0.8,-1.4 L5.8,13 V9 a6.2,6.2 0 0 1 6.2,-6.2 Z|f:M9.6,19 H14.4 a2.4,2.4 0 0 1 -4.8,0 Z",
        ["play"] = "f:M7.6,5.2 a1.2,1.2 0 0 1 1.8,-1 L19.6,11 a1.2,1.2 0 0 1 0,2 L9.4,19.8 a1.2,1.2 0 0 1 -1.8,-1 Z",
        ["pause"] = Box('f', 6.2, 4.4, 4.2, 15.2, 1.4) + "|" + Box('f', 13.6, 4.4, 4.2, 15.2, 1.4),
        ["next"] = "f:M3.4,6.4 a1,1 0 0 1 1.6,-0.8 L12,11.2 V6.4 a1,1 0 0 1 1.6,-0.8 L20.6,11.2 a1,1 0 0 1 0,1.6 L13.6,18.4 a1,1 0 0 1 -1.6,-0.8 V12.8 L5,18.4 a1,1 0 0 1 -1.6,-0.8 Z",
        ["prev"] = "f:M20.6,6.4 a1,1 0 0 0 -1.6,-0.8 L12,11.2 V6.4 a1,1 0 0 0 -1.6,-0.8 L3.4,11.2 a1,1 0 0 0 0,1.6 L10.4,18.4 a1,1 0 0 0 1.6,-0.8 V12.8 L19,18.4 a1,1 0 0 0 1.6,-0.8 Z",
        ["eye"] = "s:M2.4,12 C5,7.4 8.4,5.4 12,5.4 C15.6,5.4 19,7.4 21.6,12 C19,16.6 15.6,18.6 12,18.6 C8.4,18.6 5,16.6 2.4,12 Z|" + Dot(12, 12, 2.9),
    };

    static readonly Dictionary<string, (Geometry, bool)[]> cache = new();

    public static bool Has(string kind) => data.ContainsKey(kind);
    public static IEnumerable<string> All => data.Keys;

    internal static (Geometry Geo, bool Fill)[] Get(string kind)
    {
        if (cache.TryGetValue(kind, out var c)) return c;
        if (!data.TryGetValue(kind, out var d)) return Array.Empty<(Geometry, bool)>();
        return cache[kind] = d.Split('|').Select(p =>
        {
            var g = Geometry.Parse(p[2..]); // tek-çift dolgu: iç içe şekiller delik olur
            g.Freeze();
            return (g, p[0] == 'f');
        }).ToArray();
    }

    /// <summary>
    /// Bir programın renkli bildirim simgesini macOS'taki gibi tek renk (beyaz) yapar. Dolu, kare biçimli simgelerde
    /// zemin soluklaşır, içindeki şekil belirgin kalır.
    /// </summary>
    public static ImageSource Mono(ImageSource source)
    {
        if (source is not BitmapSource bmp) return source;
        var b = new FormatConvertedBitmap(bmp, PixelFormats.Bgra32, null, 0);
        int w = b.PixelWidth, h = b.PixelHeight;
        var px = new byte[w * h * 4];
        b.CopyPixels(px, w * 4, 0);
        var lum = new double[w * h];
        double min = 1, max = 0; int solid = 0;
        for (int i = 0; i < lum.Length; i++)
        {
            lum[i] = (px[i * 4] * 0.114 + px[i * 4 + 1] * 0.587 + px[i * 4 + 2] * 0.299) / 255;
            if (px[i * 4 + 3] < 128) continue;
            solid++; min = Math.Min(min, lum[i]); max = Math.Max(max, lum[i]);
        }
        if (solid == 0) return source;
        var sorted = Enumerable.Range(0, lum.Length).Where(i => px[i * 4 + 3] >= 128).Select(i => lum[i]).OrderBy(v => v).ToArray();
        double median = sorted[sorted.Length / 2], range = max - min;
        bool plate = solid > 0.55 * w * h && range > 0.25;
        double far = Math.Max(0.05, Math.Max(max - median, median - min));
        for (int i = 0; i < lum.Length; i++)
        {
            double k = range < 0.12 ? 1 : plate ? 0.34 + 0.66 * Math.Min(1, Math.Abs(lum[i] - median) / far * 1.3) : 0.5 + 0.5 * (lum[i] - min) / range;
            px[i * 4] = px[i * 4 + 1] = px[i * 4 + 2] = 255;
            px[i * 4 + 3] = (byte)(px[i * 4 + 3] * Math.Clamp(k, 0, 1));
        }
        var o = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
        o.Freeze();
        return o;
    }

    /// <summary>Windows'un kendi simgelerinin (ses, güvenle kaldır, toplantı) yerine bizim çizimimiz; değilse null.</summary>
    public static string? ForSystemTray(string tip)
    {
        bool Has(params string[] words) => words.Any(w => CultureInfo.GetCultureInfo("tr-TR").CompareInfo.IndexOf(tip, w, CompareOptions.IgnoreCase) >= 0 || tip.Contains(w, StringComparison.OrdinalIgnoreCase));
        if (Has("Güvenle", "Safely Remove")) return "eject";
        if (Has("Toplantı", "Meet Now")) return "video";
        if (Has("Hoparlör", "Kulaklık", "Speaker", "Headphone", "ses aygıtı", "ses çıkış", "audio", "Ses Düzeyi"))
            return Has("Sessiz", "Mute", "yok", "No audio", "yüklü değil", "takılı değil", ": %0", ": 0%") ? "mute" : "speaker";
        return null;
    }
}
