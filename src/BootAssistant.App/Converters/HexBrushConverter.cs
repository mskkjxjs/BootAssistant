using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace BootAssistant.App.Converters;

public sealed class HexBrushConverter : IValueConverter
{
    public static HexBrushConverter Instance { get; } = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is string hex && !string.IsNullOrWhiteSpace(hex))
        {
            if (Color.TryParse(hex, out Color color))
            {
                if (parameter is string alphaParam && byte.TryParse(alphaParam, out byte alpha))
                {
                    color = Color.FromArgb(alpha, color.R, color.G, color.B);
                }

                return new SolidColorBrush(color);
            }
        }

        return Brushes.Gray;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
