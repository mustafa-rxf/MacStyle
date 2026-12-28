using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static MacStyle.Native;

namespace MacStyle;

/// <summary>
/// Windows'un bildirim alanındaki simgeler. Gizli görev çubuğundaki araç çubuklarından okunur; tıklama yine o araç
/// çubuğuna gönderilir, yani programın kendi menüsü ve davranışı aynen çalışır.
/// Windows 11 22H2 ve sonrasında bu araç çubukları yoktur: <see cref="Supported"/> false olur.
/// </summary>
internal static class Tray
{
    public sealed record Icon(IntPtr Toolbar, int Command, IntPtr Handle, string Tip, ImageSource Image, uint OwnerPid, uint Id);

    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll")] static extern IntPtr VirtualAllocEx(IntPtr p, IntPtr addr, IntPtr size, uint type, uint protect);
    [DllImport("kernel32.dll")] static extern bool VirtualFreeEx(IntPtr p, IntPtr addr, IntPtr size, uint type);
    [DllImport("kernel32.dll")] static extern bool ReadProcessMemory(IntPtr p, IntPtr addr, byte[] buf, IntPtr size, out IntPtr read);
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(uint pid);

    const uint TB_BUTTONCOUNT = 0x418, TB_GETBUTTON = 0x417, TB_GETITEMRECT = 0x41D, TB_COMMANDTOINDEX = 0x419;
    const uint VM = 0x8 | 0x10 | 0x20; // OPERATION | READ | WRITE

    static IEnumerable<IntPtr> Toolbars()
    {
        var notify = FindWindowEx(FindWindow("Shell_TrayWnd", null), IntPtr.Zero, "TrayNotifyWnd", null);
        var pager = notify == IntPtr.Zero ? IntPtr.Zero : FindWindowEx(notify, IntPtr.Zero, "SysPager", null);
        if (pager != IntPtr.Zero && FindWindowEx(pager, IntPtr.Zero, "ToolbarWindow32", null) is var a && a != IntPtr.Zero) yield return a;
        var over = FindWindow("NotifyIconOverflowWindow", null);
        if (over != IntPtr.Zero && FindWindowEx(over, IntPtr.Zero, "ToolbarWindow32", null) is var b && b != IntPtr.Zero) yield return b;
    }

    public static bool Supported => Toolbars().Any();

