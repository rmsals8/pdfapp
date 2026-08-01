using System.Collections.ObjectModel;
using System.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MauiApp1.Models;
using MauiApp1.Services;

namespace MauiApp1.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private readonly PdfApiService _api;
    private string? _sessionId;
    private CancellationTokenSource? _cts;

    public MainViewModel(PdfApiService api)
    {
        _api = api;
    }

    [ObservableProperty]
    private ObservableCollection<PdfPageViewModel> _pages = new();

    [ObservableProperty]
    private PdfPageViewModel? _selectedPage;

    [ObservableProperty]
    private bool _hasDocument;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _statusText = string.Empty;

    [ObservableProperty]
    private double _progressValue;

    [ObservableProperty]
    private int _rangeFrom = 1;

    [ObservableProperty]
    private int _rangeTo = 1;

    [ObservableProperty]
    private string _errorText = string.Empty;

    // ---- 자르기/서명·그리기/지우개 편집 상태 (my-web PdfEditor.vue의 editMode/inkColor/inkThicknessRatio 대응) ----
    [ObservableProperty]
    private string _editMode = "crop"; // "crop" | "draw" | "erase"

    [ObservableProperty]
    private string _inkColor = "#000000";

    [ObservableProperty]
    private double _inkThicknessRatio = 0.006; // 페이지 너비 대비 비율

    private bool _eraseBusy;

    // 같은 페이지에 대한 PATCH 요청을 한 번에 하나씩만 서버로 보내기 위한 잠금.
    // 멀티터치 오탐 등으로 여러 요청이 겹치면(레이스 컨디션) 나중 응답이 먼저 그린 획을
    // 통째로 덮어써버리는 문제가 있었는데, 이 잠금으로 요청을 줄 세워서 막는다.
    private readonly SemaphoreSlim _patchLock = new(1, 1);

    private async Task<PageDto?> PatchPageAsync(string pageId, UpdatePageRequest request)
    {
        if (_sessionId is null) return null;
        await _patchLock.WaitAsync();
        try
        {
            return await _api.UpdatePageAsync(_sessionId, pageId, request);
        }
        finally
        {
            _patchLock.Release();
        }
    }

    public bool IsNotBusy => !IsBusy;
    partial void OnIsBusyChanged(bool value) => OnPropertyChanged(nameof(IsNotBusy));

    partial void OnSelectedPageChanged(PdfPageViewModel? value)
    {
        if (value != null)
        {
            RangeFrom = value.DisplayIndex;
        }

        // 페이지를 바꾸면 편집 모드는 항상 자르기로 되돌린다 (Vue의 selectPage()와 동일 정책).
        EditMode = "crop";
    }

    // ---- PDF 열기 (새 세션 생성) ----
    [RelayCommand]
    private async Task OpenPdfAsync()
    {
        if (IsBusy) return;

        try
        {
            var file = await FilePicker.Default.PickAsync(new PickOptions
            {
                PickerTitle = "PDF 파일 선택",
                FileTypes = FilePickerFileType.Pdf,
            });

            if (file == null) return;

            IsBusy = true;
            ErrorText = string.Empty;
            StatusText = "업로드 중...";

            await using var stream = await file.OpenReadAsync();
            var session = await _api.CreateSessionAsync(stream, file.FileName);

            _sessionId = session.SessionId;
            Pages = new ObservableCollection<PdfPageViewModel>(
                session.Pages.Select(p => new PdfPageViewModel(p, _sessionId, _api)));

            HasDocument = Pages.Count > 0;
            SelectedPage = Pages.FirstOrDefault();
            RangeFrom = 1;
            RangeTo = Pages.Count;
        }
        catch (Exception ex)
        {
            ErrorText = $"PDF를 여는 중 오류가 발생했습니다: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
            StatusText = string.Empty;
        }
    }

    // ---- 페이지/PDF 삽입 (선택한 페이지 뒤에 삽입) ----
    [RelayCommand]
    private async Task InsertAsync()
    {
        if (!HasDocument || IsBusy || _sessionId is null) return;

        try
        {
            var file = await FilePicker.Default.PickAsync(new PickOptions { PickerTitle = "삽입할 파일 선택" });
            if (file == null) return;

            IsBusy = true;
            StatusText = "삽입 중...";
            ErrorText = string.Empty;

            var afterIndex = SelectedPage?.DisplayIndex;

            await using var stream = await file.OpenReadAsync();
            var session = await _api.InsertFileAsync(_sessionId, stream, file.FileName, afterIndex);

            RebuildPagesFrom(session);
        }
        catch (Exception ex)
        {
            ErrorText = $"삽입 중 오류가 발생했습니다: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
            StatusText = string.Empty;
        }
    }

    [RelayCommand]
    private async Task RotateLeftAsync() => await RotateAsync(-90);

    [RelayCommand]
    private async Task RotateRightAsync() => await RotateAsync(90);

    private async Task RotateAsync(int delta)
    {
        if (SelectedPage is null || _sessionId is null || IsBusy) return;

        try
        {
            var updated = await PatchPageAsync(SelectedPage.Id, new UpdatePageRequest { RotateBy = delta });
            // 서버가 회전 시 InkStrokes를 자동으로 비워서 내려주므로, 여기서도 화면의 잉크 목록이 함께 비워진다
            // (WpfApp1과 동일한 "회전하면 서명/그리기 초기화" 정책).
            if (updated != null) SelectedPage.ApplyServerState(updated);
        }
        catch (Exception ex)
        {
            ErrorText = $"회전 중 오류가 발생했습니다: {ex.Message}";
        }
    }

    // ---- 밝기/대비/중간톤 슬라이더가 조작을 마쳤을 때(DragCompleted) 호출 ----
    [RelayCommand]
    private async Task ApplyAdjustmentsAsync()
    {
        if (SelectedPage is null || _sessionId is null || IsBusy) return;

        try
        {
            var updated = await PatchPageAsync(SelectedPage.Id, new UpdatePageRequest
            {
                Brightness = SelectedPage.Brightness,
                Contrast = SelectedPage.Contrast,
                Midtones = SelectedPage.Midtones,
            });
            if (updated != null) SelectedPage.ApplyServerState(updated);
        }
        catch (Exception ex)
        {
            ErrorText = $"보정 적용 중 오류가 발생했습니다: {ex.Message}";
        }
    }

    // Switch는 IsToggled로 SelectedPage.AutoExposure에 이미 TwoWay 바인딩되어 있어
    // 이 커맨드가 호출되는 시점엔 로컬 값이 이미 새 상태로 바뀌어 있다. 그대로 서버에 반영한다.
    [RelayCommand]
    private async Task ToggleAutoExposureAsync()
    {
        if (SelectedPage is null || _sessionId is null || IsBusy) return;

        try
        {
            var updated = await PatchPageAsync(SelectedPage.Id,
                new UpdatePageRequest { AutoExposure = SelectedPage.AutoExposure });
            if (updated != null) SelectedPage.ApplyServerState(updated);
        }
        catch (Exception ex)
        {
            ErrorText = $"자동 노출 적용 중 오류가 발생했습니다: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task DeletePageAsync()
    {
        if (SelectedPage is null || _sessionId is null || IsBusy) return;
        if (Pages.Count <= 1)
        {
            ErrorText = "마지막 페이지는 삭제할 수 없습니다.";
            return;
        }

        try
        {
            var session = await _api.DeletePageAsync(_sessionId, SelectedPage.Id);
            RebuildPagesFrom(session);
        }
        catch (Exception ex)
        {
            ErrorText = $"삭제 중 오류가 발생했습니다: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task DeleteRangeAsync()
    {
        if (_sessionId is null || IsBusy) return;
        if (!ValidateRange(out var from, out var to)) return;

        try
        {
            var session = await _api.DeletePageRangeAsync(_sessionId, from, to);
            RebuildPagesFrom(session);
        }
        catch (Exception ex)
        {
            ErrorText = $"범위 삭제 중 오류가 발생했습니다: {ex.Message}";
        }
    }

    // ---- 순서 이동 (위/아래로) — MAUI 크로스플랫폼 드래그앤드롭 대신 버튼으로 구현 ----
    [RelayCommand]
    private async Task MoveUpAsync() => await MoveAsync(-1);

    [RelayCommand]
    private async Task MoveDownAsync() => await MoveAsync(1);

    private async Task MoveAsync(int delta)
    {
        if (SelectedPage is null || _sessionId is null || IsBusy) return;

        var index = Pages.IndexOf(SelectedPage);
        var newIndex = index + delta;
        if (index < 0 || newIndex < 0 || newIndex >= Pages.Count) return;

        Pages.Move(index, newIndex);
        RenumberLocal();

        try
        {
            var session = await _api.ReorderPagesAsync(_sessionId, Pages.Select(p => p.Id).ToList());
            RebuildPagesFrom(session, keepSelectedId: SelectedPage.Id);
        }
        catch (Exception ex)
        {
            ErrorText = $"순서 변경 중 오류가 발생했습니다: {ex.Message}";
        }
    }

    // ---- 내보내기 (전체 또는 선택 범위) 후 공유 시트로 저장/공유 ----
    // RelayCommand<bool>는 XAML CommandParameter(문자열)와 타입이 안 맞아 바인딩이 깨지므로
    // 파라미터 없는 커맨드 두 개로 분리한다.
    [RelayCommand]
    private Task ExportWholeAsync() => ExportInternalAsync(wholeDocument: true);

    [RelayCommand]
    private Task ExportRangeAsync() => ExportInternalAsync(wholeDocument: false);

    private async Task ExportInternalAsync(bool wholeDocument)
    {
        if (_sessionId is null || IsBusy) return;

        int? from = null, to = null;
        if (!wholeDocument)
        {
            if (!ValidateRange(out var f, out var t)) return;
            from = f;
            to = t;
        }

        _cts = new CancellationTokenSource();
        IsBusy = true;
        ErrorText = string.Empty;
        ProgressValue = 0;
        StatusText = "내보내는 중...";

        try
        {
            var bytes = await _api.ExportWithProgressAsync(_sessionId, (completed, total) =>
            {
                StatusText = $"내보내는 중... ({completed}/{total})";
                ProgressValue = total > 0 ? (double)completed / total : 0;
            }, from, to, _cts.Token);

            var fileName = wholeDocument ? "export.pdf" : $"export_{from}-{to}.pdf";
            var path = Path.Combine(FileSystem.CacheDirectory, fileName);
            await File.WriteAllBytesAsync(path, bytes);

            await Share.Default.RequestAsync(new ShareFileRequest
            {
                Title = "PDF 저장/공유",
                File = new ShareFile(path),
            });
        }
        catch (OperationCanceledException)
        {
            // 사용자 취소
        }
        catch (Exception ex)
        {
            ErrorText = $"내보내기 중 오류가 발생했습니다: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
            StatusText = string.Empty;
            _cts?.Dispose();
            _cts = null;
        }
    }

    [RelayCommand]
    private void CancelExport() => _cts?.Cancel();

    // ---- 편집 모드 전환 (자르기/서명·그리기/지우개) ----
    [RelayCommand]
    private void SetMode(string mode)
    {
        EditMode = mode;
    }

    [RelayCommand]
    private void SetInkColor(string color)
    {
        InkColor = color;
    }

    // ---- 자르기 초기화 버튼 ----
    [RelayCommand]
    private async Task ResetCropAsync()
    {
        if (SelectedPage is null || _sessionId is null || IsBusy) return;

        try
        {
            var updated = await PatchPageAsync(SelectedPage.Id, new UpdatePageRequest
            {
                CropX = 0,
                CropY = 0,
                CropWidth = 1,
                CropHeight = 1,
            });
            if (updated != null) SelectedPage.ApplyServerState(updated);
        }
        catch (Exception ex)
        {
            ErrorText = $"자르기 초기화 중 오류가 발생했습니다: {ex.Message}";
        }
    }

    // ---- 서명/그리기 전체 지우기 버튼 ----
    [RelayCommand]
    private async Task ClearInkAsync()
    {
        if (SelectedPage is null || _sessionId is null || IsBusy) return;

        try
        {
            var updated = await PatchPageAsync(SelectedPage.Id, new UpdatePageRequest
            {
                InkStrokes = new List<InkStrokeDto>(),
            });
            if (updated != null) SelectedPage.ApplyServerState(updated);
        }
        catch (Exception ex)
        {
            ErrorText = $"서명/그림 지우기 중 오류가 발생했습니다: {ex.Message}";
        }
    }

    // ---- 자르기 영역 확정 (코드비하인드의 GraphicsView 터치 종료 이벤트에서 호출) ----
    // x, y, width, height는 모두 0~1 정규화 좌표 (my-web CropOverlay 드래그 결과와 동일한 의미).
    public async Task CommitCropAsync(double x, double y, double width, double height)
    {
        if (SelectedPage is null || _sessionId is null || IsBusy) return;
        if (width < 0.02 || height < 0.02) return; // 너무 작은 영역은 무시 (웹/WPF와 동일 정책)

        try
        {
            var updated = await PatchPageAsync(SelectedPage.Id, new UpdatePageRequest
            {
                CropX = x,
                CropY = y,
                CropWidth = width,
                CropHeight = height,
            });
            if (updated != null) SelectedPage.ApplyServerState(updated);
        }
        catch (Exception ex)
        {
            ErrorText = $"자르기 적용 중 오류가 발생했습니다: {ex.Message}";
        }
    }

    // ---- 서명/그리기 한 획 확정 (손가락을 뗐을 때 코드비하인드에서 호출) ----
    public async Task CommitStrokeAsync(List<InkPointDto> points)
    {
        if (SelectedPage is null || _sessionId is null) return;
        if (points.Count < 2) return;

        var page = SelectedPage;
        var newStroke = new InkStrokeDto
        {
            Points = points,
            Color = InkColor,
            ThicknessRatio = InkThicknessRatio,
        };

        // 낙관적 반영: 서버 응답을 기다리는 동안에도 방금 그린 획이 화면에서 사라지지 않도록
        // 먼저 로컬 목록에 추가한다 (이게 없으면 PATCH 응답이 오기 전까지 화면에서 획이 사라진 것처럼 보임).
        page.InkStrokes.Add(newStroke);

        try
        {
            // PatchPageAsync 내부의 잠금이 같은 페이지에 대한 이전 요청(회전/크롭/다른 획 등)이
            // 끝날 때까지 기다렸다가 보내므로, 여기서는 보낼 시점의 최신 전체 목록을 다시 읽어 보낸다.
            var updated = await PatchPageAsync(page.Id, new UpdatePageRequest
            {
                InkStrokes = page.InkStrokes.ToList(),
            });
            if (updated != null && page == SelectedPage) page.ApplyServerState(updated);
        }
        catch (Exception ex)
        {
            // 실패하면 낙관적으로 추가했던 획을 되돌린다.
            page.InkStrokes.Remove(newStroke);
            ErrorText = $"서명/그리기 적용 중 오류가 발생했습니다: {ex.Message}";
        }
    }

    // ---- 지우개: 터치 지점 근처를 지나는 획을 통째로 제거 (Vue의 eraseAt과 동일한 반경 0.025 정책) ----
    public async Task EraseAtAsync(double x, double y)
    {
        if (SelectedPage is null || _sessionId is null || _eraseBusy) return;

        const double threshold = 0.025;
        var page = SelectedPage;
        var strokes = page.InkStrokes;
        var remaining = strokes
            .Where(s => !s.Points.Any(pt => Distance(pt.X, pt.Y, x, y) < threshold))
            .ToList();

        if (remaining.Count == strokes.Count) return; // 지울 획이 없으면 서버 호출 생략

        _eraseBusy = true;
        try
        {
            var updated = await PatchPageAsync(page.Id, new UpdatePageRequest
            {
                InkStrokes = remaining,
            });
            if (updated != null && page == SelectedPage) page.ApplyServerState(updated);
        }
        catch (Exception ex)
        {
            ErrorText = $"지우개 적용 중 오류가 발생했습니다: {ex.Message}";
        }
        finally
        {
            _eraseBusy = false;
        }
    }

    private static double Distance(double x1, double y1, double x2, double y2)
    {
        var dx = x1 - x2;
        var dy = y1 - y2;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private bool ValidateRange(out int from, out int to)
    {
        from = RangeFrom;
        to = RangeTo;

        if (from < 1 || to < from || to > Pages.Count)
        {
            ErrorText = "범위가 올바르지 않습니다.";
            return false;
        }

        ErrorText = string.Empty;
        return true;
    }

    private void RebuildPagesFrom(SessionDto session, string? keepSelectedId = null)
    {
        var selectedId = keepSelectedId ?? SelectedPage?.Id;

        Pages = new ObservableCollection<PdfPageViewModel>(
            session.Pages.Select(p => new PdfPageViewModel(p, _sessionId!, _api)));

        HasDocument = Pages.Count > 0;
        SelectedPage = Pages.FirstOrDefault(p => p.Id == selectedId) ?? Pages.FirstOrDefault();
        RangeTo = Pages.Count;
        if (RangeFrom > Pages.Count) RangeFrom = Math.Max(1, Pages.Count);
    }

    private void RenumberLocal()
    {
        for (var i = 0; i < Pages.Count; i++)
            Pages[i].DisplayIndex = i + 1;
    }
}
