using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace MacStyle;

public partial class CalendarWindow : Window
{
    DateTime month = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    static readonly CultureInfo Culture = CultureInfo.CurrentCulture;

    public CalendarWindow()
    {
        InitializeComponent();
        PopupPanel.Attach(this, Root);
        PopupPanel.OnOpen(this, () =>
        {
            var n = DateTime.Now;
            TodayText.Text = n.ToString("d MMMM yyyy, dddd", Culture);
            TimeText.Text = n.ToString("HH:mm", Culture);
            month = new(DateTime.Today.Year, DateTime.Today.Month, 1);
            Render();
        });

        var now = DateTime.Now;
        TodayText.Text = now.ToString("d MMMM yyyy, dddd", Culture);
        TimeText.Text = now.ToString("HH:mm", Culture);

        // Haftanın ilk günü kültüre göre (Türkiye: Pazartesi)
        var first = Culture.DateTimeFormat.FirstDayOfWeek;
        for (int i = 0; i < 7; i++)
        {
            var d = (DayOfWeek)(((int)first + i) % 7);
            var dn = new TextBlock
            {
                Text = Culture.DateTimeFormat.GetAbbreviatedDayName(d),
                HorizontalAlignment = HorizontalAlignment.Center,
                FontSize = 11,
            };
            dn.SetResourceReference(TextBlock.ForegroundProperty, "PanelSub");
            DayNames.Children.Add(dn);
        }
        Render();
    }

    void Render()
    {
        MonthText.Text = Culture.TextInfo.ToTitleCase(month.ToString("MMMM yyyy", Culture));
        Days.Children.Clear();
        int offset = ((int)month.DayOfWeek - (int)Culture.DateTimeFormat.FirstDayOfWeek + 7) % 7;
        var start = month.AddDays(-offset);
        for (int i = 0; i < 42; i++)
        {
            var day = start.AddDays(i);
            bool inMonth = day.Month == month.Month;
            bool today = day == DateTime.Today;
            var cell = new Grid { Height = 30 };
            if (today)
                cell.Children.Add(new Ellipse { Width = 26, Height = 26, Fill = new SolidColorBrush(Color.FromRgb(0xFF, 0x3B, 0x30)) });
            var tb = new TextBlock
            {
                Text = day.Day.ToString(Culture),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                FontWeight = today ? FontWeights.SemiBold : FontWeights.Normal,
                Opacity = inMonth ? (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday && !today ? 0.6 : 1) : 0.3,
            };
            if (today) tb.Foreground = Brushes.White;
            else tb.SetResourceReference(TextBlock.ForegroundProperty, "PanelFg");
            cell.Children.Add(tb);
            Days.Children.Add(cell);
        }
    }

    void Prev_Click(object sender, RoutedEventArgs e) { month = month.AddMonths(-1); Render(); }
    void Next_Click(object sender, RoutedEventArgs e) { month = month.AddMonths(1); Render(); }
    void Today_Click(object sender, RoutedEventArgs e) { month = new(DateTime.Today.Year, DateTime.Today.Month, 1); Render(); }

    void Notifications_Click(object sender, RoutedEventArgs e)
    {
        MenuBarWindow.Instance?.OpenNotificationCenter();
    }
}
