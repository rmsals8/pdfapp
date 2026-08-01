namespace MauiApp1.Services;

/// <summary>
/// Resources/Raw/.env 파일(MauiAsset로 앱에 번들됨)을 읽어 KEY=VALUE 쌍을 제공한다.
/// 백엔드 주소처럼 자주 바뀌는 값을 코드 수정 없이 .env 파일만 바꿔서 관리하기 위함.
/// (모바일 앱 특성상 값을 바꾸면 다시 빌드/배포는 필요하지만, 소스 코드에 하드코딩하지 않아도 된다.)
/// </summary>
public static class EnvConfig
{
    private static readonly Dictionary<string, string> Values = new(StringComparer.OrdinalIgnoreCase);
    private static bool _loaded;
    private static readonly object Lock = new();

    private static void EnsureLoaded()
    {
        if (_loaded) return;

        lock (Lock)
        {
            if (_loaded) return;
            _loaded = true;

            try
            {
                // FileSystem.OpenAppPackageFileAsync는 async 전용 API지만,
                // 앱 패키지 내부 파일을 읽는 로컬 I/O라 시작 시점에 동기적으로 기다려도 안전하다.
                using var stream = FileSystem.OpenAppPackageFileAsync(".env").GetAwaiter().GetResult();
                using var reader = new StreamReader(stream);

                string? line;
                while ((line = reader.ReadLine()) != null)
                {
                    line = line.Trim();
                    if (line.Length == 0 || line.StartsWith('#')) continue;

                    var separatorIndex = line.IndexOf('=');
                    if (separatorIndex <= 0) continue;

                    var key = line[..separatorIndex].Trim();
                    var value = line[(separatorIndex + 1)..].Trim();

                    // 값이 따옴표로 감싸져 있으면 제거
                    if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
                        value = value[1..^1];

                    Values[key] = value;
                }
            }
            catch
            {
                // .env가 없거나 읽기에 실패하면 호출부의 fallback 값을 그대로 사용한다.
            }
        }
    }

    public static string Get(string key, string fallback)
    {
        EnsureLoaded();
        return Values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value
            : fallback;
    }
}
