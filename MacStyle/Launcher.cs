using System.Diagnostics;

namespace MacStyle;

/// <summary>Uygulama, kısayol, klasör veya URI açar (Launchpad ve Bildirim Merkezi ortak kullanır).</summary>
internal static class Launcher
{
    public static void Start(string? target)
    {
        if (string.IsNullOrEmpty(target)) return;
        try
        {
            if (target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
                Process.Start(new ProcessStartInfo("explorer.exe", target) { UseShellExecute = true });
            else
            {
                var psi = new ProcessStartInfo(target) { UseShellExecute = true };
                if (File.Exists(target)) psi.WorkingDirectory = Path.GetDirectoryName(target);
                Process.Start(psi);
            }
        }
        catch (Exception ex) { App.Log(ex); }
    }
}
