using System.ComponentModel;
using MauiApp1.Models;
using MauiApp1.ViewModels;
using Microsoft.Maui.Graphics;

namespace MauiApp1.Views;

public partial class MainPage : ContentPage
{
    private readonly MainViewModel _viewModel;
    private readonly PdfEditOverlayDrawable _overlay = new();

    // GraphicsView의 실제 픽셀 크기 (letterbox를 포함한 캔버스 전체 크기).
    private double _canvasWidth = 1;
    private double _canvasHeight = 1;

    // Image(Aspect="AspectFit")가 실제로 내용물을 그리는 영역(letterbox 뺀 안쪽), 캔버스 픽셀 좌표계 기준.
    // 0~1 정규화 좌표(서버로 보내는 좌표, 오버레이가 그리는 기준)는 전부 이 사각형을 기준으로 계산한다.
    // 캔버스 크기와 페이지 가로세로 비율이 다르면 위아래 또는 좌우로 빈 여백(letterbox)이 생기는데,
    // 예전 코드는 이 여백을 빼지 않고 캔버스 전체 크기로 정규화해서 "그린 위치와 실제 반영되는 위치가
    // 어긋나 보이거나 화면 밖으로 밀려서 그린 게 안 보이는 것처럼" 느껴지는 버그가 있었다.
    private RectF _contentRect = new(0, 0, 1, 1);

    // 현재 구독 중인 SelectedPage. Rotation이 바뀌면(회전) 페이지의 가로세로 비율이 바뀌어
    // ContentRect도 다시 계산해야 하므로, 개별 페이지의 PropertyChanged를 직접 구독한다.
    private PdfPageViewModel? _subscribedPage;

    // ---- 자르기: "새 박스 그리기"가 아니라 "기존 박스의 핸들을 잡고 조절"하는 구조 ----
    // null이면 아무 핸들도 안 잡은 상태 = 터치를 무시한다 (빈 곳을 눌러도 새 영역이 생기지 않음).
    private string? _activeCropHandle;
    private PointF _cropDragStart;
    private RectF _cropBoxAtDragStart;
    private const float MinCropSize = 0.05f;
    private const double HandleHitRadiusPx = 26; // 손가락으로 핸들을 잡을 때의 히트 반경(픽셀)

    // ---- 서명/그리기 드래그 상태 ----
    private bool _isDrawing;
    private readonly List<InkPointDto> _liveStrokePoints = new();

    // ---- 지우개: 드래그 중 과도하게 많은 PATCH가 겹치지 않도록 이전 호출이 끝날 때까지 다음 호출을 건너뜀 ----
    private bool _eraseCallInFlight;

    // ---- 핀치줌 상태 ----
    // GraphicsView가 모든 활성 터치를 e.Touches 배열로 주기 때문에, 별도의 PinchGestureRecognizer 대신
    // 이 배열 안에서 손가락이 2개 이상인 경우를 직접 감지해서 확대/축소를 처리한다.
    // (PinchGestureRecognizer를 GraphicsView와 같은 영역에 같이 걸면 터치를 서로 가로채는 충돌이 있어서
    //  같은 이벤트 소스 안에서 분기하는 쪽이 안정적이다.)
    private bool _isPinching;
    private double _pinchStartDistance;
    private double _pinchStartScale;
    private double _currentScale = 1;

