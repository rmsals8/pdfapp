using Microsoft.Maui.Graphics;

namespace MauiApp1.Views;

/// <summary>
/// 미리보기 이미지 위에 겹쳐서 그리는 오버레이용 Drawable.
/// 실제 자르기/잉크 합성은 서버가 처리하므로, 서버가 다시 그려준 이미지가 최종 결과이긴 하지만
/// PATCH 요청 + 이미지 재요청(네트워크 왕복)이 끝나기 전까지는 방금 그린 획이 화면에서
/// "잠깐이라도" 사라지면 안 된다. 그래서 이 오버레이는 두 가지를 함께 그린다:
///   1) CommittedStrokes: 이미 커밋(터치 종료)된 획들. 서버 응답을 기다리는 동안에도 계속 표시되어야
///      "그렸는데 반짝하고 사라짐" 문제가 생기지 않는다 (my-web/WpfApp1처럼 로컬에서도 즉시 그려주는
///      역할과 동일). 서버 이미지가 갱신되면 그 안에도 같은 잉크가 합성되어 있어 살짝 겹쳐 보일 수
///      있지만, 위치가 같으므로(정규화 좌표 동일 기준) 눈에 띄는 이질감은 없다.
///   2) LiveStrokePoints: 지금 손가락으로 드래그하며 그리는 중인, 아직 커밋 안 된 획.
/// 자르기 박스도 같은 방식(지금 드래그 중인 박스만 표시, 실제 자르기는 서버가 처리)으로 그린다.
/// 좌표는 전부 0~1 정규화 값으로 받아 GraphicsView의 실제 픽셀 크기에 맞춰 변환해서 그린다.
///
/// [중요] Image가 Aspect="AspectFit"이라 GraphicsView 전체 영역과 실제 이미지가 그려지는
/// 영역(letterbox를 뺀 안쪽)이 다를 수 있다. 0~1 정규화 좌표는 "실제 이미지 내용물" 기준이므로,
/// 여기서 그릴 때도 dirtyRect 전체가 아니라 ContentRect(내용물이 실제로 차지하는 픽셀 사각형)를
/// 기준으로 변환해야 한다. ContentRect를 세팅하지 않으면(기본값 null) 예전처럼 dirtyRect 전체를
/// 그대로 쓴다.
/// </summary>
public class PdfEditOverlayDrawable : IDrawable
{
    /// <summary>이미 커밋된 획 하나 (0~1 정규화 좌표, 색상, 페이지 너비 대비 굵기 비율).</summary>
    public record OverlayStroke(List<PointF> Points, Color Color, float ThicknessRatio);

    /// <summary>자르기 모드에서 드래그 중인 박스 (0~1 정규화, X/Y/Width/Height). null이면 표시 안 함.</summary>
    public RectF? CropBox { get; set; }

    /// <summary>
    /// 이미 커밋된(터치를 뗀) 획들. 서버 PATCH + 이미지 재로딩이 끝나기 전에도 화면에서
    /// 사라지지 않도록 유지되는 로컬 표시용 목록이다. SelectedPage.InkStrokes와 동기화된다.
    /// </summary>
    public List<OverlayStroke> CommittedStrokes { get; set; } = new();

    /// <summary>그리기 모드에서 지금 그리는 중인(아직 커밋 안 된) 획의 점들 (0~1 정규화).</summary>
    public List<PointF> LiveStrokePoints { get; set; } = new();

    public Color InkColor { get; set; } = Colors.Black;

    /// <summary>페이지 너비 대비 굵기 비율. 실제 픽셀 굵기로 변환할 때 사용한다.</summary>
    public float InkThicknessRatio { get; set; } = 0.006f;

    /// <summary>
    /// GraphicsView 픽셀 좌표계 안에서 실제 이미지(레터박스 뺀 안쪽)가 차지하는 영역.
    /// null이면 GraphicsView 전체(dirtyRect)를 그대로 내용물 영역으로 간주한다.
    /// </summary>
    public RectF? ContentRect { get; set; }

    private static void DrawHandle(ICanvas canvas, float cx, float cy, float size)
    {
        var half = size / 2f;
        canvas.FillRectangle(cx - half, cy - half, size, size);
        canvas.DrawRectangle(cx - half, cy - half, size, size);
    }

    private static void DrawStroke(ICanvas canvas, RectF content, IReadOnlyList<PointF> pts, Color color, float thicknessRatio)
    {
        if (pts.Count < 2) return;

        canvas.StrokeColor = color;
        canvas.StrokeSize = Math.Max(1f, thicknessRatio * content.Width);
        canvas.StrokeLineCap = LineCap.Round;
        canvas.StrokeLineJoin = LineJoin.Round;

        var path = new PathF();
        var first = pts[0];
        path.MoveTo(content.X + first.X * content.Width, content.Y + first.Y * content.Height);

        for (var i = 1; i < pts.Count; i++)
        {
            var p = pts[i];
            path.LineTo(content.X + p.X * content.Width, content.Y + p.Y * content.Height);
        }

        canvas.DrawPath(path);
    }

    public void Draw(ICanvas canvas, RectF dirtyRect)
    {
        var content = ContentRect ?? new RectF(0, 0, dirtyRect.Width, dirtyRect.Height);

        if (CropBox is { } box)
        {
            var x = content.X + box.X * content.Width;
            var y = content.Y + box.Y * content.Height;
            var w = box.Width * content.Width;
            var h = box.Height * content.Height;

            // 밖쪽 어두운 오버레이(크롭 영역 밖부를 어둠게 표시해서 지금 자르는 영역이 어디인지 한눈에 보이게 함)
            canvas.FillColor = Color.FromRgba(0, 0, 0, 90);
            canvas.FillRectangle(0, 0, dirtyRect.Width, y);
            canvas.FillRectangle(0, y + h, dirtyRect.Width, dirtyRect.Height - y - h);
            canvas.FillRectangle(0, y, x, h);
            canvas.FillRectangle(x + w, y, dirtyRect.Width - x - w, h);

            canvas.StrokeColor = Color.FromArgb("#1D6F82");
            canvas.StrokeSize = 2;
            canvas.DrawRectangle(x, y, w, h);

            // 모서리 핸들(조절점). 손가락으로 이 지점 근처를 잡으면 해당 방향으로만 크기가 조절된다
            // (드래그하면 새 박스가 생기는 게 아니라 기존 영역이 조절되는 구조).
            const float handleSize = 18f;
            canvas.FillColor = Colors.White;
            canvas.StrokeColor = Color.FromArgb("#1D6F82");
            canvas.StrokeSize = 2;
            DrawHandle(canvas, x, y, handleSize);
            DrawHandle(canvas, x + w, y, handleSize);
            DrawHandle(canvas, x, y + h, handleSize);
            DrawHandle(canvas, x + w, y + h, handleSize);
        }

        // 이미 커밋된 획들을 먼저 그린다 — 서버 이미지가 아직 로딩 중이어도 이 그림이 항상 보이므로
        // "그리고 손을 떼는 순간 사라짐" 현상이 생기지 않는다.
        foreach (var stroke in CommittedStrokes)
            DrawStroke(canvas, content, stroke.Points, stroke.Color, stroke.ThicknessRatio);

        // 지금 드래그로 그리는 중인 획을 그 위에 그린다.
        DrawStroke(canvas, content, LiveStrokePoints, InkColor, InkThicknessRatio);
    }
}
