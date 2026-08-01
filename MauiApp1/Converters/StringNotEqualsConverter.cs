using System.Globalization;

namespace MauiApp1.Converters;

/// <summary>바인딩된 문자열이 ConverterParameter와 다르면 true. StringEqualsConverter의 반대.</summary>
public class StringNotEqualsConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        !(value is string s && parameter is string p && string.Equals(s, p, StringComparison.Ordinal));

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
