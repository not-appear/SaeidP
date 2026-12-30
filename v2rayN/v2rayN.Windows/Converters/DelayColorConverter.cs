using System.Windows.Media;

namespace v2rayN.Converters;

/// <summary>
/// SaeidP Sp3: delay text colour for the profile grid. Null-safe (a virtualized
/// row without a data item passed null and value.ToString() threw), frozen
/// brushes, and the AMOLED Emerald palette: muted red for no answer,
/// emerald for a fast reply, amber for slower, rose for slow.
/// </summary>
public class DelayColorConverter : IValueConverter
{
    private static readonly Brush NoAnswer = Frozen(0xFB, 0x71, 0x85);
    private static readonly Brush Fast = Frozen(0x34, 0xD3, 0x99);
    private static readonly Brush Medium = Frozen(0xFB, 0xBF, 0x24);
    private static readonly Brush Slow = Frozen(0xF5, 0x9E, 0x0B);

    private static Brush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    public object Convert(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
    {
        var text = value?.ToString();
        var delay = text.IsNullOrEmpty() ? 0 : text.ToInt();

        return delay switch
        {
            <= 0 => NoAnswer,
            <= 500 => Fast,
            <= 1000 => Medium,
            _ => Slow,
        };
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
    {
        return null;
    }
}
