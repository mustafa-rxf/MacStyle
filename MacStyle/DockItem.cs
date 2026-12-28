using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace MacStyle;

public sealed class DockItem : INotifyPropertyChanged
{
    string name = "";
    ImageSource? icon;
    bool isRunning;

    public string Name { get => name; set => Set(ref name, value); }
    public ImageSource? Icon { get => icon; set => Set(ref icon, value); }
    public bool IsRunning { get => isRunning; set => Set(ref isRunning, value); }

    /// <summary>Çalışan pencereleri eşleştirmek için: exe yolu veya "aumid:...".</summary>
    public string? Id { get; set; }
    public string? ExePath { get; set; }
    /// <summary>Tıklanınca açılacak hedef.</summary>
    public string? Launch { get; set; }
    /// <summary>Özel simge dosyası (varsa).</summary>
    public string? IconFile { get; set; }
    public bool IsPinned { get; set; }
    public bool IsTrash { get; init; }
    /// <summary>Dock'un başındaki Launchpad düğmesi (uygulama değil).</summary>
    public bool IsLaunchpad { get; init; }
    /// <summary>Çöp kutusunun yanındaki İndirilenler yığını.</summary>
    public bool IsDownloads { get; init; }
    public List<IntPtr> Windows { get; } = new();

    string? badge;
    double progress;
    bool attention;
    /// <summary>Okunmamış sayısı (pencere başlığından), yoksa null.</summary>
    public string? Badge { get => badge; set { Set(ref badge, value); Raise(nameof(HasBadge)); } }
    public bool HasBadge => !string.IsNullOrEmpty(badge);
    public bool HasProgress => progress > 0;
    /// <summary>0..1 ilerleme (pencere başlığından), yoksa 0.</summary>
    public double Progress { get => progress; set { Set(ref progress, value); Raise(nameof(HasProgress)); } }
    /// <summary>Uygulama dikkat istiyor (görev çubuğunda yanıp sönecekti).</summary>
    public bool Attention { get => attention; set => Set(ref attention, value); }

    public event PropertyChangedEventHandler? PropertyChanged;

    void Raise(string prop) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));

    void Set<T>(ref T field, T value, [CallerMemberName] string? prop = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
    }
}
