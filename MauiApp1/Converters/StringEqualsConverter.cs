using System.Globalization;

namespace MauiApp1.Converters;

/// <summary>바인딩된 문자열이 ConverterParameter와 같으면 true. 편집 모드 버튼/옵션 표시 여부 판단에 사용.</summary>
public class StringEqualsConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string s && parameter is string p && string.Equals(s, p, StringComparison.Ordinal);

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
