using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;

namespace MacStyle;

/// <summary>
/// macOS tarzı kilit ekranı (Windhawk gerektirmez). Ekran kilitlenince Windows'un kilit ekranı uygulamasına
/// (LockApp.exe) Native/MacStyleLock.dll yüklenir; DLL saati ve tarihi Mac gibi ortalar, fazlalıkları gizler.
/// LockApp korumalı (AppContainer) bir uygulama olduğu için DLL'in kopyasına "tüm uygulama paketleri" okuma izni verilir.
/// Kilit açılınca Windows LockApp'i askıya alır; DLL bir kez yüklenir, bir sonraki kilitte zaten içeridedir.
/// </summary>
internal static class LockScreenMod
{
    const string DllName = "MacStyleLock.dll";
    public static bool Available => File.Exists(Path.Combine(AppContext.BaseDirectory, DllName));

    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr VirtualAllocEx(IntPtr p, IntPtr addr, UIntPtr size, uint type, uint protect);
    [DllImport("kernel32.dll")] static extern bool VirtualFreeEx(IntPtr p, IntPtr addr, UIntPtr size, uint type);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool WriteProcessMemory(IntPtr p, IntPtr addr, byte[] buf, UIntPtr size, out UIntPtr written);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr CreateRemoteThread(IntPtr p, IntPtr attrs, UIntPtr stack, IntPtr start, IntPtr param, uint flags, out uint tid);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, uint ms);
    [DllImport("kernel32.dll", CharSet = CharSet.Ansi)] static extern IntPtr GetProcAddress(IntPtr module, string name);

    const uint PROCESS_CREATE_THREAD = 0x2, PROCESS_VM_OPERATION = 0x8, PROCESS_VM_WRITE = 0x20, PROCESS_VM_READ = 0x10, PROCESS_QUERY_INFORMATION = 0x400;
    static bool busy;

    /// <summary>Ekran kilitlendi (WTS_SESSION_LOCK): kilit ekranı uygulamasını bekleyip DLL'i yükle.</summary>
    public static void OnLocked()
    {
        if (!App.Config.MacLockScreen || !Available || busy) return;
        busy = true;
        Task.Run(() =>
        {
            try
            {
                // LockApp kilitten hemen sonra başlar ya da askıdan uyanır
                for (int i = 0; i < 40; i++)
                {
                    foreach (var p in Process.GetProcessesByName("LockApp"))
                    {
                        using (p)
                        {
                            if (p.SessionId != Process.GetCurrentProcess().SessionId) continue;
                            WriteSettings();
                            if (LoadedCopy(p) == null) Inject(p.Id);
                            return;
                        }
                    }
                    Thread.Sleep(250);
                }
                App.Log("Kilit ekranı: LockApp.exe bulunamadı");
            }
            catch (Exception ex) { App.Log(ex); }
            finally { busy = false; }
        });
    }

    /// <summary>
    /// MacStyle açılınca: kilit ekranı uygulaması askıda bekliyorsa DLL hemen yüklenir. Böylece ekran kilitlenince
    /// DLL zaten içeridedir ve Windows'un eski tasarımı hiç görünmez.
    /// </summary>
    public static void Preload()
    {
        if (!App.Config.MacLockScreen || !Available) return;
        Task.Run(() =>
        {
            try
            {
                WriteSettings();
                foreach (var p in Process.GetProcessesByName("LockApp"))
                    using (p)
                        if (p.SessionId == Process.GetCurrentProcess().SessionId && LoadedCopy(p) == null) Inject(p.Id);
            }
            catch (Exception ex) { App.Log(ex); }
        });
    }

    static string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MacStyle", "lock");

    /// <summary>Tema ve animasyon ayarı: DLL bunu kilit ekranının içinden okur (2 sn'de bir).</summary>
    public static void WriteSettings()
    {
        try
        {
            EnsureFolder(Root);
            File.WriteAllText(Path.Combine(Root, "settings.ini"),
                $"theme={App.Config.LockTheme}\nanimate={(App.Config.LockAnimate ? 1 : 0)}\n");
        }
        catch (Exception ex) { App.Log(ex); }
    }

    /// <summary>Klasör ve içindekiler korumalı kilit ekranı tarafından okunabilsin ("tüm uygulama paketleri").</summary>
    static void EnsureFolder(string dir)
    {
        Directory.CreateDirectory(dir);
        var di = new DirectoryInfo(dir);
        var acl = di.GetAccessControl();
        acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier("S-1-15-2-1"), FileSystemRights.ReadAndExecute,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        di.SetAccessControl(acl);
    }

    /// <summary>LockApp'e yüklenmiş DLL'in yolu (yoksa null).</summary>
    static string? LoadedCopy(Process p)
    {
        try { return p.Modules.Cast<ProcessModule>().FirstOrDefault(m => string.Equals(m.ModuleName, DllName, StringComparison.OrdinalIgnoreCase))?.FileName; }
        catch { return null; }
    }

    /// <summary>
    /// Kilit açıldı: askıdaki kilit ekranında MacStyle'ın eski bir sürümünün DLL'i varsa kilit ekranı uygulaması kapatılır
    /// (Windows onu bir sonraki kilitte yeniden başlatır, yeni sürüm yüklenir). İki sürüm aynı anda çalışıp çakışmasın.
    /// </summary>
    public static void OnUnlocked()
    {
        if (!Available) return;
        Task.Run(() =>
        {
            try
            {
                string current = PrivateCopy();
                foreach (var p in Process.GetProcessesByName("LockApp"))
                    using (p)
                    {
                        if (p.SessionId != Process.GetCurrentProcess().SessionId) continue;
                        var loaded = LoadedCopy(p);
                        bool stale = loaded != null && !string.Equals(loaded, current, StringComparison.OrdinalIgnoreCase);
                        // Özellik kapatıldıysa da: kilit ekranı bir sonraki kilitte Windows'un kendi haliyle açılsın
                        if (stale || loaded != null && !App.Config.MacLockScreen) p.Kill();
                    }
            }
            catch (Exception ex) { App.Log(ex); }
        });
    }

    static void Inject(int pid)
    {
        string dll = PrivateCopy();
        var path = System.Text.Encoding.Unicode.GetBytes(dll + "\0");
        IntPtr proc = OpenProcess(PROCESS_CREATE_THREAD | PROCESS_VM_OPERATION | PROCESS_VM_WRITE | PROCESS_VM_READ | PROCESS_QUERY_INFORMATION, false, pid);
        if (proc == IntPtr.Zero) { App.Log($"Kilit ekranı: LockApp açılamadı (hata {Marshal.GetLastWin32Error()})"); return; }
        IntPtr mem = IntPtr.Zero;
        try
        {
            mem = VirtualAllocEx(proc, IntPtr.Zero, (UIntPtr)path.Length, 0x3000, 0x04);
            if (mem == IntPtr.Zero || !WriteProcessMemory(proc, mem, path, (UIntPtr)path.Length, out _))
            { App.Log($"Kilit ekranı: bellek yazılamadı (hata {Marshal.GetLastWin32Error()})"); return; }
            IntPtr loadLibrary = GetProcAddress(Native.GetModuleHandle("kernel32.dll"), "LoadLibraryW");
            IntPtr thread = CreateRemoteThread(proc, IntPtr.Zero, UIntPtr.Zero, loadLibrary, mem, 0, out _);
            if (thread == IntPtr.Zero) { App.Log($"Kilit ekranı: yüklenemedi (hata {Marshal.GetLastWin32Error()})"); return; }
            // Askıdaki kilit ekranında iş parçacığı ancak kilitte çalışır: bitmeden yolu silme (yoksa bozuk okur)
            if (WaitForSingleObject(thread, 3000) != 0) mem = IntPtr.Zero;
            CloseHandle(thread);
        }
        finally
        {
            if (mem != IntPtr.Zero) VirtualFreeEx(proc, mem, UIntPtr.Zero, 0x8000);
            CloseHandle(proc);
        }
    }

    /// <summary>
    /// DLL'in içeriğe göre adlandırılmış kopyası (yüklendiği sürece dosya kilitli kalır; güncellemede asıl dosya
    /// değiştirilebilsin). Kilit ekranı korumalı (AppContainer) olduğu için kopyaya ve klasörüne
    /// "TÜM UYGULAMA PAKETLERİ" (S-1-15-2-1) okuma/çalıştırma izni verilir.
    /// </summary>
    static string PrivateCopy()
    {
        string src = Path.Combine(AppContext.BaseDirectory, DllName);
        var bytes = File.ReadAllBytes(src);
        string hash = Convert.ToHexString(SHA256.HashData(bytes))[..12];
        string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MacStyle", "lock");
        string dir = Path.Combine(root, hash);
        Directory.CreateDirectory(dir);
        string dst = Path.Combine(dir, DllName);
        if (!File.Exists(dst)) File.WriteAllBytes(dst, bytes);

        var packages = new SecurityIdentifier("S-1-15-2-1");
        foreach (var d in new[] { root, dir })
        {
            var di = new DirectoryInfo(d);
            var acl = di.GetAccessControl();
            acl.AddAccessRule(new FileSystemAccessRule(packages, FileSystemRights.ReadAndExecute,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            di.SetAccessControl(acl);
        }
        var fi = new FileInfo(dst);
        var facl = fi.GetAccessControl();
        facl.AddAccessRule(new FileSystemAccessRule(packages, FileSystemRights.ReadAndExecute, AccessControlType.Allow));
        fi.SetAccessControl(facl);

        // Eski sürümlerin kopyaları (yüklü değillerse) silinir
        foreach (var old in Directory.GetDirectories(root))
            if (!string.Equals(old, dir, StringComparison.OrdinalIgnoreCase))
                try { Directory.Delete(old, true); } catch { }
        return dst;
    }
}
