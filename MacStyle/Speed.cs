using Microsoft.Win32;

namespace MacStyle;

/// <summary>
/// Hızlandırma ayarlarının kayıt defteri katmanı. Her değerin ilk hali, ilk değişiklikten önce yedeklenir;
/// "Geri al" hepsini aynen geri yükler. Sadece geçerli kullanıcının ayarları (yönetici izni gerekmez).
/// </summary>
internal static class SpeedReg
{
    /// <summary>Sadece testte dolu: gerçek ayarlara dokunulmaz.</summary>
    internal static string Prefix = "";
    const string BackupPath = @"Software\MacStyle\SpeedBackup";

    public static object? Get(string path, string name)
    {
        using var k = Registry.CurrentUser.OpenSubKey(Prefix + path);
        return k?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
    }

    public static string[] Names(string path)
    {
        using var k = Registry.CurrentUser.OpenSubKey(Prefix + path);
        return k?.GetValueNames() ?? Array.Empty<string>();
    }

    public static void Set(string path, string name, object value, RegistryValueKind kind)
    {
        Backup(path, name);
        Write(path, name, value, kind);
    }

    static void Write(string path, string name, object? value, RegistryValueKind kind)
    {
        if (value == null)
        {
            using var d = Registry.CurrentUser.OpenSubKey(Prefix + path, true);
            d?.DeleteValue(name, false);
            return;
        }
        using var k = Registry.CurrentUser.CreateSubKey(Prefix + path);
        k.SetValue(name, value, kind);
    }

    static void Backup(string path, string name)
    {
        string id = Prefix + BackupPath + "\\" + (path + "|" + name).Replace('\\', '/');
        using (var have = Registry.CurrentUser.OpenSubKey(id))
            if (have?.GetValue("Done") != null) return;
        using var b = Registry.CurrentUser.CreateSubKey(id);
        using var k = Registry.CurrentUser.OpenSubKey(Prefix + path);
        var old = k?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        b.SetValue("Path", path);
        b.SetValue("Name", name);
        if (old != null) b.SetValue("Value", old, k!.GetValueKind(name));
        b.SetValue("Done", 1); // en son yazılır: yarım kalan yedeğe güvenilmez
    }

    public static int BackupCount()
    {
        using var k = Registry.CurrentUser.OpenSubKey(Prefix + BackupPath);
        return k?.SubKeyCount ?? 0;
    }

    /// <summary>Geri yüklenemeyenlerin sayısı (onlar yedekte kalır).</summary>
    public static int RestoreAll()
    {
        int failed = 0;
        using var root = Registry.CurrentUser.OpenSubKey(Prefix + BackupPath, true);
        if (root == null) return 0;
        foreach (var id in root.GetSubKeyNames())
        {
            try
            {
                using (var b = root.OpenSubKey(id)!)
                    if (b.GetValue("Done") != null)
                    {
                        var old = b.GetValue("Value", null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                        Write((string)b.GetValue("Path")!, (string)b.GetValue("Name")!, old, old == null ? RegistryValueKind.Unknown : b.GetValueKind("Value"));
                    }
                root.DeleteSubKeyTree(id);
            }
            catch (Exception ex) { App.Log(ex); failed++; }
        }
        return failed;
    }
}

internal sealed record SpeedTweak(string Title, string Desc, params (string Path, string Name, object On, object Off, RegistryValueKind Kind)[] Items)
{
    const string CV = @"Software\Microsoft\Windows\CurrentVersion\";
    const RegistryValueKind D = RegistryValueKind.DWord, S = RegistryValueKind.String;
    internal const string Metrics = @"Control Panel\Desktop\WindowMetrics", Desktop = @"Control Panel\Desktop";

    public static readonly SpeedTweak[] All =
    {
        new("Windows animasyonlarını kapat", "Pencereler beklemeden açılır.",
            (Metrics, "MinAnimate", "0", "1", S), (CV + @"Explorer\Advanced", "TaskbarAnimations", 0, 1, D)),
        new("Menüleri hızlı aç", "Menü gecikmesi 400 ms yerine 100 ms olur.",
            (Desktop, "MenuShowDelay", "100", "400", S)),
        new("Windows saydamlığını kapat", "Zayıf ekran kartının yükünü azaltır.",
            (CV + @"Themes\Personalize", "EnableTransparency", 0, 1, D)),
        new("Arka plan uygulamalarını durdur", "Mağaza uygulamaları kapalıyken çalışmaz. Bazılarının bildirimleri gecikebilir.",
            (CV + "BackgroundAccessApplications", "GlobalUserDisabled", 1, 0, D)),
        new("Oyun kaydını kapat", "Xbox Game Bar'ın arka planda ekran kaydı durur.",
            (CV + "GameDVR", "AppCaptureEnabled", 0, 1, D), (@"System\GameConfigStore", "GameDVR_Enabled", 0, 1, D)),
        new("Windows önerilerini kapat", "Başlat'taki öneriler ve kendiliğinden kurulan uygulamalar durur.",
            (CV + "ContentDeliveryManager", "SystemPaneSuggestionsEnabled", 0, 1, D),
            (CV + "ContentDeliveryManager", "SilentInstalledAppsEnabled", 0, 1, D),
            (CV + "ContentDeliveryManager", "SubscribedContent-338388Enabled", 0, 1, D)),
    };

