using CommunityToolkit.Mvvm.ComponentModel;

namespace MauiApp1.Models;

/// <summary>
/// PageDto를 화면 바인딩용으로 감싼 뷰모델. 실제 렌더링(회전/크롭/밝기 반영)은
/// 서버가 하고, 클라이언트는 렌더링된 이미지를 URL로 요청만 한다.
/// </summary>
public partial class PdfPageViewModel : ObservableObject
{
    private readonly string _sessionId;
    private readonly string _apiBaseUrl;

    public PdfPageViewModel(PageDto dto, string sessionId, string apiBaseUrl)
    {
        _sessionId = sessionId;
        _apiBaseUrl = apiBaseUrl;
        Id = dto.Id;
        _displayIndex = dto.DisplayIndex;
        _rotation = dto.Rotation;
        _brightness = dto.Brightness;
        _contrast = dto.Contrast;
        _midtones = dto.Midtones;
        _autoExposure = dto.AutoExposure;
        _pageWidthPt = dto.PageWidthPt;
        _pageHeightPt = dto.PageHeightPt;
        _cacheBust = DateTime.UtcNow.Ticks;
    }

    public string Id { get; }

    [ObservableProperty]
    private int _displayIndex;

    [ObservableProperty]
    private int _rotation;

    [ObservableProperty]
    private double _brightness;

    [ObservableProperty]
    private double _contrast;

    [ObservableProperty]
    private double _midtones;

    [ObservableProperty]
    private bool _autoExposure;

    [ObservableProperty]
    private double _pageWidthPt;

    [ObservableProperty]
    private double _pageHeightPt;

    [ObservableProperty]
    private long _cacheBust;

    public string PageLabelText => $"{DisplayIndex}";

    // 목록용 썸네일 (작은 사이즈, 크롭 적용)
    public string ThumbnailUrl =>
        $"{_apiBaseUrl}/pdf/sessions/{_sessionId}/pages/{Id}/render?width=180&crop=true&t={CacheBust}";

    // 큰 미리보기 (크롭 반영 안 함 - 크롭 영역을 다시 조절할 수 있도록)
    public string PreviewUrl =>
        $"{_apiBaseUrl}/pdf/sessions/{_sessionId}/pages/{Id}/render?width=1000&crop=false&t={CacheBust}";

    partial void OnDisplayIndexChanged(int value) => OnPropertyChanged(nameof(PageLabelText));

    partial void OnCacheBustChanged(long value)
    {
        OnPropertyChanged(nameof(ThumbnailUrl));
        OnPropertyChanged(nameof(PreviewUrl));
    }

    /// <summary>서버에서 새로 렌더링된 결과를 받아오도록 이미지 URL의 캐시버스터를 갱신한다.</summary>
    public void BumpCacheBust() => CacheBust = DateTime.UtcNow.Ticks;

    public void ApplyServerState(PageDto dto)
    {
        DisplayIndex = dto.DisplayIndex;
        Rotation = dto.Rotation;
        Brightness = dto.Brightness;
        Contrast = dto.Contrast;
        Midtones = dto.Midtones;
        AutoExposure = dto.AutoExposure;
        PageWidthPt = dto.PageWidthPt;
        PageHeightPt = dto.PageHeightPt;
        BumpCacheBust();
    }
}
