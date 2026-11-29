using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;

namespace MacStyle;

/// <summary>Güç modu, enerji tasarrufu ve pil ayrıntıları (sadece panel açılınca okunur).</summary>
internal static class PowerControl
{
    // ---------------------------------------------------------------- Güç modu (Ayarlar > Sistem > Güç'teki "Güç modu")
    public enum Mode { Efficiency, Balanced, Performance }

    static readonly Guid Efficiency = new("961cc777-2547-4f9d-8174-7d86181b8a7a");
    static readonly Guid Performance = new("ded574b5-45a0-4f42-8737-46345c09c238");

    [DllImport("powrprof.dll")] static extern uint PowerGetEffectiveOverlayScheme(out Guid id);
    [DllImport("powrprof.dll")] static extern uint PowerSetActiveOverlayScheme(Guid id);

    static Mode? cachedMode;
    /// <summary>Son bilinen güç modu (anında döner; Windows'a sorma işini bekletmez).</summary>
    public static Mode CurrentMode
    {
        get
        {
            if (cachedMode is { } m) { _ = Task.Run(() => cachedMode = GetMode()); return m; }
            return (cachedMode = GetMode()).Value;
        }
    }

    public static Mode GetMode()
    {
        try
        {
            if (PowerGetEffectiveOverlayScheme(out var g) != 0) return Mode.Balanced;
            return g == Efficiency ? Mode.Efficiency : g == Performance ? Mode.Performance : Mode.Balanced;
        }
        catch { return Mode.Balanced; }
    }

    public static bool SetMode(Mode m)
    {
        try
        {
            var g = m == Mode.Efficiency ? Efficiency : m == Mode.Performance ? Performance : Guid.Empty;
            bool ok = PowerSetActiveOverlayScheme(g) == 0;
            if (ok) cachedMode = m;
            return ok;
        }
        catch { return false; }
    }

    // ---------------------------------------------------------------- Enerji tasarrufu
    // ---------------------------------------------------------------- Enerji Tasarrufu
    // Windows 11 24H2+: Ayarlar'daki düğme, güç servisine bu WNF durumuna 1 (aç) / 0 (kapat) yazarak istekte
    // bulunur (SettingsHandlers_OneCore_BatterySaver.dll, RtlPublishWnfStateData). Belgelenmemiş: yazma işe
    // yaramazsa eski yönteme (pilde açılma eşiği) dönülür.
    const ulong WNF_PO_ENERGY_SAVER_STATE = 0x41C6013DA3BC3075;
    [DllImport("ntdll.dll")] static extern int RtlPublishWnfStateData(ulong name, IntPtr typeId, byte[] buffer, uint length, IntPtr scope);

    /// <summary>
    /// Gerçek durum. 24H2+'da WinRT EnergySaverStatus yanlış adlandırılmış (açıkken "Off" döner),
    /// GetSystemPowerStatus bayrağı hiç değişmez; doğru değer güç servisinin yazdığı EnergySaverState'tedir.
    /// </summary>
    public static bool EnergySaverOn
    {
        get
        {
            using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Power");
            if (k?.GetValue("EnergySaverState") is int state) return state == 1;
            return Windows.System.Power.PowerManager.EnergySaverStatus == Windows.System.Power.EnergySaverStatus.On;
        }
    }

    /// <summary>Enerji Tasarrufu'nu açar/kapatır; gerçekten değiştiyse true döner.</summary>
    public static bool SetEnergySaver(bool on)
    {
        try { RtlPublishWnfStateData(WNF_PO_ENERGY_SAVER_STATE, IntPtr.Zero, new byte[] { on ? (byte)1 : (byte)0, 0, 0, 0 }, 4, IntPtr.Zero); }
        catch (Exception ex) { App.Log(ex); }
        bool ok = WaitFor(on);
        if (!ok)
        {
            // Eski Windows sürümleri: pilde açılma eşiği %100 (hep açık) ya da varsayılan %20
            Run("powercfg", $"/setdcvalueindex SCHEME_CURRENT SUB_ENERGYSAVER ESBATTTHRESHOLD {(on ? 100 : 20)}");
            Run("powercfg", "/setactive SCHEME_CURRENT");
            ok = WaitFor(on);
        }
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(App.RefreshEnergySaver);
        return ok;
    }

    static bool WaitFor(bool on)
    {
        for (int i = 0; i < 8; i++)
        {
            Thread.Sleep(150);
            try { if (EnergySaverOn == on) return true; } catch { }
        }
        return false;
    }