    // Değer yoksa Windows kapalı (Off) halini varsayar
    public bool IsOn => Items.All(i => Convert.ToString(SpeedReg.Get(i.Path, i.Name) ?? i.Off) == Convert.ToString(i.On));
    public void Apply(bool on) { foreach (var i in Items) SpeedReg.Set(i.Path, i.Name, on ? i.On : i.Off, i.Kind); }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct ANIMATIONINFO { public uint Size; public int MinAnimate; }
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    static extern bool SpiAnim(uint action, uint param, ref ANIMATIONINFO v, uint flags);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    static extern bool Spi(uint action, uint param, IntPtr v, uint flags);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern IntPtr Broadcast(IntPtr h, uint msg, IntPtr w, string l, uint flags, uint timeout, out IntPtr res);

    /// <summary>Kayıt defterindeki değerleri oturumu kapatmadan geçerli kılar.</summary>
    public static void Sync()
    {
        if (SpeedReg.Prefix != "") return;
        Task.Run(() =>
        {
            try
            {
                var a = new ANIMATIONINFO { Size = 8, MinAnimate = Convert.ToString(SpeedReg.Get(Metrics, "MinAnimate")) == "0" ? 0 : 1 };
                SpiAnim(0x49 /*SETANIMATION*/, 8, ref a, 0);
                Spi(0x6B /*SETMENUSHOWDELAY*/, uint.TryParse(Convert.ToString(SpeedReg.Get(Desktop, "MenuShowDelay")), out var d) ? d : 400, IntPtr.Zero, 0);
                foreach (var s in new[] { "ImmersiveColorSet", "WindowMetrics" }) Broadcast(new IntPtr(0xFFFF), 0x1A, IntPtr.Zero, s, 2, 200, out _);
            }
            catch (Exception ex) { App.Log(ex); }
        });
    }
}

/// <summary>Windows'la açılan programlar (geçerli kullanıcı). Görev Yöneticisi ile aynı yöntem: program silinmez.</summary>
internal static class StartupApps
{
    const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    public static string[] List() => SpeedReg.Names(Run).Where(n => n.Length > 0).OrderBy(n => n).ToArray();
    /// <summary>İlk baytı tek sayı olan kayıt kapalı demektir.</summary>
    public static bool IsOn(string name) => SpeedReg.Get(Approved, name) is not byte[] { Length: > 0 } b || (b[0] & 1) == 0;
    public static void Set(string name, bool on)
    {
        var b = new byte[12];
        b[0] = (byte)(on ? 2 : 3);
        if (!on) BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(b, 4);
        SpeedReg.Set(Approved, name, b, RegistryValueKind.Binary);
    }
}

/// <summary>Geçici klasördeki 2 günden eski dosyalar. Bağlantılar izlenmez, kullanımda olanlar atlanır.</summary>
internal static class TempCleaner
{
    public static string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Temp");
    public sealed class Result { public int Files, Skipped; public long Bytes; }

    public static Result Run(string root, bool delete)
    {
        var r = new Result();
        var d = new DirectoryInfo(root);
        if (d.Exists && !IsLink(d)) Walk(d, DateTime.UtcNow.AddDays(-2), delete, r, true);
        return r;
    }

    static bool IsLink(FileSystemInfo f) => (f.Attributes & FileAttributes.ReparsePoint) != 0;

    static void Walk(DirectoryInfo dir, DateTime limit, bool delete, Result r, bool isRoot)
    {
        bool oldDir = dir.LastWriteTimeUtc < limit;
        FileSystemInfo[] items;
        try { items = dir.GetFileSystemInfos(); } catch { r.Skipped++; return; }
        foreach (var item in items)
        {
            try
            {
                if (IsLink(item)) continue; // geçici klasörün dışına çıkma
                if (item is DirectoryInfo sub) { Walk(sub, limit, delete, r, false); continue; }
                var f = (FileInfo)item;
                if (f.LastWriteTimeUtc >= limit || f.CreationTimeUtc >= limit) continue;
                long size = f.Length;
                if (delete) f.Delete();
                r.Files++; r.Bytes += size;
            }
            catch { r.Skipped++; } // kullanımda ya da korumalı
        }
        if (delete && !isRoot && oldDir)
            try { if (!dir.EnumerateFileSystemInfos().Any()) dir.Delete(false); } catch { }
    }
}