    public static List<Icon> Read()
    {
        var list = new List<Icon>();
        foreach (var bar in Toolbars())
            InExplorer(bar, (proc, mem) =>
            {
                int n = (int)SendMessage(bar, TB_BUTTONCOUNT, IntPtr.Zero, IntPtr.Zero);
                for (int i = 0; i < n; i++)
                {
                    // TBBUTTON (64 bit): iBitmap, idCommand, fsState(1) …, dwData @16, iString @24
                    if (SendMessage(bar, TB_GETBUTTON, i, mem) == IntPtr.Zero || Bytes(proc, mem, 32) is not { } tb) continue;
                    if ((tb[8] & 0x08) != 0) continue; // TBSTATE_HIDDEN
                    // Explorer'ın düğme verisi: hwnd, uID, uCallbackMessage, 2 ayrılmış, hIcon
                    if (Bytes(proc, (IntPtr)BitConverter.ToInt64(tb, 16), 32) is not { } d) continue;
                    var owner = (IntPtr)BitConverter.ToInt64(d, 0);
                    var hIcon = (IntPtr)BitConverter.ToInt64(d, 24);
                    if (!IsWindow(owner) || hIcon == IntPtr.Zero) continue;
                    ImageSource img;
                    try
                    {
                        img = Imaging.CreateBitmapSourceFromHIcon(hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                        img.Freeze();
                    }
                    catch { continue; } // simge bu arada değişti
                    long str = BitConverter.ToInt64(tb, 24);
                    string tip = str > 0xFFFF && Text(proc, (IntPtr)str) is { } s ? s : "";
                    GetWindowThreadProcessId(owner, out uint pid);
                    list.Add(new Icon(bar, BitConverter.ToInt32(tb, 4), hIcon, tip.Trim(), img, pid, BitConverter.ToUInt32(d, 8)));
                }
                return true;
            });
        return list;
    }

    /// <summary>Menü çubuğunda zaten kendi düğmesi olanlar (ağ, pil): iki kez görünmesin.</summary>
    public static bool AlreadyInBar(Icon i)
    {
        if (ProcessPath(i.OwnerPid) is not { } p || !p.EndsWith(@"\explorer.exe", StringComparison.OrdinalIgnoreCase)) return false;
        return i.Tip.Contains("İnternet", StringComparison.CurrentCultureIgnoreCase) || i.Tip.Contains("Internet", StringComparison.OrdinalIgnoreCase)
            || i.Tip.Contains("Wi-Fi", StringComparison.OrdinalIgnoreCase) || i.Tip.StartsWith("Ağ", StringComparison.CurrentCultureIgnoreCase)
            || i.Tip.Contains("Network", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Tıklamayı simgenin gerçek yerine iletir. Program menüsünü farenin olduğu yerde açar.</summary>
    public static void Click(Icon icon, bool right, bool twice = false)
    {
        // Liste değişmiş olabilir: düğmeyi komut numarasından yeniden bul
        int index = (int)SendMessage(icon.Toolbar, TB_COMMANDTOINDEX, icon.Command, IntPtr.Zero);
        if (index < 0) return;
        InExplorer(icon.Toolbar, (proc, mem) =>
        {
            SendMessage(icon.Toolbar, TB_GETITEMRECT, index, mem);
            if (Bytes(proc, mem, 16) is not { } r) return false;
            int x = (BitConverter.ToInt32(r, 0) + BitConverter.ToInt32(r, 8)) / 2, y = (BitConverter.ToInt32(r, 4) + BitConverter.ToInt32(r, 12)) / 2;
            var at = (IntPtr)((y << 16) | (x & 0xFFFF));
            AllowSetForegroundWindow(icon.OwnerPid); // açılan menü odağı alabilsin, dışarı tıklayınca kapansın
            uint down = right ? 0x204u : 0x201u, up = down + 1;
            PostMessage(icon.Toolbar, 0x200 /*WM_MOUSEMOVE*/, IntPtr.Zero, at);
            PostMessage(icon.Toolbar, down, right ? 2 : 1, at);
            PostMessage(icon.Toolbar, up, IntPtr.Zero, at);
            if (twice)
            {
                PostMessage(icon.Toolbar, down + 2, right ? 2 : 1, at);
                PostMessage(icon.Toolbar, up, IntPtr.Zero, at);
            }
            return true;
        });
    }

    static bool InExplorer(IntPtr bar, Func<IntPtr, IntPtr, bool> work)
    {
        GetWindowThreadProcessId(bar, out uint pid);
        var proc = OpenProcess(VM | PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (proc == IntPtr.Zero) return false;
        var mem = VirtualAllocEx(proc, IntPtr.Zero, 256, 0x3000 /*COMMIT|RESERVE*/, 4 /*READWRITE*/);
        try { return mem != IntPtr.Zero && work(proc, mem); }
        catch (Exception ex) { App.Log(ex); return false; }
        finally
        {
            if (mem != IntPtr.Zero) VirtualFreeEx(proc, mem, IntPtr.Zero, 0x8000 /*RELEASE*/);
            CloseHandle(proc);
        }
    }

    static byte[]? Bytes(IntPtr proc, IntPtr addr, int n)
    {
        var b = new byte[n];
        return ReadProcessMemory(proc, addr, b, n, out var got) && (int)got == n ? b : null;
    }

    static string? Text(IntPtr proc, IntPtr addr)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < 4; i++) // en çok 256 karakter; bellek sayfası biterse eldeki kadarı
        {
            if (Bytes(proc, addr + i * 128, 128) is not { } b) break;
            var s = Encoding.Unicode.GetString(b);
            int end = s.IndexOf('\0');
            sb.Append(end < 0 ? s : s[..end]);
            if (end >= 0) break;
        }
        return sb.Length == 0 ? null : sb.ToString();
    }
}

/// <summary>Klavye dili: öndeki pencerenin düzeni ve düzenler arasında geçiş.</summary>
internal static class KeyboardLanguage
{
    [DllImport("user32.dll")] static extern IntPtr GetKeyboardLayout(uint thread);
    [DllImport("user32.dll")] static extern int GetKeyboardLayoutList(int n, [Out] IntPtr[]? list);

    public static IntPtr[] Layouts()
    {
        int n = GetKeyboardLayoutList(0, null);
        var l = new IntPtr[Math.Max(0, n)];
        if (n > 0) GetKeyboardLayoutList(n, l);
        return l;
    }

    /// <summary>Bilinmiyorsa Zero (konsol pencereleri düzenlerini bildirmez).</summary>
    public static IntPtr Of(IntPtr window) => GetKeyboardLayout(GetWindowThreadProcessId(window, out _));

    static CultureInfo? Culture(IntPtr hkl)
    {
        try { return CultureInfo.GetCultureInfo((int)((long)hkl & 0xFFFF)); } catch { return null; }
    }

    static readonly Dictionary<IntPtr, string> names = new();

    /// <summary>Windows'un düzen adı, ör. "Türkçe Q".</summary>
    public static string Name(IntPtr hkl)
    {
        if (names.TryGetValue(hkl, out var n)) return n;
        string language = Culture(hkl)?.NativeName ?? "?", layout = "";
        try
        {
            int device = (int)(((long)hkl >> 16) & 0xFFFF);
            using var root = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Keyboard Layouts");
            if ((device & 0xF000) == 0xF000)
            {
                foreach (var k in root!.GetSubKeyNames())
                {
                    using var s = root.OpenSubKey(k);
                    if (s?.GetValue("Layout Id") is string id && int.TryParse(id, NumberStyles.HexNumber, null, out int v) && v == (device & 0xFFF)) { layout = s.GetValue("Layout Text") as string ?? ""; break; }
                }
            }
            else
            {
                using var s = root!.OpenSubKey(device.ToString("X8"));
                layout = s?.GetValue("Layout Text") as string ?? "";
            }
        }
        catch (Exception ex) { App.Log(ex); }
        return names[hkl] = layout.Length > 0 ? $"{language} – {layout}" : language;
    }

    /// <summary>Menü çubuğundaki kısa ad: "TR"; aynı dilde iki düzen varsa "TR Q" / "TR F".</summary>
    public static string Short(IntPtr hkl, IntPtr[] all)
    {
        string code = (Culture(hkl)?.TwoLetterISOLanguageName ?? "?").ToUpperInvariant();
        long lang = (long)hkl & 0xFFFF;
        if (all.Count(h => ((long)h & 0xFFFF) == lang) < 2) return code;
        string last = Name(hkl).Split(' ')[^1];
        return last.Length <= 2 ? $"{code} {last}" : $"{code} {Array.IndexOf(all.Where(h => ((long)h & 0xFFFF) == lang).ToArray(), hkl) + 1}";
    }

    public static void Switch(IntPtr window, IntPtr hkl) => PostMessage(window, 0x50 /*WM_INPUTLANGCHANGEREQUEST*/, IntPtr.Zero, hkl);
}
