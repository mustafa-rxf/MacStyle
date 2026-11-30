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
    const int WH_GETMESSAGE = 3, WH_CBT = 5;
    const uint WM_QUIT = 0x0012, WM_TIMER = 0x0113, PM_REMOVE = 1;
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, IntPtr proc, IntPtr module, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr LoadLibrary(string path);
    [DllImport("kernel32.dll", CharSet = CharSet.Ansi)] static extern IntPtr GetProcAddress(IntPtr module, string name);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool PostThreadMessage(uint thread, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern int GetMessage(out MSG m, IntPtr h, uint min, uint max);
    [DllImport("user32.dll")] static extern bool PeekMessage(out MSG m, IntPtr h, uint min, uint max, uint remove);
    [DllImport("user32.dll")] static extern IntPtr DispatchMessage(ref MSG m);
    [DllImport("user32.dll")] static extern UIntPtr SetTimer(IntPtr h, UIntPtr id, uint ms, IntPtr proc);
    [DllImport("user32.dll")] static extern bool KillTimer(IntPtr h, UIntPtr id);
    [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr l);

    static readonly uint AttachMsg = RegisterWindowMessage("MacStyle.TitleBars.Attach");
    static readonly uint DetachMsg = RegisterWindowMessage("MacStyle.TitleBars.Detach");
    const string DllName = "MacStyleTitleBars.dll", Dll32Name = "MacStyleTitleBars32.dll", Host32Name = "MacStyleTitleBars32.exe";

    /// <summary>Bunlardan biri çalışıyorsa (çekirdek seviyesi anti-cheat) kanca kurulmaz.</summary>
    static readonly string[] AntiCheat =
    {
        "vgc", "vgtray", "EasyAntiCheat", "EasyAntiCheat_EOS", "BEService", "BEService_x64",
        "FACEITService", "FACEIT", "faceitclient", "ESEADriver2", "zksvc", "PnkBstrA", "PnkBstrB",
        "GameGuard", "nProtect", "xigncode", "mhyprot", "EAAntiCheat.GameServiceLauncher", "Vanguard",
    };

    static IntPtr module;
    static Thread? hookThread;
    static uint hookThreadId;
    static Process? host32;
    static EventWaitHandle? alive, stop32; // alive: DLL'ler MacStyle'ın çalıştığını bununla anlar
    public static bool Available => File.Exists(Path.Combine(AppContext.BaseDirectory, DllName));
    public static bool Running => hookThread != null;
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
                module = LoadLibrary(PrivateCopy(DllName));
                if (module == IntPtr.Zero) return $"Bileşen yüklenemedi (hata {Marshal.GetLastWin32Error()}).";
            }
            IntPtr cbt = GetProcAddress(module, "CBTProc"), msg = GetProcAddress(module, "GetMsgProc");
            if (cbt == IntPtr.Zero || msg == IntPtr.Zero) return "Bileşen bozuk.";

            // Kancalar ayrı, kendi mesaj döngüsü olan iş parçacığında: 32 bit uygulamaların kanca çağrıları
            // Windows tarafından bu iş parçacığına yönlendirilir; arayüz meşgulken o uygulamalar takılmasın.
            string? error = null;
            using var ready = new ManualResetEventSlim();
            hookThread = new Thread(() => HookLoop(cbt, msg, ready, e => error = e)) { IsBackground = true, Name = "Pencere düğmeleri kancası" };
            hookThread.Start();
            ready.Wait(3000);
            if (error != null) { hookThread.Join(1000); hookThread = null; return error; }

            StartHost32();
            return null;
        }
        catch (Exception ex) { App.Log(ex); return "Pencere düğmeleri başlatılamadı."; }
    }

    static void HookLoop(IntPtr cbt, IntPtr msg, ManualResetEventSlim ready, Action<string> fail)
    {
        hookThreadId = GetCurrentThreadId();
        PeekMessage(out _, IntPtr.Zero, 0, 0, 0); // iş parçacığının mesaj kuyruğu oluşsun
        IntPtr hookCbt = SetWindowsHookEx(WH_CBT, cbt, module, 0);
        if (hookCbt == IntPtr.Zero) { fail($"Kanca kurulamadı (hata {Marshal.GetLastWin32Error()})."); ready.Set(); return; }
        // Geçici mesaj kancası: açık pencereler hemen Mac düğmelerini alsın; 3 sn sonra kaldırılır
        IntPtr hookMsg = SetWindowsHookEx(WH_GETMESSAGE, msg, module, 0);
        ready.Set();
        Broadcast(AttachMsg);
        var timer = SetTimer(IntPtr.Zero, UIntPtr.Zero, 3000, IntPtr.Zero);
        while (GetMessage(out var m, IntPtr.Zero, 0, 0) > 0)
        {
            if (m.message == WM_TIMER && m.hwnd == IntPtr.Zero && m.wParam == (IntPtr)(long)timer.ToUInt64())
            {
                KillTimer(IntPtr.Zero, timer);
                if (hookMsg != IntPtr.Zero) { UnhookWindowsHookEx(hookMsg); hookMsg = IntPtr.Zero; }
                continue;
            }
            DispatchMessage(ref m);
        }
        // Kapanış: pencereleri geri ver, sonra kancaları kaldır
        Broadcast(DetachMsg);
        var until = DateTime.UtcNow.AddMilliseconds(200);
        while (DateTime.UtcNow < until) // geri dönerken gelen kanca çağrılarını karşılamaya devam et
        {
            while (PeekMessage(out var m, IntPtr.Zero, 0, 0, PM_REMOVE)) DispatchMessage(ref m);
            Thread.Sleep(10);
        }
        if (hookMsg != IntPtr.Zero) UnhookWindowsHookEx(hookMsg);
        UnhookWindowsHookEx(hookCbt);
        Broadcast(DetachMsg); // kanca kaldırılırken açılan pencereler için bir kez daha
    }

    /// <summary>32 bit uygulamalar için yardımcı (64 bit DLL onlara yüklenemez).</summary>
    static void StartHost32()
    {
        string exe = Path.Combine(AppContext.BaseDirectory, Host32Name);
        if (!File.Exists(exe) || !File.Exists(Path.Combine(AppContext.BaseDirectory, Dll32Name))) return;
        try
        {
            stop32 ??= new EventWaitHandle(false, EventResetMode.ManualReset, @"Local\MacStyle.TitleBars.Stop32");
            stop32.Reset();
            host32 = Process.Start(new ProcessStartInfo(PrivateCopy(Host32Name), $"\"{PrivateCopy(Dll32Name)}\" {Environment.ProcessId}")
            {
                UseShellExecute = false, CreateNoWindow = true,
            });
        }
        catch (Exception ex) { App.Log(ex); }
    }

    /// <summary>Tüm pencereleri eski haline döndürür ve kancaları kaldırır.</summary>
    public static void Disable()
    {
        if (!Running) return;
        try
        {
            stop32?.Set();
            if (host32 != null) { host32.WaitForExit(1000); host32.Dispose(); host32 = null; }
        }
        catch (Exception ex) { App.Log(ex); }
        PostThreadMessage(hookThreadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        hookThread?.Join(2000);
        hookThread = null;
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
    static string PrivateCopy(string name)
    {
        string src = Path.Combine(AppContext.BaseDirectory, name);
        var bytes = File.ReadAllBytes(src);
        string hash = Convert.ToHexString(SHA256.HashData(bytes))[..12];
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MacStyle", "hooks");
        Directory.CreateDirectory(dir);
        // Ad, yardımcı ve DLL'in kendini tanıması için korunur: <ad>.exe/.dll klasörü içinde
        string sub = Path.Combine(dir, hash);
        Directory.CreateDirectory(sub);
        string dst = Path.Combine(sub, name);
        if (!File.Exists(dst)) File.WriteAllBytes(dst, bytes);
        // Eski sürümlerin kopyalarını silmeyi dene (hâlâ bir uygulamada yüklüyse kilitlidir, sonra silinir)
        foreach (var old in Directory.GetDirectories(dir))
            if (File.Exists(Path.Combine(old, name)) && !string.Equals(old, sub, StringComparison.OrdinalIgnoreCase))
                try { Directory.Delete(old, true); } catch { }
        return dst;
    }
}
