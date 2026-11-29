using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace MacStyle;

/// <summary>
/// "En çok kullanılan uygulamalar" — Windows zaten her programın kaç kez açıldığını ve ne kadar süre
/// önde kaldığını UserAssist kaydında tutar. Biz sadece okuyoruz: ek takip, zamanlayıcı ya da pil maliyeti yok.
/// </summary>
internal static class UsageStats
{
    public sealed record App(string Id, string? Exe, string Launch, long FocusMs, int Runs);

    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Explorer\UserAssist\{CEBFF5CD-ACE2-4F4F-9178-9926F41749EA}\Count";

    static readonly string[] Noise =
    {
        "setup", "install", "unins", "update", "updater", "helper", "crashpad", "rundll32", "consent", "mmc",
        "msiexec", "dllhost", "werfault", "openwith", "cmd.exe", "conhost", "macstyle", "explorer.exe",
        "systemsettings", "applicationframehost", "lockapp", "searchhost", "startmenuexperiencehost",
    };

    public static List<App> MostUsed(int count, ISet<string> exclude)
    {
        var result = new List<App>();
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(Key);
            if (k == null) return result;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var raw in k.GetValueNames())
            {
                if (k.GetValue(raw) is not byte[] data || data.Length < 16) continue;
                int runs = BitConverter.ToInt32(data, 4);
                long focusMs = (uint)BitConverter.ToInt32(data, 12);
                if (focusMs < 60_000) continue; // 1 dakikadan az kullanılmış: önemsiz

                var name = ResolveKnownFolder(Rot13(raw));
                string lower = name.ToLowerInvariant();
                if (Noise.Any(lower.Contains)) continue;

                App? app = null;
                if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(name))
                    app = new App(name, name, name, focusMs, runs);
                else if (name.Contains('!') && name.Contains('_') && !name.Contains('\\'))
                {
                    // Paketli (Store) uygulama: "Aile_yayıncı!Uygulama"
                    if (IconLoader.ShellItemExists(@"shell:AppsFolder\" + name))
                        app = new App("aumid:" + name, null, @"shell:AppsFolder\" + name, focusMs, runs);
                }
                if (app == null || exclude.Contains(app.Id) || !seen.Add(app.Id)) continue;
                result.Add(app);
            }
        }
        catch (Exception ex) { MacStyle.App.Log(ex); }

        return result.OrderByDescending(a => a.FocusMs).Take(count).ToList();
    }

    static string Rot13(string s)
    {
        var c = s.ToCharArray();
        for (int i = 0; i < c.Length; i++)
        {
            char ch = c[i];
            if (ch is >= 'a' and <= 'z') c[i] = (char)('a' + (ch - 'a' + 13) % 26);
            else if (ch is >= 'A' and <= 'Z') c[i] = (char)('A' + (ch - 'A' + 13) % 26);
        }
        return new string(c);
    }

    [DllImport("shell32.dll")]
    static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);

    /// <summary>"{6D809377-...}\Google\Chrome\chrome.exe" → "C:\Program Files\Google\Chrome\chrome.exe"</summary>
    static string ResolveKnownFolder(string s)
    {
        if (s.Length < 38 || s[0] != '{' || s[37] != '}') return s;
        if (!Guid.TryParse(s[..38], out var g)) return s;
        if (SHGetKnownFolderPath(g, 0, IntPtr.Zero, out var p) != 0) return s;
        try { return Marshal.PtrToStringUni(p) + s[38..]; }
        finally { Marshal.FreeCoTaskMem(p); }
    }
}
