namespace MauiApp1.Services;

public static class ApiConfig
{
    // .env(Resources/Raw/.env)에 API_BASE_URL이 없을 때 사용할 기본값.
    private const string DefaultBaseUrl = "https://port-0-allinonepdf-m8dt2pjh3adde56e.sel4.cloudtype.app/api";

    // 백엔드(Cloudtype 배포 등) 주소. 뒤에 /api 까지 포함.
    // Resources/Raw/.env 파일의 API_BASE_URL 값을 읽어온다. 주소가 바뀌면 .env만 수정 후 재빌드.
    //
    // 로컬 dotnet run 백엔드로 테스트하려면 Android 에뮬레이터 기준 10.0.2.2 사용
    // (에뮬레이터에서 "localhost"는 에뮬레이터 자기 자신을 가리키기 때문).
    public static string BaseUrl => EnvConfig.Get("API_BASE_URL", DefaultBaseUrl).TrimEnd('/');
}
