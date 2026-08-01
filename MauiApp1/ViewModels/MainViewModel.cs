using System.Collections.ObjectModel;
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

    public bool IsNotBusy => !IsBusy;
    partial void OnIsBusyChanged(bool value) => OnPropertyChanged(nameof(IsNotBusy));

    partial void OnSelectedPageChanged(PdfPageViewModel? value)
    {
        if (value != null)
        {
            RangeFrom = value.DisplayIndex;
        }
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
                session.Pages.Select(p => new PdfPageViewModel(p, _sessionId, ApiConfig.BaseUrl)));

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
            var updated = await _api.UpdatePageAsync(_sessionId, SelectedPage.Id,
                new UpdatePageRequest { RotateBy = delta });
            SelectedPage.ApplyServerState(updated);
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
            var updated = await _api.UpdatePageAsync(_sessionId, SelectedPage.Id, new UpdatePageRequest
            {
                Brightness = SelectedPage.Brightness,
                Contrast = SelectedPage.Contrast,
                Midtones = SelectedPage.Midtones,
            });
            SelectedPage.ApplyServerState(updated);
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
            var updated = await _api.UpdatePageAsync(_sessionId, SelectedPage.Id,
                new UpdatePageRequest { AutoExposure = SelectedPage.AutoExposure });
            SelectedPage.ApplyServerState(updated);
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
            session.Pages.Select(p => new PdfPageViewModel(p, _sessionId!, ApiConfig.BaseUrl)));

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
