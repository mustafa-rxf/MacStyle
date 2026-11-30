using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace MacStyle;

/// <summary>
/// macOS tarzı pencere düğmeleri (deneysel, varsayılan kapalı). Asıl iş Native/MacStyleTitleBars.dll'de:
/// MacStyle genel bir WH_GETMESSAGE kancası kurar, Windows DLL'i diğer uygulamalara yükler, DLL de uygun
/// pencerelerde Windows düğmelerini gizleyip trafik ışıklarını ekler. Oyunlara/anti-cheat'e DLL kendisi
/// hiç yüklenmez; ayrıca anti-cheat hizmeti çalışıyorsa kanca hiç kurulmaz (kuruluysa kaldırılır).
/// </summary>
internal static class TitleBars
{
    const int WH_GETMESSAGE = 3;
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, IntPtr proc, IntPtr module, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr LoadLibrary(string path);
    [DllImport("kernel32.dll", CharSet = CharSet.Ansi)] static extern IntPtr GetProcAddress(IntPtr module, string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr l);

    static readonly uint AttachMsg = RegisterWindowMessage("MacStyle.TitleBars.Attach");
    static readonly uint DetachMsg = RegisterWindowMessage("MacStyle.TitleBars.Detach");
    const string DllName = "MacStyleTitleBars.dll";

    /// <summary>Bunlardan biri çalışıyorsa (çekirdek seviyesi anti-cheat) kanca kurulmaz.</summary>
    static readonly string[] AntiCheat =
    {
        "vgc", "vgtray", "EasyAntiCheat", "EasyAntiCheat_EOS", "BEService", "BEService_x64",
        "FACEITService", "FACEIT", "faceitclient", "ESEADriver2", "zksvc", "PnkBstrA", "PnkBstrB",
        "GameGuard", "nProtect", "xigncode", "mhyprot", "EAAntiCheat.GameServiceLauncher", "Vanguard",
    };

    static IntPtr hook, module;
    static EventWaitHandle? alive; // DLL'ler MacStyle'ın çalıştığını bununla anlar
    public static bool Available => File.Exists(Path.Combine(AppContext.BaseDirectory, DllName));
    public static bool Running => hook != IntPtr.Zero;
    /// <summary>Anti-cheat yüzünden kapalı tutuluyor mu (menüde gösterilir).</summary>
    public static bool BlockedByAntiCheat { get; private set; }

    /// <summary>Ayar açıksa başlatır; ön plandaki uygulama değişince anti-cheat'i yeniden denetler.</summary>
    public static void Start()
    {
        if (App.Config.MacTitleBars) Enable();
        App.Foreground.Changed += _ => { if (App.Config.MacTitleBars) Recheck(); };
        App.FullscreenChanged += _ => { if (App.Config.MacTitleBars) Recheck(); };
    }

    static DateTime lastCheck;
    static void Recheck()
    {
        // Pencere değişimleri sık olabilir: süreç listesini en fazla 3 sn'de bir tara
        if ((DateTime.UtcNow - lastCheck).TotalSeconds < 3) return;
        lastCheck = DateTime.UtcNow;
        if (AntiCheatRunning() is { } name) { if (Running) { App.Log($"Pencere düğmeleri kapatıldı: {name} çalışıyor"); Disable(); } BlockedByAntiCheat = true; }
        else if (!Running) Enable();
    }

    static readonly HashSet<string> AntiCheatSet = new(AntiCheat, StringComparer.OrdinalIgnoreCase);

    static string? AntiCheatRunning()
    {
        string? found = null;
        foreach (var p in Process.GetProcesses()) // tek tarama
        {
            try { if (found == null && AntiCheatSet.Contains(p.ProcessName)) found = p.ProcessName; }
            catch { }
            p.Dispose();
        }
        return found;
    }

    /// <summary>Kancayı kurar. Sorun varsa kullanıcıya gösterilecek açıklamayı döner.</summary>
    public static string? Enable()
    {
        if (Running) return null;
        if (!Available) return "Pencere düğmeleri bileşeni (MacStyleTitleBars.dll) bulunamadı.";
        if (AntiCheatRunning() is { } ac)
        {
            BlockedByAntiCheat = true;
            return $"Bir oyun koruma programı ({ac}) çalışıyor. Güvenlik için Mac pencere düğmeleri o kapanana kadar devre dışı.";
        }
        BlockedByAntiCheat = false;
        try
        {
            alive ??= new EventWaitHandle(false, EventResetMode.ManualReset, @"Local\MacStyle.TitleBars.Alive");
            if (module == IntPtr.Zero)
            {
                module = LoadLibrary(PrivateCopy());
                if (module == IntPtr.Zero) return $"Bileşen yüklenemedi (hata {Marshal.GetLastWin32Error()}).";
            }
            var proc = GetProcAddress(module, "GetMsgProc");
            if (proc == IntPtr.Zero) return "Bileşen bozuk (GetMsgProc yok).";
            hook = SetWindowsHookEx(WH_GETMESSAGE, proc, module, 0);
            if (hook == IntPtr.Zero) return $"Kanca kurulamadı (hata {Marshal.GetLastWin32Error()}).";
            Broadcast(AttachMsg); // açık pencereler de hemen Mac düğmelerini alsın
            return null;
        }
        catch (Exception ex) { App.Log(ex); return "Pencere düğmeleri başlatılamadı."; }
    }

    /// <summary>Tüm pencereleri eski haline döndürür ve kancayı kaldırır.</summary>
    public static void Disable()
    {
        if (!Running) return;
        Broadcast(DetachMsg);
        Thread.Sleep(150); // pencerelerin geri dönme mesajını işlemesine fırsat ver
        UnhookWindowsHookEx(hook);
        hook = IntPtr.Zero;
        Broadcast(DetachMsg); // kanca kaldırılırken yeni açılan pencereler için bir kez daha
    }

    /// <summary>Çıkışta: düğmeleri geri ver, "çalışıyor" işaretini kaldır.</summary>
    public static void Shutdown()
    {
        Disable();
        alive?.Dispose();
        alive = null;
    }

    static void Broadcast(uint msg)
    {
        EnumWindows((h, _) => { PostMessage(h, msg, IntPtr.Zero, IntPtr.Zero); return true; }, IntPtr.Zero);
    }

    /// <summary>
    /// DLL diğer uygulamalara yüklenince o uygulamalar kapanana kadar dosya kilitli kalır. Kurulum klasöründeki
    /// dosya güncellemede değiştirilebilsin diye içeriğe göre adlandırılmış bir kopyası kullanılır.
    /// </summary>
    static string PrivateCopy()
    {
        string src = Path.Combine(AppContext.BaseDirectory, DllName);
        var bytes = File.ReadAllBytes(src);
        string hash = Convert.ToHexString(SHA256.HashData(bytes))[..12];
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MacStyle", "hooks");
        Directory.CreateDirectory(dir);
        string dst = Path.Combine(dir, $"MacStyleTitleBars-{hash}.dll");
        if (!File.Exists(dst)) File.WriteAllBytes(dst, bytes);
        // Eski sürümlerin kopyalarını silmeyi dene (hâlâ bir uygulamada yüklüyse kilitlidir, sonra silinir)
        foreach (var old in Directory.GetFiles(dir, "MacStyleTitleBars-*.dll"))
            if (!string.Equals(old, dst, StringComparison.OrdinalIgnoreCase))
                try { File.Delete(old); } catch { }
        return dst;
    }
}