    /// <summary>Windows'un Enerji Tasarrufu ayarları (son çare).</summary>
    public static void OpenEnergySaverSettings()
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:batterysaver") { UseShellExecute = true }); }
        catch (Exception ex) { App.Log(ex); }
    }

    static void Run(string exe, string args)
    {
        using var p = Process.Start(new ProcessStartInfo(exe, args) { CreateNoWindow = true, UseShellExecute = false });
        p?.WaitForExit(3000);
    }

    // ---------------------------------------------------------------- Pil ayrıntıları (WMI)
    public sealed record BatteryInfo(int? HealthPercent, int? Cycles, double? Watts, bool Charging);

    public static BatteryInfo ReadBattery()
    {
        int? design = null, full = null, cycles = null;
        double? watts = null; bool charging = false;
        try
        {
            var scope = new ManagementScope(@"root\wmi");
            foreach (ManagementObject o in new ManagementObjectSearcher(scope, new ObjectQuery("SELECT DesignedCapacity FROM BatteryStaticData")).Get())
                design = Convert.ToInt32(o["DesignedCapacity"]);
            foreach (ManagementObject o in new ManagementObjectSearcher(scope, new ObjectQuery("SELECT FullChargedCapacity FROM BatteryFullChargedCapacity")).Get())
                full = Convert.ToInt32(o["FullChargedCapacity"]);
            foreach (ManagementObject o in new ManagementObjectSearcher(scope, new ObjectQuery("SELECT CycleCount FROM BatteryCycleCount")).Get())
                cycles = Convert.ToInt32(o["CycleCount"]);
            foreach (ManagementObject o in new ManagementObjectSearcher(scope, new ObjectQuery("SELECT ChargeRate, DischargeRate, Charging FROM BatteryStatus")).Get())
            {
                charging = o["Charging"] is true;
                int rate = Convert.ToInt32(charging ? o["ChargeRate"] : o["DischargeRate"]);
                if (rate > 0) watts = rate / 1000.0;
            }
        }
        catch { }
        int? health = design > 0 && full > 0 ? Math.Min(100, (int)Math.Round(100.0 * full.Value / design.Value)) : null;
        return new BatteryInfo(health, cycles > 0 ? cycles : null, watts, charging);
    }

    // ---------------------------------------------------------------- Çok enerji kullanan uygulamalar
    /// <summary>
    /// Pencereli uygulamaların işlemci kullanımını kısa bir aralıkta ölçer (sadece panel açıkken bir kez).
    /// </summary>
    public static async Task<List<(string Name, string? Exe, double Percent)>> TopEnergyAppsAsync(int count = 3)
    {
        var groups = WindowTracker.Enumerate();
        var pids = new Dictionary<int, AppWindowGroup>();
        foreach (var g in groups)
            foreach (var h in g.Windows)
            {
                Native.GetWindowThreadProcessId(h, out var pid);
                pids.TryAdd((int)pid, g);
            }

        // Aynı uygulamanın yardımcı işlemleri (ör. Chrome sekmeleri) exe adına göre toplanır.
        static Dictionary<string, TimeSpan> Sample(IEnumerable<string> names)
        {
            var d = new Dictionary<string, TimeSpan>(StringComparer.OrdinalIgnoreCase);
            foreach (var n in names)
                foreach (var p in Process.GetProcessesByName(n))
                {
                    try { d[n] = d.GetValueOrDefault(n) + p.TotalProcessorTime; } catch { }
                    p.Dispose();
                }
            return d;
        }

        var exeNames = groups.Where(g => g.ExePath != null)
                             .Select(g => Path.GetFileNameWithoutExtension(g.ExePath!))
                             .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var before = await Task.Run(() => Sample(exeNames));
        var sw = Stopwatch.StartNew();
        await Task.Delay(1000);
        var after = await Task.Run(() => Sample(exeNames));
        double ms = sw.Elapsed.TotalMilliseconds * Environment.ProcessorCount;

        return exeNames
            .Select(n => (n, pct: (after.GetValueOrDefault(n) - before.GetValueOrDefault(n)).TotalMilliseconds / ms * 100))
            .Where(x => x.pct >= 1.0)
            .OrderByDescending(x => x.pct).Take(count)
            .Select(x =>
            {
                var g = groups.First(g => g.ExePath != null && string.Equals(Path.GetFileNameWithoutExtension(g.ExePath), x.n, StringComparison.OrdinalIgnoreCase));
                return (AppNames.For(g.Id, g.ExePath, g.Windows[0]), g.ExePath, x.pct);
            })
            .ToList();
    }
}
