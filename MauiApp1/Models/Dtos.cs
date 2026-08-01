namespace MauiApp1.Models;

// 백엔드 backend.Models.Dtos.PageDto 와 1:1 대응 (System.Text.Json 기본 camelCase 직렬화 기준)
public class PageDto
{
    public string Id { get; set; } = string.Empty;
    public int DisplayIndex { get; set; }
    public string SourceType { get; set; } = string.Empty;
    public int Rotation { get; set; }
    public double CropX { get; set; }
    public double CropY { get; set; }
    public double CropWidth { get; set; } = 1;
    public double CropHeight { get; set; } = 1;
    public double Brightness { get; set; }
    public double Contrast { get; set; }
    public double Midtones { get; set; }
    public bool AutoExposure { get; set; }
    public double PageWidthPt { get; set; }
    public double PageHeightPt { get; set; }

    // 서명/그리기 획 목록. 서버가 렌더링 이미지에 직접 합성해서 내려주므로,
    // 클라이언트는 "지우개로 어떤 획을 지울지 판정"하고 "새 획을 기존 목록에 이어붙일 때"만 이 값을 사용한다.
    public List<InkStrokeDto> InkStrokes { get; set; } = new();
}

public class SessionDto
{
    public string SessionId { get; set; } = string.Empty;
    public List<PageDto> Pages { get; set; } = new();
    public int MaxPages { get; set; }
}

public class ExportProgressDto
{
    public int Completed { get; set; }
    public int Total { get; set; }
    public string Status { get; set; } = string.Empty; // Running / Done / Error
    public string? Error { get; set; }
}

// PATCH 요청 바디. 널인 필드는 서버에서 "변경 안 함"으로 처리됨.
public class UpdatePageRequest
{
    public int? Rotation { get; set; }
    public int? RotateBy { get; set; }
    public double? CropX { get; set; }
    public double? CropY { get; set; }
    public double? CropWidth { get; set; }
    public double? CropHeight { get; set; }
    public double? Brightness { get; set; }
    public double? Contrast { get; set; }
    public double? Midtones { get; set; }
    public bool? AutoExposure { get; set; }

    // 널이면 "변경 안 함", 값이 있으면(빈 리스트 포함) 서버가 전체 목록을 통째로 교체한다.
    // 회전(RotateBy/Rotation)을 같이 보내면 서버가 알아서 잉크를 비우므로, 회전 요청에는 이 값을 넣지 않는다.
    public List<InkStrokeDto>? InkStrokes { get; set; }
}

// 서명/그리기 한 획의 점. 0~1로 정규화된 좌표(회전은 적용, 크롭은 미적용 상태의 페이지 기준 좌표계).
public class InkPointDto
{
    public double X { get; set; }
    public double Y { get; set; }
}

// 서명/그리기 한 획. WpfApp1 / my-web(PdfEditor.vue)과 동일하게
// 색상(#RRGGBB 또는 #AARRGGBB)과 페이지 너비 대비 굵기 비율(ThicknessRatio)을 함께 저장한다.
public class InkStrokeDto
{
    public List<InkPointDto> Points { get; set; } = new();
    public string Color { get; set; } = "#FF000000";
    public double ThicknessRatio { get; set; } = 0.004;
}
