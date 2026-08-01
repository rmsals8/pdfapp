using System.Net;
using Microsoft.Extensions.Logging;
using MauiApp1.Services;
using MauiApp1.ViewModels;

namespace MauiApp1
{
    public static class MauiProgram
    {
        public static MauiApp CreateMauiApp()
        {
            var builder = MauiApp.CreateBuilder();
            builder
                .UseMauiApp<App>()
                .ConfigureFonts(fonts =>
                {
                    fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
                    fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
                });

            // 백엔드(/api/pdf/...) 호출용 HttpClient.
            // 백엔드가 trial_id 세션 쿠키로 사용자를 구분하므로, CookieContainer를 공유해서
            // 앱을 쓰는 동안 같은 세션이 유지되도록 한다.
            var cookieContainer = new CookieContainer();
            builder.Services.AddSingleton(cookieContainer);

            builder.Services
                .AddHttpClient<PdfApiService>(client =>
                {
                    client.BaseAddress = new Uri(ApiConfig.BaseUrl + "/");
                    client.Timeout = TimeSpan.FromMinutes(5); // 대용량 PDF 업로드/내보내기 대비
                })
                .ConfigurePrimaryHttpMessageHandler(sp => new HttpClientHandler
                {
                    CookieContainer = sp.GetRequiredService<CookieContainer>(),
                    UseCookies = true,
                });

            // ViewModel / View - Shell의 DataTemplate이 이 DI 컨테이너를 통해 생성자 주입으로 생성한다.
            builder.Services.AddTransient<MainViewModel>();
            builder.Services.AddTransient<Views.MainPage>();

#if DEBUG
            builder.Logging.AddDebug();
#endif

            return builder.Build();
        }
    }
}
