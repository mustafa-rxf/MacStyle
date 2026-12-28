using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MacStyle;

/// <summary>
/// macOS Dock'taki İndirilenler yığını: Dock'taki simgeye tıklayınca üstünde açılan cam panel, en son indirilen
/// dosyalar ızgara halinde. Dosyaya tıklayınca açılır; sağ tık "Klasörde Göster". Liste sadece açılırken okunur.
/// </summary>
internal sealed class DownloadsWindow : DockStackWindow
{
    /// <summary>Panel en son ne zaman kapandı: Dock simgesine tıklama önce "dışarı tıklama" sayılıp kapatır,
    /// hemen ardından gelen tıklama paneli yeniden açmasın.</summary>
    public static DateTime ClosedAt { get; private set; }
    protected override void JustClosed() => ClosedAt = DateTime.UtcNow;

    [DllImport("shell32.dll")]
    static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);
    static readonly Guid FolderDownloads = new("374DE290-123F-4565-9164-39C4925E467B");

    /// <summary>Kullanıcının İndirilenler klasörü (taşınmışsa yeni yeri).</summary>
    public static string Folder
    {
        get
        {
            if (SHGetKnownFolderPath(FolderDownloads, 0, IntPtr.Zero, out var p) == 0)
                try { return Marshal.PtrToStringUni(p)!; }
                finally { Marshal.FreeCoTaskMem(p); }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        }
    }

    public DownloadsWindow() : base("İndirilenler", "İndirilenler klasörü boş")
    {
        AddButton("Gezgin'de Aç", () => { Launcher.Start(Folder); Close(); });
        Reload(); // ilk açılışta boyu belli olsun (cam doğru yere hesaplansın)
    }

    /// <summary>En son değişen dosyalar (yarım inenler ve gizli dosyalar hariç).</summary>
    static List<FileSystemInfo> Recent()
    {
        try
        {
            var dir = new DirectoryInfo(Folder);
            if (!dir.Exists) return new();
            return dir.EnumerateFileSystemInfos("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System })
                .Where(f => f.Extension is not (".crdownload" or ".part" or ".tmp" or ".partial" or ".opdownload") && f.Name != "desktop.ini")
                .OrderByDescending(f => f.LastWriteTimeUtc > f.CreationTimeUtc ? f.LastWriteTimeUtc : f.CreationTimeUtc)
                .Take(MaxItems).ToList();
        }
        catch (Exception ex) { App.Log(ex); return new(); }
    }

    protected override void Reload() => Fill(Recent(), (f, px, order) =>
    {
        void Open() { Launcher.Start(f.FullName); Close(); }
        var menu = new ContextMenu();
        var openItem = new MenuItem { Header = "Aç" };
        openItem.Click += (_, _) => Open();
        var show = new MenuItem { Header = "Klasörde Göster" };
        show.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{f.FullName}\"") { UseShellExecute = true }); }
            catch (Exception ex) { App.Log(ex); }
            Close();
        };
        menu.Items.Add(openItem);
        menu.Items.Add(show);
        return Tile(f.FullName, f.Name, f.Name, px, order, Open, menu);
    });

    /// <summary>
    /// Dock'taki simge: macOS'taki gibi mavi klasör, önünde kabartma çember içinde aşağı ok
    /// (vektör, her boyutta net; diğer simgeler gibi kenar boşluklu).
    /// </summary>
    public static ImageSource DockIcon()
    {
        var g = new DrawingGroup();
        g.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 100, 100))));
        // Arka kapak (sekmeli)
        var back = Geometry.Parse("M10,26 Q10,19 17,19 H37 Q41,19 43.5,22.5 L46.5,27 H83 Q90,27 90,34 V79 Q90,86 83,86 H17 Q10,86 10,79 Z");
        g.Children.Add(new GeometryDrawing(new LinearGradientBrush(Color.FromRgb(0x4F, 0xAC, 0xF7), Color.FromRgb(0x2A, 0x80, 0xE4), 90), null, back));
        // Ön kapak
        var front = new RectangleGeometry(new Rect(10, 35, 80, 51), 7, 7);
        g.Children.Add(new GeometryDrawing(new LinearGradientBrush(Color.FromRgb(0x86, 0xCD, 0xFF), Color.FromRgb(0x4E, 0xA6, 0xF4), 90),
            new Pen(new SolidColorBrush(Color.FromArgb(0x55, 0x1E, 0x6F, 0xD0)), 0.8), front));
        // Ön kapağın üst kenarında ince parlaklık
        g.Children.Add(new GeometryDrawing(null, new Pen(new SolidColorBrush(Color.FromArgb(0x90, 0xFF, 0xFF, 0xFF)), 1.2),
            new LineGeometry(new Point(16, 36.2), new Point(84, 36.2))));
        // Kabartma: çember içinde aşağı ok
        var ink = new Pen(new SolidColorBrush(Color.FromArgb(0xB0, 0x1C, 0x6C, 0xD6)), 3.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        g.Children.Add(new GeometryDrawing(null, ink, new EllipseGeometry(new Point(50, 61), 14, 14)));
        g.Children.Add(new GeometryDrawing(null, ink, Geometry.Parse("M50,52.5 V68 M43.5,62 L50,68.5 L56.5,62")));
        var img = new DrawingImage(g);
        img.Freeze();
        return img;
    }
}