using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;

namespace Bellow.Controls;

public class IsConverter : IValueConverter {
    public static readonly IsConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) {
        return string.Equals(value?.ToString(), parameter?.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) {
        if(value is not true || parameter == null) {
            return BindingOperations.DoNothing;
        }

        if(targetType.IsEnum) {
            return Enum.Parse(targetType, parameter.ToString()!, true);
        }

        return parameter.ToString();
    }
}

public static class BoolConverters {
    public static readonly IValueConverter Weight = new FuncValueConverter<bool, Avalonia.Media.FontWeight>(b => b ? Avalonia.Media.FontWeight.SemiBold : Avalonia.Media.FontWeight.Normal);
}
