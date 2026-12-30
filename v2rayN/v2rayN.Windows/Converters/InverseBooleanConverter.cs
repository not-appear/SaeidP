namespace v2rayN.Converters;

/// <summary>
/// SaeidP Sp3: null-safe inverse boolean converter. The old one cast the value
/// straight to bool (InvalidCastException for a null/empty binding value) and
/// threw when the target was not bool, which a binding evaluation surfaced as
/// a dialog-closing error.
/// </summary>
[ValueConversion(typeof(bool), typeof(bool))]
public class InverseBooleanConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var flag = value is true;
        if (targetType == typeof(bool) || targetType == typeof(bool?))
        {
            return !flag;
        }
        return (!flag).ToString();
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is bool flag)
        {
            return !flag;
        }
        if (value is string text && bool.TryParse(text, out var parsed))
        {
            return !parsed;
        }
        return null;
    }
}
