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
}
