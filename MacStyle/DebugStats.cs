using System.Collections.Concurrent;
using System.Windows.Threading;

namespace MacStyle;

/// <summary>
/// Sadece MACSTYLE_DEBUG=1 ortam değişkeni varken çalışır: hangi olayın ne sıklıkla
/// uygulamayı uyandırdığını sayar ve 30 sn'de bir stats.log'a yazar. Normal kullanımda hiçbir şey yapmaz.
/// </summary>
internal static class DebugStats
{
    public static readonly bool Enabled = Environment.GetEnvironmentVariable("MACSTYLE_DEBUG") == "1";
    static readonly ConcurrentDictionary<string, int> counts = new();
    static DispatcherTimer? timer;

    public static void Hit(string name)
    {
        if (Enabled) counts.AddOrUpdate(name, 1, (_, v) => v + 1);
    }

    public static void Start()
    {
        if (!Enabled) return;
        timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        timer.Tick += (_, _) =>
        {
            var lines = counts.OrderByDescending(k => k.Value).Select(k => $"  {k.Key}: {k.Value}");
            File.AppendAllText(Path.Combine(Config.Dir, "stats.log"), $"[{DateTime.Now:T}]\n{string.Join("\n", lines)}\n");
            counts.Clear();
        };
        timer.Start();
    }
}