    public MainPage(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;
        EditCanvas.Drawable = _overlay;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    // Slider의 DragCompleted는 이벤트라 커맨드 바인딩이 안 되므로 코드비하인드에서 연결한다.
    private async void OnAdjustmentDragCompleted(object? sender, EventArgs e)
    {
        if (_viewModel.ApplyAdjustmentsCommand.CanExecute(null))
            await _viewModel.ApplyAdjustmentsCommand.ExecuteAsync(null);
    }

    private async void OnAutoExposureToggled(object? sender, ToggledEventArgs e)
    {
        if (_viewModel.ToggleAutoExposureCommand.CanExecute(null))
            await _viewModel.ToggleAutoExposureCommand.ExecuteAsync(null);
    }

    // 선택된 페이지가 바뀌거나 편집 모드가 바뀌면 드래그/그리기 상태를 초기화하고,
    // 자르기 모드라면 현재 페이지의 저장된 크롭 값으로 오버레이 박스를 다시 맞춘다.
    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.SelectedPage))
        {
            ResetInteractionState();
            SubscribeToSelectedPage();
            UpdateContentRect();
            SyncCropBoxFromModel();
            SyncInkStrokesFromModel();
            EditCanvas.Invalidate();
        }
        else if (e.PropertyName == nameof(MainViewModel.EditMode))
        {
            ResetInteractionState();
            if (_viewModel.EditMode == "crop")
                SyncCropBoxFromModel();
            else
                _overlay.CropBox = null;
            EditCanvas.Invalidate();
        }
    }

    // SelectedPage 자체(Rotation 등)가 바뀌면 ContentRect(이미지 실제 표시 영역)를 다시 계산해야
    // 좌표 매핑이 어긋나지 않는다. 예전에는 이 구독이 없어서 회전 직후 letterbox 비율이 바뀌었는데도
    // ContentRect가 갱신되지 않아 "회전 후 그리면 엉뚱한 곳에 그려지거나 안 그려지는" 문제가 있었다.
    private void SubscribeToSelectedPage()
    {
        if (_subscribedPage != null)
            _subscribedPage.PropertyChanged -= OnSelectedPagePropertyChanged;

        _subscribedPage = _viewModel.SelectedPage;

        if (_subscribedPage != null)
            _subscribedPage.PropertyChanged += OnSelectedPagePropertyChanged;
    }

    private void OnSelectedPagePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PdfPageViewModel.Rotation) ||
            e.PropertyName == nameof(PdfPageViewModel.PageWidthPt) ||
            e.PropertyName == nameof(PdfPageViewModel.PageHeightPt))
        {
            UpdateContentRect();
            EditCanvas.Invalidate();
        }

        // 서버 응답으로 InkStrokes 자체가 통째로 교체될 때(회전으로 초기화, 지우개/서명지우기 성공,
        // 그리기 커밋 성공 등) 오버레이의 "이미 커밋된 획" 목록도 최신 상태로 다시 맞춘다.
        if (e.PropertyName == nameof(PdfPageViewModel.InkStrokes))
        {
            SyncInkStrokesFromModel();
            EditCanvas.Invalidate();
        }
    }

    private void ResetInteractionState()
    {
        _activeCropHandle = null;
        _isDrawing = false;
        _isPinching = false;
        _liveStrokePoints.Clear();
        _overlay.LiveStrokePoints = new List<PointF>();
    }

    // 오버레이가 보여주는 크롭 박스를 SelectedPage의 서버 저장값(CropX/Y/Width/Height)에 맞춘다.
    // "자르기 초기화" 버튼 등으로 서버 값이 바뀐 뒤에도 호출해서 화면과 어긋나지 않게 한다.
    private void SyncCropBoxFromModel()
    {
        var p = _viewModel.SelectedPage;
        _overlay.CropBox = p == null
            ? null
            : new RectF((float)p.CropX, (float)p.CropY, (float)p.CropWidth, (float)p.CropHeight);
    }

    // 오버레이가 보여주는 "이미 커밋된 획" 목록을 SelectedPage.InkStrokes(서버 확정값 또는
    // ViewModel의 낙관적 반영값)에 맞춰 다시 만든다. 이 목록은 서버 이미지가 아직 로딩 중이어도
    // 계속 화면에 그려지므로, 여기서 최신으로 맞춰두면 실패 시(되돌림 포함)에도 자동으로 반영된다.
    private void SyncInkStrokesFromModel()
    {
        var p = _viewModel.SelectedPage;
        if (p == null)
        {
            _overlay.CommittedStrokes = new List<PdfEditOverlayDrawable.OverlayStroke>();
            return;
        }

        _overlay.CommittedStrokes = p.InkStrokes.Select(s => new PdfEditOverlayDrawable.OverlayStroke(
            s.Points.Select(pt => new PointF((float)pt.X, (float)pt.Y)).ToList(),
            Color.FromArgb(s.Color),
            (float)s.ThicknessRatio)).ToList();
    }

    // 미리보기 영역의 실제 픽셀 크기를 기억해 둔다 (터치 좌표를 0~1로 정규화하는 데 사용).
    private void OnEditCanvasSizeChanged(object? sender, EventArgs e)
    {
        _canvasWidth = Math.Max(1, EditCanvas.Width);
        _canvasHeight = Math.Max(1, EditCanvas.Height);
        UpdateContentRect();
        EditCanvas.Invalidate();
    }

    // Image가 Aspect="AspectFit"으로 그려질 때 실제로 내용물이 차지하는 영역(letterbox 뺀 안쪽)을
    // 캔버스 픽셀 좌표계 기준으로 계산해서 _contentRect / _overlay.ContentRect에 반영한다.
    // 페이지의 가로세로 비율(PageWidthPt/PageHeightPt)을 모르면(문서를 아직 안 열었으면) 캔버스
    // 전체를 그대로 내용물 영역으로 취급한다.
    private void UpdateContentRect()
    {
        var page = _viewModel.SelectedPage;

        double pageW = page?.PageWidthPt ?? 0;
        double pageH = page?.PageHeightPt ?? 0;

        if (page == null || pageW <= 0 || pageH <= 0)
        {
            _contentRect = new RectF(0, 0, (float)_canvasWidth, (float)_canvasHeight);
            _overlay.ContentRect = _contentRect;
            return;
        }

        // 서버가 렌더링해서 내려주는 미리보기 이미지는 회전이 이미 적용된 상태이므로,
        // 90/270도 회전이면 가로세로가 뒤바뀐 비율로 화면에 표시된다.
        var rotation = ((page.Rotation % 360) + 360) % 360;
        if (rotation == 90 || rotation == 270)
            (pageW, pageH) = (pageH, pageW);

        var pageAspect = pageW / pageH;
        var canvasAspect = _canvasWidth / _canvasHeight;

        double contentW, contentH;
        if (canvasAspect > pageAspect)
        {
            // 캔버스가 페이지보다 옆으로 더 넓다 -> 좌우로 letterbox, 세로는 꽉 채움
            contentH = _canvasHeight;
            contentW = contentH * pageAspect;
        }
        else
        {
            // 캔버스가 페이지보다 위아래로 더 길다 -> 위아래로 letterbox, 가로는 꽉 채움
            contentW = _canvasWidth;
            contentH = contentW / pageAspect;
        }

        var offsetX = (_canvasWidth - contentW) / 2;
        var offsetY = (_canvasHeight - contentH) / 2;

        _contentRect = new RectF((float)offsetX, (float)offsetY, (float)contentW, (float)contentH);
        _overlay.ContentRect = _contentRect;
    }

    // ---- 터치 시작 ----
    private void OnCanvasStartInteraction(object? sender, TouchEventArgs e)
    {
        // 손가락이 2개 이상이면 핀치줌 시작. 자르기/그리기/지우개는 전부 무시한다.
        // (예전 버그: 이 체크가 없어서 두 번째 손가락이 닿는 순간 그게 새 크롭 드래그나
        //  그리기 터치로 오인되어 자르기가 잘리거나 짧은 획이 잘못 그려졌었다.)
        if (e.Touches.Length >= 2)
        {
            ResetInteractionState();
            EditCanvas.Invalidate();

            _isPinching = true;
            _pinchStartDistance = TouchDistance(e.Touches[0], e.Touches[1]);
            _pinchStartScale = _currentScale;
            return;
        }

        if (e.Touches.Length != 1) return; // 안전장치: 0개면 아무것도 안 함
        if (_isPinching) return; // 핀치 중 손가락 하나가 먼저 떨어진 잔여 이벤트는 무시

        var point = Normalize(e.Touches[0]);

        switch (_viewModel.EditMode)
        {
            case "crop":
                var box = _overlay.CropBox ?? new RectF(0, 0, 1, 1);
                _activeCropHandle = HitTestCropHandle(box, point);
                if (_activeCropHandle != null)
                {
                    _cropDragStart = point;
                    _cropBoxAtDragStart = box;
                }
                // 핸들이 아닌 빈 곳을 누르면 아무 반응 없음 — "드래그하면 잘림" 문제의 원인이었던
                // "터치 = 새 영역 생성"을 없애고, 반드시 핸들을 잡아야만 조절되도록 한다.
                break;

            case "draw":
                _isDrawing = true;
                _liveStrokePoints.Clear();
                _liveStrokePoints.Add(new InkPointDto { X = point.X, Y = point.Y });
                _overlay.LiveStrokePoints = new List<PointF> { point };
                _overlay.InkColor = Color.FromArgb(_viewModel.InkColor);
                _overlay.InkThicknessRatio = (float)_viewModel.InkThicknessRatio;
                EditCanvas.Invalidate();
                break;

            case "erase":
                _isDrawing = true;
                TryEraseAt(point);
                break;
        }
    }

    // ---- 터치 이동 ----
    private void OnCanvasDragInteraction(object? sender, TouchEventArgs e)
    {
        if (_isPinching)
        {
            if (e.Touches.Length < 2) return; // 손가락 하나가 떨어진 과도기 프레임은 무시
            var newDistance = TouchDistance(e.Touches[0], e.Touches[1]);
            if (_pinchStartDistance > 1)
            {
                var scale = _pinchStartScale * (newDistance / _pinchStartDistance);
                _currentScale = Math.Clamp(scale, 1.0, 4.0);
                PreviewContainer.Scale = _currentScale;
            }
            return;
        }

        if (e.Touches.Length != 1) return; // 두 번째 손가락이 닿으면 자르기/그리기는 즉시 무시(핀치로 넘어감은 Start에서 처리)

        var point = Normalize(e.Touches[0]);

        switch (_viewModel.EditMode)
        {
            case "crop":
                if (_activeCropHandle == null) return;
                UpdateCropBoxForHandle(point);
                EditCanvas.Invalidate();
                break;

            case "draw":
                if (!_isDrawing) return;
                _liveStrokePoints.Add(new InkPointDto { X = point.X, Y = point.Y });
                _overlay.LiveStrokePoints.Add(point);
                EditCanvas.Invalidate();
                break;

            case "erase":
                if (!_isDrawing) return;
                TryEraseAt(point);
                break;
        }
    }

    // ---- 터치 종료 ----
    private async void OnCanvasEndInteraction(object? sender, TouchEventArgs e)
    {
        if (_isPinching)
        {
            if (e.Touches.Length < 2) _isPinching = false;
            return;
        }

        switch (_viewModel.EditMode)
        {
            case "crop":
                if (_activeCropHandle == null) return;
                _activeCropHandle = null;
                var box = _overlay.CropBox;
                // 크롭 모드에서는 박스를 지우지 않고 계속 보여준다 (조절 UI가 항상 떠 있어야
                // 다음 제스처에서도 어느 핸들을 잡을지 알 수 있음). 손을 뗀 시점에만 서버로 전송.
                if (box is { } b)
                    await _viewModel.CommitCropAsync(b.X, b.Y, b.Width, b.Height);
                break;

            case "draw":
                if (!_isDrawing) return;
                _isDrawing = false;
                var points = new List<InkPointDto>(_liveStrokePoints);
                _liveStrokePoints.Clear();
                _overlay.LiveStrokePoints = new List<PointF>();

                if (points.Count >= 2)
                {
                    // [핵심 수정] 라이브 획을 지우자마자 곧바로 PATCH+이미지 재로딩을 기다리면,
                    // 그 사이(네트워크 왕복 시간 동안) 화면에는 아무 획도 안 보이는 공백이 생긴다 —
                    // 이게 "그리고 손을 떼는 순간 반짝하고 사라진다"의 진짜 원인이었다.
                    // 여기서 그린 획을 CommittedStrokes에 낙관적으로 즉시 추가해서, 서버 응답을
                    // 기다리는 동안에도 화면에서 사라지지 않고 계속 보이도록 한다.
                    var overlayStroke = new PdfEditOverlayDrawable.OverlayStroke(
                        points.Select(p => new PointF((float)p.X, (float)p.Y)).ToList(),
                        Color.FromArgb(_viewModel.InkColor),
                        (float)_viewModel.InkThicknessRatio);
                    _overlay.CommittedStrokes = new List<PdfEditOverlayDrawable.OverlayStroke>(_overlay.CommittedStrokes) { overlayStroke };
                    EditCanvas.Invalidate();

                    await _viewModel.CommitStrokeAsync(points);

                    // 성공/실패 어느 쪽이든 ViewModel이 SelectedPage.InkStrokes를 최신 상태로
                    // 맞춰두므로(성공: 서버 확정값, 실패: 되돌린 값), 그 값으로 다시 동기화해서
                    // 방금 낙관적으로 추가했던 임시 획을 정확한 최종 상태로 교체한다.
                    SyncInkStrokesFromModel();
                    EditCanvas.Invalidate();
                }
                else
                {
                    EditCanvas.Invalidate();
                }
                break;

            case "erase":
                _isDrawing = false;
                break;
        }
    }

    // 지우개 호출이 이미 진행 중이면 건너뛴다 — 드래그 중 프레임마다 쏘면 PATCH가 쌓여서
    // 응답 순서가 뒤바뀌는(늦게 도착한 옛 상태가 방금 지운 결과를 덮어쓰는) 문제가 생길 수 있다.
    private async void TryEraseAt(PointF point)
    {
        if (_eraseCallInFlight) return;
        _eraseCallInFlight = true;
        try
        {
            await _viewModel.EraseAtAsync(point.X, point.Y);
        }
        finally
        {
            _eraseCallInFlight = false;
        }
    }

    // ---- 크롭 핸들 히트 테스트: 네 모서리 중 하나에 가까우면 그 핸들, 박스 내부면 "move", 아니면 null ----
    private string? HitTestCropHandle(RectF box, PointF p)
    {
        var hx = (float)(HandleHitRadiusPx / _contentRect.Width);
        var hy = (float)(HandleHitRadiusPx / _contentRect.Height);

        bool Near(float ax, float ay) => Math.Abs(p.X - ax) <= hx && Math.Abs(p.Y - ay) <= hy;

        if (Near(box.X, box.Y)) return "tl";
        if (Near(box.X + box.Width, box.Y)) return "tr";
        if (Near(box.X, box.Y + box.Height)) return "bl";
        if (Near(box.X + box.Width, box.Y + box.Height)) return "br";

        if (p.X >= box.X && p.X <= box.X + box.Width && p.Y >= box.Y && p.Y <= box.Y + box.Height)
            return "move";

        return null;
    }

    // 잡은 핸들에 따라 기존 크롭 박스를 "조절"한다 (새로 만드는 게 아니라 변형).
    private void UpdateCropBoxForHandle(PointF point)
    {
        var dx = point.X - _cropDragStart.X;
        var dy = point.Y - _cropDragStart.Y;
        var b = _cropBoxAtDragStart;

        float nx = b.X, ny = b.Y, nw = b.Width, nh = b.Height;

        switch (_activeCropHandle)
        {
            case "move":
                nx = Math.Clamp(b.X + dx, 0, 1 - b.Width);
                ny = Math.Clamp(b.Y + dy, 0, 1 - b.Height);
                break;

            case "tl":
                nx = Math.Clamp(b.X + dx, 0, b.X + b.Width - MinCropSize);
                ny = Math.Clamp(b.Y + dy, 0, b.Y + b.Height - MinCropSize);
                nw = b.X + b.Width - nx;
                nh = b.Y + b.Height - ny;
                break;

            case "tr":
                ny = Math.Clamp(b.Y + dy, 0, b.Y + b.Height - MinCropSize);
                nw = Math.Clamp(b.Width + dx, MinCropSize, 1 - b.X);
                nh = b.Y + b.Height - ny;
                break;

            case "bl":
                nx = Math.Clamp(b.X + dx, 0, b.X + b.Width - MinCropSize);
                nw = b.X + b.Width - nx;
                nh = Math.Clamp(b.Height + dy, MinCropSize, 1 - b.Y);
                break;

            case "br":
                nw = Math.Clamp(b.Width + dx, MinCropSize, 1 - b.X);
                nh = Math.Clamp(b.Height + dy, MinCropSize, 1 - b.Y);
                break;
        }

        _overlay.CropBox = new RectF(nx, ny, nw, nh);
    }

    // GraphicsView가 주는 좌표(캔버스 전체 기준 픽셀)를, 실제 이미지 내용물 영역(_contentRect) 기준
    // 0~1 정규화 좌표로 바꾼다. 서버가 이해하는 좌표계(레터박스를 뺀 페이지 자체 기준)와 동일하다.
    // (예전에는 _canvasWidth/_canvasHeight로 나눠서 letterbox 여백까지 포함해 정규화했기 때문에,
    //  자르기는 그린 것과 자기 일관성이 있어 괜찮아 보였지만 그리기/서명은 서버가 이해하는 좌표계와
    //  어긋나 "그려도 반영 안 되거나 화면 밖으로 밀려서 사라진 것처럼" 보이는 근본 원인이었다.)
    private PointF Normalize(PointF point)
    {
        var x = (float)Math.Clamp((point.X - _contentRect.X) / _contentRect.Width, 0, 1);
        var y = (float)Math.Clamp((point.Y - _contentRect.Y) / _contentRect.Height, 0, 1);
        return new PointF(x, y);
    }

    private static double TouchDistance(PointF a, PointF b)
    {
        var dx = a.X - b.X;
        var dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }
}
