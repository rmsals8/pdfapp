using System.Net.Http.Json;
using System.Text.Json;
using MauiApp1.Models;

namespace MauiApp1.Services;

/// <summary>
/// 백엔드 PdfController(/api/pdf/...)와 통신하는 얇은 API 레이어.
/// 프론트엔드 웹의 src/api/pdfApi.js 와 동일한 엔드포인트를 그대로 호출한다.
/// trial_id 쿠키는 HttpClient에 연결된 CookieContainer(HttpClientHandler)가 자동으로 처리한다
/// (MauiProgram.cs에서 등록).
/// </summary>
public class PdfApiService
{
    private readonly HttpClient _http;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public PdfApiService(HttpClient http)
    {
        _http = http;
    }

    public async Task<SessionDto> CreateSessionAsync(Stream fileStream, string fileName, CancellationToken ct = default)
    {
        using var content = new MultipartFormDataContent();
        using var streamContent = new StreamContent(fileStream);
        content.Add(streamContent, "file", fileName);

        var res = await _http.PostAsync("pdf/sessions", content, ct);
        return await ReadJsonOrThrowAsync<SessionDto>(res, ct);
    }

    public async Task<SessionDto> InsertFileAsync(string sessionId, Stream fileStream, string fileName, int? afterDisplayIndex, CancellationToken ct = default)
    {
        using var content = new MultipartFormDataContent();
        using var streamContent = new StreamContent(fileStream);
        content.Add(streamContent, "file", fileName);

        var query = afterDisplayIndex.HasValue ? $"?afterDisplayIndex={afterDisplayIndex}" : string.Empty;
        var res = await _http.PostAsync($"pdf/sessions/{sessionId}/insert{query}", content, ct);
        return await ReadJsonOrThrowAsync<SessionDto>(res, ct);
    }

    public async Task<PageDto> UpdatePageAsync(string sessionId, string pageId, UpdatePageRequest patch, CancellationToken ct = default)
    {
        var res = await _http.PatchAsJsonAsync($"pdf/sessions/{sessionId}/pages/{pageId}", patch, JsonOptions, ct);
        return await ReadJsonOrThrowAsync<PageDto>(res, ct);
    }

    public async Task<SessionDto> DeletePageAsync(string sessionId, string pageId, CancellationToken ct = default)
    {
        var res = await _http.DeleteAsync($"pdf/sessions/{sessionId}/pages/{pageId}", ct);
        return await ReadJsonOrThrowAsync<SessionDto>(res, ct);
    }

    public async Task<SessionDto> DeletePageRangeAsync(string sessionId, int fromDisplayIndex, int toDisplayIndex, CancellationToken ct = default)
    {
        var res = await _http.DeleteAsync(
            $"pdf/sessions/{sessionId}/pages/range?fromDisplayIndex={fromDisplayIndex}&toDisplayIndex={toDisplayIndex}", ct);
        return await ReadJsonOrThrowAsync<SessionDto>(res, ct);
    }

    public async Task<SessionDto> ReorderPagesAsync(string sessionId, List<string> orderedPageIds, CancellationToken ct = default)
    {
        var res = await _http.PostAsJsonAsync($"pdf/sessions/{sessionId}/reorder", new { orderedPageIds }, JsonOptions, ct);
        return await ReadJsonOrThrowAsync<SessionDto>(res, ct);
    }

    public string RenderPageUrl(string sessionId, string pageId, int width, bool crop, long cacheBust) =>
        $"{ApiConfig.BaseUrl}/pdf/sessions/{sessionId}/pages/{pageId}/render?width={width}&crop={crop}&t={cacheBust}";

