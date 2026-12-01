using System.Globalization;
using System.Windows.Data;

namespace DeckMate.Playout.Converters;

/// <summary>Scales a 0-1 level value to a pixel height for the waveform bar display.</summary>
public class LevelToHeightConverter : IValueConverter
{
    public double MaxHeight { get; set; } = 60;

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is double level ? Math.Max(2, level * MaxHeight) : 2.0;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
