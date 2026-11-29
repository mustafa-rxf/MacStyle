using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace MacStyle;

/// <summary>
/// Windows görev çubuğuna sabitlenmiş uygulamalar. Explorer sırayı ve öğeleri
/// HKCU\...\Explorer\Taskband "Favorites" değerinde (kabuk öğe listesi) tutar:
///  • klasik uygulamalar: "User Pinned\TaskBar" klasöründeki .lnk dosyaları
///  • Mağaza uygulamaları: AppUserModelID (ör. Microsoft.WindowsStore_8wekyb3d8bbwe!App)
///  • Edge'e sabitlenmiş siteler: "...MicrosoftEdge.Stable_...!App:MSEdge._pin_&lt;base64 adres&gt;"
/// Değer değişince (kullanıcı yeni bir şey sabitleyince) Windows bize olay gönderir; yoklama yok.
/// </summary>
internal static class TaskbarPins
{
    const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Taskband";
    static string PinFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");

    /// <summary>Sabitlenmiş öğe; Key sabit bir kimliktir (daha önce Dock'a eklendi mi diye bakmak için).</summary>
    public sealed record Pin(string Key, PinnedApp App);

    public static List<Pin> Read()
    {
        var list = new List<Pin>();
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(Pin? p) { if (p != null && keys.Add(p.Key)) list.Add(p); }

        byte[]? blob = null;
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(KeyPath);
            blob = k?.GetValue("Favorites") as byte[];
        }
        catch (Exception ex) { App.Log(ex); }

        var lnks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (blob != null)
            foreach (var (lnk, aumid, name) in Parse(blob))
            {
                if (lnk != null) lnks.Add(lnk);
                Add(ToPin(lnk, aumid, name));
            }

