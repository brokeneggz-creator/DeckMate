using System.Globalization;
using System.Windows.Data;

namespace DeckMate.Playout.Converters;

public class DurationMsToTimeConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is int ms ? TimeSpan.FromMilliseconds(ms).ToString(@"mm\:ss") : "";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
