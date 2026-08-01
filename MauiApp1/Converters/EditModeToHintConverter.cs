using System.Globalization;

namespace MauiApp1.Converters;

/// <summary>편집 모드 문자열("crop"/"draw"/"erase")을 화면 안내 문구로 바꿔준다. Vue의 hint 텍스트와 동일한 문구.</summary>
public class EditModeToHintConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value as string switch
        {
            "draw" => "미리보기 위에 손가락으로 그어서 서명이나 그림을 그리세요.",
            "erase" => "지우고 싶은 획 근처를 터치(드래그)하면 해당 획이 지워져요.",
            _ => "미리보기 위를 손가락으로 드래그해 자를 영역을 선택하세요.",
        };

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
