using System.Security.Cryptography;
using System.Text;

namespace YukiGamingStore.Shared;

// Khóa nội bộ giữa WebMvc và các microservice. API của service chỉ nhận request mang đúng khóa này,
// nên người ngoài gọi thẳng qua Gateway (vd. PUT /api/users/1/profile để đổi email admin) bị từ chối 401.
// File này được liên kết (Link) vào WebMvc và cả 5 service, không phải project riêng.
public static class InternalApiKey
{
    public const string HeaderName = "X-Internal-Api-Key";

    // Chỉ dùng khi chạy Development mà chưa cấu hình InternalApi:Key. Môi trường thật bắt buộc đặt khóa riêng
    // (biến môi trường InternalApi__Key), thiếu thì service dừng ngay lúc khởi động thay vì chạy không bảo vệ.
    private const string DevelopmentKey = "yuki-dev-internal-key-chi-dung-khi-phat-trien";

    public static string Resolve(IConfiguration configuration, IHostEnvironment environment)
    {
        var key = configuration["InternalApi:Key"];
        if (!string.IsNullOrWhiteSpace(key)) return key;
        if (environment.IsDevelopment()) return DevelopmentKey;
        throw new InvalidOperationException("Missing InternalApi:Key configuration (required outside Development).");
    }

    // Phía service: chặn mọi request /api/* không có đúng khóa. /health và trang Swagger không bị ảnh hưởng.
    public static WebApplication UseInternalApiKey(this WebApplication app)
    {
        var expected = Encoding.UTF8.GetBytes(Resolve(app.Configuration, app.Environment));
        app.Use(async (context, next) =>
        {
            if (context.Request.Path.StartsWithSegments("/api"))
            {
                var provided = Encoding.UTF8.GetBytes(context.Request.Headers[HeaderName].ToString());
                if (!CryptographicOperations.FixedTimeEquals(provided, expected))
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    await context.Response.WriteAsJsonAsync(new { message = "Thiếu hoặc sai khóa nội bộ." });
                    return;
                }
            }
            await next();
        });
        return app;
    }

    // Kiểm tra khóa cho từng endpoint (WebMvc chỉ mở vài API nội bộ, không chặn cả /api như service).
    public static bool IsValid(HttpContext context)
    {
        var expected = Encoding.UTF8.GetBytes(Resolve(
            context.RequestServices.GetRequiredService<IConfiguration>(),
            context.RequestServices.GetRequiredService<IHostEnvironment>()));
        var provided = Encoding.UTF8.GetBytes(context.Request.Headers[HeaderName].ToString());
        return CryptographicOperations.FixedTimeEquals(provided, expected);
    }

    // Phía gọi: gắn khóa vào mọi request của HttpClient này (gọi qua Gateway hoặc gọi thẳng service khác).
    public static IHttpClientBuilder AddInternalApiKey(this IHttpClientBuilder builder) =>
        builder.AddHttpMessageHandler(services => new Handler(Resolve(
            services.GetRequiredService<IConfiguration>(),
            services.GetRequiredService<IHostEnvironment>())));

    // Swagger UI (chỉ bật khi Development) tự gắn khóa, để nút "Try it out" vẫn dùng được khi demo.
    // Swashbuckle nhúng đoạn này vào JSON.parse('...'): dấu " hoặc \ sẽ làm hỏng JSON và trắng trang Swagger,
    // nên khóa được truyền dạng Base64 (chỉ gồm A-Z a-z 0-9 + / =) rồi giải mã bằng atob().
    public static string SwaggerRequestInterceptor(WebApplication app) =>
        "(req) => { req.headers['" + HeaderName + "'] = atob('" +
        Convert.ToBase64String(Encoding.UTF8.GetBytes(Resolve(app.Configuration, app.Environment))) + "'); return req; }";

    private sealed class Handler(string key) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.Remove(HeaderName);
            request.Headers.Add(HeaderName, key);
            return base.SendAsync(request, cancellationToken);
        }
    }
}
