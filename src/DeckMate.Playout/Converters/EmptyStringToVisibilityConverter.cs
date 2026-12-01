using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace DeckMate.Playout.Converters;

/// <summary>
/// Hides an element when the bound string is null/empty, using Visibility.Hidden rather than
/// Collapsed — the layout space stays reserved so every deck card is the same height whether or
/// not its optional line (e.g. Intro) is populated, instead of decks with an intro growing taller
/// than ones without.
/// </summary>
public class EmptyStringToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => string.IsNullOrEmpty(value as string) ? Visibility.Hidden : Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
