using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace MacStyle;

/// <summary>
/// Çöp kutusunun içi, doğrudan Windows'un sürücü başına tuttuğu klasörden okunur: her silinen öğe için "$I…" (eski yeri,
/// boyutu, silinme zamanı) ve "$R…" (kendisi) dosyaları vardır.
/// </summary>
internal static class TrashBin
{
    internal sealed record Entry(string Info, string Data, string Original, long Size, DateTime Deleted)
    {
        public string Name => Path.GetFileName(Original.TrimEnd('\\'));
    }

    /// <summary>Test ve görseller: gerçek çöp kutusu yerine bu klasör.</summary>
    internal static string? TestRoot;

    [DllImport("shell32.dll")] static extern int SHUpdateRecycleBinIcon();

    static IEnumerable<string> Roots()
    {
        if (TestRoot != null) return new[] { TestRoot };
        using var me = System.Security.Principal.WindowsIdentity.GetCurrent();
        string sid = me.User!.Value;
        return DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady).Select(d => Path.Combine(d.Name, "$Recycle.Bin", sid)).Where(Directory.Exists).ToList();
    }

    /// <summary>En son silinenler ve toplam sayı. Sadece gösterilecek kadarının içi okunur.</summary>
    public static (List<Entry> Items, int Count) Recent(int max)
    {
        var all = new List<FileInfo>();
        foreach (var root in Roots())
            try { all.AddRange(new DirectoryInfo(root).EnumerateFiles("$I*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0 })); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        var list = new List<Entry>(); int broken = 0;
        foreach (var f in all.OrderByDescending(f => f.LastWriteTimeUtc))
        {
            if (list.Count == max) break;
            string data = Path.Combine(f.DirectoryName!, "$R" + f.Name[2..]);
            if ((File.Exists(data) || Directory.Exists(data)) && Read(f.FullName, data) is { } e) list.Add(e); else broken++; // yarım kalmış kayıt
        }
        return (list, all.Count - broken);
    }

    internal static Entry? Read(string info, string data)
    {
        try
        {
            var b = File.ReadAllBytes(info);
            if (b.Length < 28) return null;
            long version = BitConverter.ToInt64(b, 0), size = BitConverter.ToInt64(b, 8), time = BitConverter.ToInt64(b, 16);
            string path = version switch
            {
                1 => Encoding.Unicode.GetString(b, 24, Math.Min(520, b.Length - 24)),                                                  // Vista - 8.1
                2 => Encoding.Unicode.GetString(b, 28, (int)Math.Min(Math.Max(0, (long)BitConverter.ToInt32(b, 24)) * 2, b.Length - 28)), // Windows 10+
                _ => "",
            };
            path = path.Split('\0')[0];
            return path.Length < 3 ? null : new Entry(info, data, path, size, DateTime.FromFileTime(time));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    /// <summary>Öğeyi eski yerine koyar. Orada aynı adda bir şey varsa üstüne yazmaz, adına sayı ekler. Yeni yolunu verir.</summary>
    public static string Restore(Entry e)
    {
        bool folder = Directory.Exists(e.Data);
        string dir = Path.GetDirectoryName(e.Original.TrimEnd('\\'))!, target = Path.Combine(dir, e.Name);
        Directory.CreateDirectory(dir);
        string stem = folder ? e.Name : Path.GetFileNameWithoutExtension(e.Name), ext = folder ? "" : Path.GetExtension(e.Name);
        for (int i = 2; File.Exists(target) || Directory.Exists(target); i++) target = Path.Combine(dir, $"{stem} ({i}){ext}");
        if (folder) Directory.Move(e.Data, target); else File.Move(e.Data, target);
        try { File.Delete(e.Info); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { App.Log(ex); }
        if (TestRoot == null) SHUpdateRecycleBinIcon(); // masaüstündeki simge dolu/boş hâline geçsin
        return target;
    }
}

/// <summary>Dock'taki Çöp Kutusu'na tıklayınca açılan panel: en son silinenler, geri yükleme ve boşaltma.</summary>
internal sealed class TrashWindow : DockStackWindow
{
    public static DateTime ClosedAt { get; private set; }

    public TrashWindow() : base("Çöp Kutusu", "Çöp Kutusu boş")
    {
        AddButton("Boşalt", () =>
        {
            Close();
            Dispatcher.BeginInvoke(() => Native.SHEmptyRecycleBin(DockWindow.Instance?.Handle ?? IntPtr.Zero, null, 0)); // Windows onay sorar
        });
        AddButton("Aç", () => { Launcher.Start("shell:RecycleBinFolder"); Close(); });
        Reload();
    }

    protected override void JustClosed() => ClosedAt = DateTime.UtcNow;

    protected override void Reload()
    {
        List<TrashBin.Entry> items; int count;
        try { (items, count) = TrashBin.Recent(MaxItems); }
        catch (Exception ex) { App.Log(ex); items = new(); count = 0; }
        Fill(items, (e, px, order) =>
        {
            var menu = new ContextMenu();
            var back = new MenuItem { Header = "Geri Yükle" };
            back.Click += (_, _) => Restore(e);
            menu.Items.Add(back);
            string tip = $"{e.Name}\n{Path.GetDirectoryName(e.Original.TrimEnd('\\'))}\n{e.Deleted:d MMMM HH:mm} silindi";
            return Tile(e.Data, e.Name, tip, px, order, null, menu);
        });
        SetNote(count > items.Count ? $"{count} öğeden son {items.Count} tanesi" : "");
        SetButton("Boşalt", count > 0);
    }

    async void Restore(TrashBin.Entry e)
    {
        try
        {
            await Task.Run(() => TrashBin.Restore(e));
            Reload();
        }
        catch (Exception ex)
        {
            App.Log(ex);
            MessageBox.Show(this, $"\"{e.Name}\" geri yüklenemedi:\n{ex.Message}", "Çöp Kutusu");
        }
    }
}
