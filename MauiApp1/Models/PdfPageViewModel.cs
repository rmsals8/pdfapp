using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using MauiApp1.Services;

namespace MauiApp1.Models;

/// <summary>
/// PageDto를 화면 바인딩용으로 감싼 뷰모델. 실제 렌더링(회전/크롭/밝기/잉크 합성)은
/// 서버가 하고, 클라이언트는 렌더링된 이미지를 받아온다.
///
/// [중요] 예전에는 ThumbnailUrl/PreviewUrl 문자열을 Image.Source에 그대로 바인딩했다.
/// 이 방식은 요청이 실패(세션 만료, 서버 오류, 네트워크 문제 등)해도 MAUI가 그냥 조용히
/// 빈 화면만 보여줄 뿐 앱 코드에는 실패 사실이 전혀 전달되지 않아서, "왜 안 그려지는지"를
/// 전혀 알 수 없었다. 지금은 HttpClient로 직접 바이트를 받아와서, 실패하면 상태코드/메시지를
/// ImageLoadError에 담아 화면에 노출한다.
/// </summary>
public partial class PdfPageViewModel : ObservableObject
{
    private readonly string _sessionId;
    private readonly PdfApiService _api;
    private int _refreshToken; // 오래된(느린) 요청의 응답이 나중에 도착해 최신 상태를 덮어쓰는 것을 막는 가드

    public PdfPageViewModel(PageDto dto, string sessionId, PdfApiService api)
    {
        _sessionId = sessionId;
        _api = api;
        Id = dto.Id;
        _displayIndex = dto.DisplayIndex;
        _rotation = dto.Rotation;
        _cropX = dto.CropX;
        _cropY = dto.CropY;
        _cropWidth = dto.CropWidth;
        _cropHeight = dto.CropHeight;
        _brightness = dto.Brightness;
        _contrast = dto.Contrast;
        _midtones = dto.Midtones;
        _autoExposure = dto.AutoExposure;
        _pageWidthPt = dto.PageWidthPt;
        _pageHeightPt = dto.PageHeightPt;
        _inkStrokes = new ObservableCollection<InkStrokeDto>(dto.InkStrokes);
        _ = RefreshImagesAsync();
    }

    public string Id { get; }

    [ObservableProperty]
    private int _displayIndex;

    [ObservableProperty]
    private int _rotation;

    [ObservableProperty]
    private double _cropX;

    [ObservableProperty]
    private double _cropY;

    [ObservableProperty]
    private double _cropWidth = 1;

    [ObservableProperty]
    private double _cropHeight = 1;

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

    // 지우개 판정(가까운 획 찾기)과 새 획 이어붙이기에만 사용한다.
    // 화면에는 서버가 이미 합성해서 렌더링한 이미지가 그대로 보이므로 이 값 자체를 직접 그리지는 않는다.
    [ObservableProperty]
    private ObservableCollection<InkStrokeDto> _inkStrokes;

    /// <summary>목록용 썸네일 이미지 (작은 사이즈, 크롭 적용). 로딩 실패 시 이전 값이 그대로 유지된다.</summary>
    [ObservableProperty]
    private ImageSource? _thumbnailImage;

    /// <summary>큰 미리보기 이미지 (크롭 반영 안 함 - 크롭 영역을 다시 조절할 수 있도록).</summary>
    [ObservableProperty]
    private ImageSource? _previewImage;

    /// <summary>
    /// 이미지를 새로 받아오다가 실패하면 그 사유(HTTP 상태코드 포함)가 여기 담긴다.
    /// 화면(미리보기 영역)에 그대로 노출해서 "왜 안 보이는지"를 추측하지 않고 바로 알 수 있게 한다.
    /// </summary>
    [ObservableProperty]
    private string _imageLoadError = string.Empty;

    public string PageLabelText => $"{DisplayIndex}";

    partial void OnDisplayIndexChanged(int value) => OnPropertyChanged(nameof(PageLabelText));

    /// <summary>
    /// 서버에서 현재 상태(회전/크롭/밝기/잉크 등이 반영된) 미리보기+썸네일 이미지를 다시 받아온다.
    /// 회전/크롭/보정/서명·그리기 등 서버 상태가 바뀔 때마다(ApplyServerState) 호출된다.
    /// 요청이 겹치는 경우(연속으로 여러 번 획을 그리는 등) _refreshToken으로 가장 최신 요청의
    /// 결과만 반영하고, 먼저 시작했지만 늦게 끝난 응답은 버린다(오래된 이미지가 새 이미지를 덮어쓰는 것 방지).
    /// </summary>
    public async Task RefreshImagesAsync()
    {
        var token = ++_refreshToken;
        try
        {
            var previewBytes = await _api.RenderPageBytesAsync(_sessionId, Id, 1000, false);
            if (token != _refreshToken) return;
            PreviewImage = ImageSource.FromStream(() => new MemoryStream(previewBytes));

            var thumbBytes = await _api.RenderPageBytesAsync(_sessionId, Id, 180, true);
            if (token != _refreshToken) return;
            ThumbnailImage = ImageSource.FromStream(() => new MemoryStream(thumbBytes));

            ImageLoadError = string.Empty;
        }
        catch (Exception ex)
        {
            // 실패해도 ThumbnailImage/PreviewImage는 건드리지 않는다 - 이전에 성공적으로 받아온
            // 이미지가 있다면 그게 계속 화면에 남아있는 편이 완전히 빈 화면보다 낫다.
            if (token == _refreshToken)
                ImageLoadError = $"미리보기를 불러오지 못했습니다: {ex.Message}";
        }
    }

    public void ApplyServerState(PageDto dto)
    {
        DisplayIndex = dto.DisplayIndex;
        Rotation = dto.Rotation;
        CropX = dto.CropX;
        CropY = dto.CropY;
        CropWidth = dto.CropWidth;
        CropHeight = dto.CropHeight;
        Brightness = dto.Brightness;
        Contrast = dto.Contrast;
        Midtones = dto.Midtones;
        AutoExposure = dto.AutoExposure;
        PageWidthPt = dto.PageWidthPt;
        PageHeightPt = dto.PageHeightPt;
        InkStrokes = new ObservableCollection<InkStrokeDto>(dto.InkStrokes);
        _ = RefreshImagesAsync();
    }
}