        // Kayıtta okunamayan ama klasörde duran kısayollar (sıra bilinmiyor: sona)
        try
        {
            if (Directory.Exists(PinFolder))
                foreach (var f in Directory.EnumerateFiles(PinFolder, "*.lnk"))
                    if (!lnks.Contains(Path.GetFileName(f))) Add(ToPin(Path.GetFileName(f), null, null));
        }
        catch (Exception ex) { App.Log(ex); }
        return list;
    }

    // ---------------------------------------------------------------- Kayıt değerini çözme
    static readonly byte[] AumidMarker = { 0x1D, 0x00, 0xEF, 0xBE, 0x02, 0x00 };        // 0xBEEF001D uzantı bloğu
    static readonly byte[] LnkSuffix = Encoding.Unicode.GetBytes(".lnk\0");
    // System.ItemNameDisplay özelliğinin FMTID'si {B725F130-47EF-101A-A5F1-02608C9EEBAC}
    static readonly byte[] NameFmtid = new Guid("B725F130-47EF-101A-A5F1-02608C9EEBAC").ToByteArray();

    /// <summary>Öğeleri sırayla döndürür: her öğe için .lnk adı ve/veya AUMID ve görünen ad.</summary>
    static IEnumerable<(string? Lnk, string? Aumid, string? Name)> Parse(byte[] b)
    {
        string? lnk = null, name = null;
        var aumids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < b.Length - 8; i++)
        {
            if (Match(b, i, LnkSuffix))
            {
                if (lnk != null) { yield return (lnk, null, null); name = null; }
                lnk = ReadBackwards(b, i + LnkSuffix.Length - 2);
                i += LnkSuffix.Length - 1;
            }
            else if (Match(b, i, NameFmtid))
            {
                // FMTID, boyut(4), özellik no(4), ayrılmış(1), tür(4) = VT_LPWSTR(0x1F), uzunluk(4), metin
                int p = i + 16;
                if (p + 17 < b.Length && BitConverter.ToInt32(b, p + 4) == 10 && BitConverter.ToInt32(b, p + 9) == 0x1F)
                    name = ReadString(b, p + 17);
            }
            else if (Match(b, i, AumidMarker))
            {
                string? aumid = ReadString(b, i + AumidMarker.Length);
                i += AumidMarker.Length;
                if (string.IsNullOrEmpty(aumid)) continue;
                // Aynı öğede birden çok kez geçebilir (ör. Outlook): ilkini al
                if (lnk == null && !aumids.Add(aumid)) continue;
                aumids.Add(aumid);
                yield return (lnk, aumid, name);
                lnk = null; name = null;
            }
        }
        if (lnk != null) yield return (lnk, null, null);
    }

    static bool Match(byte[] b, int i, byte[] pat)
    {
        if (i + pat.Length > b.Length) return false;
        for (int j = 0; j < pat.Length; j++) if (b[i + j] != pat[j]) return false;
        return true;
    }

    static string? ReadString(byte[] b, int start)
    {
        int end = start;
        while (end + 1 < b.Length && (b[end] != 0 || b[end + 1] != 0)) end += 2;
        if (end + 1 >= b.Length || end == start || end - start > 2048) return null;
        return Encoding.Unicode.GetString(b, start, end - start);
    }

    /// <summary>".lnk" ile biten UTF-16 dosya adının başını geriye doğru yürüyerek bulur.</summary>
    static string? ReadBackwards(byte[] b, int endExclusive)
    {
        int start = endExclusive;
        while (start - 2 >= 0)
        {
            char c = (char)(b[start - 2] | b[start - 1] << 8);
            if (char.IsControl(c) || char.IsSurrogate(c) || c == '\\' || endExclusive - start > 520) break;
            start -= 2;
        }
        string s = Encoding.Unicode.GetString(b, start, endExclusive - start);
        return s.Length > 4 ? s : null;
    }

    // ---------------------------------------------------------------- Dock öğesine çevirme
    static Pin? ToPin(string? lnkName, string? aumid, string? name)
    {
        if (lnkName != null)
        {
            string path = Path.Combine(PinFolder, lnkName);
            if (File.Exists(path))
            {
                string? exe = Native.ResolveShortcut(path);
                if (exe == null || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(exe)) exe = null;
                // "Dosya Gezgini" kısayolu bir kabuk klasörünü gösterir; Dock'taki explorer.exe ile aynı uygulama
                if (exe == null && string.Equals(aumid, "Microsoft.Windows.Explorer", StringComparison.OrdinalIgnoreCase))
                    exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                string id = exe ?? path;
                return new Pin(id, new PinnedApp { Name = Path.GetFileNameWithoutExtension(lnkName), Launch = path, Id = id });
            }
        }
        if (aumid == null) return null;

        // Edge'e sabitlenmiş site: ...!App:MSEdge._pin_<base64 adres>
        int pin = aumid.IndexOf("_pin_", StringComparison.Ordinal);
        if (pin > 0 && aumid.IndexOf("!App:", StringComparison.Ordinal) is var app and > 0)
        {
            string? url = DecodeBase64(aumid[(pin + 5)..]);
            if (url == null || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http")) return null;
            string pinId = aumid[(app + 5)..];
            string family = aumid[..aumid.IndexOf('!')];
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages", family, "LocalState", "Pins", pinId);
            string? icon = new[] { "largefavicon.png", "rawicon.png" }.Select(f => Path.Combine(dir, f)).FirstOrDefault(File.Exists);
            return new Pin("aumid:" + aumid, new PinnedApp
            {
                Name = string.IsNullOrWhiteSpace(name) ? SiteName(uri) : name!,
                Launch = "microsoft-edge:" + uri.AbsoluteUri,
                Id = "aumid:" + aumid,
                Icon = icon,
            });
        }

        // Mağaza / paketli uygulama
        if (!aumid.Contains('!') || !IconLoader.ShellItemExists(@"shell:AppsFolder\" + aumid)) return null;
        return new Pin("aumid:" + aumid, new PinnedApp
        {
            Name = !string.IsNullOrWhiteSpace(name) ? name! : IconLoader.ShellDisplayName(@"shell:AppsFolder\" + aumid) ?? aumid,
            Launch = @"shell:AppsFolder\" + aumid,
            Id = "aumid:" + aumid,
        });
    }

    static string? DecodeBase64(string s)
    {
        try
        {
            s = s.Replace('-', '+').Replace('_', '/');
            s = s.PadRight(s.Length + (4 - s.Length % 4) % 4, '=');
            return Encoding.UTF8.GetString(Convert.FromBase64String(s));
        }
        catch { return null; }
    }

    static string SiteName(Uri uri)
    {
        string host = uri.Host.StartsWith("www.") ? uri.Host[4..] : uri.Host;
        string first = host.Split('.')[0];
        return first.Length > 0 ? char.ToUpper(first[0]) + first[1..] : host;
    }

    // ---------------------------------------------------------------- Değişiklik bildirimi (olay tabanlı)
    static RegistryKey? watchKey;
    static AutoResetEvent? watchEvent;

    [DllImport("advapi32.dll")]
    static extern int RegNotifyChangeKeyValue(SafeRegistryHandle key, bool subtree, uint filter, SafeWaitHandle ev, bool async);
    const uint REG_NOTIFY_CHANGE_LAST_SET = 0x4, REG_NOTIFY_THREAD_AGNOSTIC = 0x10000000;

    /// <summary>Sabitlenenler değişince <paramref name="changed"/> çağrılır (iş parçacığı havuzundan).</summary>
    public static void Watch(Action changed)
    {
        if (watchKey != null) return;
        try
        {
            watchKey = Registry.CurrentUser.OpenSubKey(KeyPath);
            if (watchKey == null) return;
            watchEvent = new AutoResetEvent(false);
            bool Arm() => RegNotifyChangeKeyValue(watchKey.Handle, false, REG_NOTIFY_CHANGE_LAST_SET | REG_NOTIFY_THREAD_AGNOSTIC,
                watchEvent.SafeWaitHandle, true) == 0;
            if (!Arm()) return;
            ThreadPool.RegisterWaitForSingleObject(watchEvent, (_, _) => { Arm(); changed(); }, null, Timeout.Infinite, false);
        }
        catch (Exception ex) { App.Log(ex); }
    }
}