    /// <summary>
    /// 렌더된 페이지 이미지를 바이트로 직접 받아온다(Image.Source에 URL을 바인딩해두고 요청이
    /// 실패해도 앱이 그 사실을 전혀 모르는 이전과 달리, 여기서 직접 상태코드/예외를 확인해 화면에
    /// 노출할 수 있게 한다). 실패 시 HttpRequestException을 던진다(ThrowIfNotSuccessAsync).
    /// </summary>
    public async Task<byte[]> RenderPageBytesAsync(string sessionId, string pageId, int width, bool crop, CancellationToken ct = default)
    {
        var res = await _http.GetAsync($"pdf/sessions/{sessionId}/pages/{pageId}/render?width={width}&crop={crop}", ct);
        await ThrowIfNotSuccessAsync(res, ct);
        return await res.Content.ReadAsByteArrayAsync(ct);
    }

    public async Task<int> StartExportAsync(string sessionId, int? fromDisplayIndex, int? toDisplayIndex, CancellationToken ct = default)
    {
        var query = fromDisplayIndex.HasValue || toDisplayIndex.HasValue
            ? $"?fromDisplayIndex={fromDisplayIndex}&toDisplayIndex={toDisplayIndex}"
            : string.Empty;

        var res = await _http.PostAsync($"pdf/sessions/{sessionId}/export/start{query}", null, ct);
        var json = await ReadJsonOrThrowAsync<JsonElement>(res, ct);
        return json.GetProperty("total").GetInt32();
    }

    public async Task<ExportProgressDto> GetExportProgressAsync(string sessionId, CancellationToken ct = default)
    {
        var res = await _http.GetAsync($"pdf/sessions/{sessionId}/export/progress", ct);
        return await ReadJsonOrThrowAsync<ExportProgressDto>(res, ct);
    }

    public async Task<byte[]> DownloadExportResultAsync(string sessionId, CancellationToken ct = default)
    {
        var res = await _http.GetAsync($"pdf/sessions/{sessionId}/export/result", ct);
        await ThrowIfNotSuccessAsync(res, ct);
        return await res.Content.ReadAsByteArrayAsync(ct);
    }

    /// <summary>
    /// 내보내기 시작 -> 완료될 때까지 진행률 폴링 -> 결과 바이트 반환.
    /// onProgress(completed, total)로 진행 상황을 콜백으로 알려준다.
    /// </summary>
    public async Task<byte[]> ExportWithProgressAsync(
        string sessionId,
        Action<int, int>? onProgress,
        int? fromDisplayIndex,
        int? toDisplayIndex,
        CancellationToken ct = default)
    {
        var total = await StartExportAsync(sessionId, fromDisplayIndex, toDisplayIndex, ct);
        onProgress?.Invoke(0, total);

        while (true)
        {
            ct.ThrowIfCancellationRequested();
            await Task.Delay(300, ct);
            var progress = await GetExportProgressAsync(sessionId, ct);
            onProgress?.Invoke(progress.Completed, progress.Total);

            if (progress.Status == "Done")
                return await DownloadExportResultAsync(sessionId, ct);

            if (progress.Status == "Error")
                throw new InvalidOperationException(progress.Error ?? "내보내기 중 오류가 발생했습니다.");
        }
    }

    private static async Task<T> ReadJsonOrThrowAsync<T>(HttpResponseMessage res, CancellationToken ct)
    {
        await ThrowIfNotSuccessAsync(res, ct);
        var result = await res.Content.ReadFromJsonAsync<T>(JsonOptions, ct);
        return result ?? throw new InvalidOperationException("서버 응답을 해석할 수 없습니다.");
    }

    private static async Task ThrowIfNotSuccessAsync(HttpResponseMessage res, CancellationToken ct)
    {
        if (res.IsSuccessStatusCode) return;

        var message = $"요청 실패 ({(int)res.StatusCode})";
        try
        {
            var body = await res.Content.ReadFromJsonAsync<JsonElement>(JsonOptions, ct);
            if (body.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String)
                message = m.GetString() ?? message;
        }
        catch
        {
            // 응답 바디가 JSON이 아닐 수 있음
        }

        throw new HttpRequestException(message, null, res.StatusCode);
    }
}
