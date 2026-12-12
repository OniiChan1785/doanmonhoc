using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.Helpers;
using YukiGamingStore.Integrations.Cart;
using YukiGamingStore.Integrations.Coupons;
using YukiGamingStore.Integrations.Catalog;
using YukiGamingStore.Integrations.Orders;
using YukiGamingStore.Integrations.Payments;
using YukiGamingStore.Integrations.Users;
using YukiGamingStore.Models;
using YukiGamingStore.Shared;

var builder = WebApplication.CreateBuilder(args);

// QuestPDF (hóa đơn PDF, Helpers/InvoicePdf.cs): giấy phép Community miễn phí cho dự án học tập/doanh thu nhỏ.
QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;

// Không tiết lộ tên/phiên bản web server qua header "Server: Kestrel".
builder.WebHost.ConfigureKestrel(options => options.AddServerHeader = false);

// File cấu hình cá nhân, không commit vào git (xem .gitignore: appsettings.*.local.json).
builder.Configuration.AddJsonFile(
    $"appsettings.{builder.Environment.EnvironmentName}.local.json", optional: true, reloadOnChange: true);

// Chống CSRF cho mọi request POST/PUT/PATCH/DELETE: form Razor tự có token ẩn, còn fetch() được
// đoạn script trong layout tự gắn header "RequestVerificationToken".
builder.Services.AddControllersWithViews(options => options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()));
builder.Services.AddAntiforgery(options => options.HeaderName = "RequestVerificationToken");

// Giới hạn số lần thử theo địa chỉ IP: chặn dò mật khẩu và chặn spam chatbot làm hết hạn mức Gemini.
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, cancellationToken) =>
    {
        var seconds = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter)
            ? (int)Math.Ceiling(retryAfter.TotalSeconds)
            : 60;
        var http = context.HttpContext;
        http.Response.Headers.RetryAfter = seconds.ToString();
        var wait = seconds >= 120 ? $"{(int)Math.Ceiling(seconds / 60.0)} phút" : $"{seconds} giây";
        var message = $"Bạn thao tác quá nhiều lần. Vui lòng thử lại sau {wait}.";
        var wantsJson = http.Request.Headers.XRequestedWith == "XMLHttpRequest"
            || http.Request.Headers.Accept.ToString().Contains("application/json");
        if (wantsJson)
        {
            await http.Response.WriteAsJsonAsync(new { message, error = message }, cancellationToken);
            return;
        }
        // Form gửi bình thường (vd. trang Liên hệ): trả trang chữ dễ đọc thay vì JSON thô.
        http.Response.ContentType = "text/html; charset=utf-8";
        await http.Response.WriteAsync(
            $"<!doctype html><html lang=\"vi\"><meta charset=\"utf-8\"><title>Thao tác quá nhanh</title>" +
            $"<body style=\"font-family:sans-serif;background:#0b0f19;color:#e2e8f0;padding:48px;text-align:center\">" +
            $"<h2>{message}</h2><p><a style=\"color:#38bdf8\" href=\"/\">Về trang chủ</a></p></body></html>",
            cancellationToken);
    };
    options.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
    options.AddPolicy("chat", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 8, Window = TimeSpan.FromMinutes(1) }));
    // Form công khai ai cũng gửi được (liên hệ, đánh giá): chặn spam làm ngập hộp thư admin.
    options.AddPolicy("form", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(10) }));
});

// EF Core + SQL Server (Model)
builder.Services.AddDbContext<YukiDbContext>(opt =>
    opt.UseSqlServer(builder.Configuration.GetConnectionString("Default")));

builder.Services.AddHttpClient<ICatalogApiClient, CatalogApiClient>((services, client) =>
{
    var configuration = services.GetRequiredService<IConfiguration>();
    var baseUrl = configuration["Services:ApiGateway:BaseUrl"]
        ?? throw new InvalidOperationException("Missing Services:ApiGateway:BaseUrl configuration.");
    client.BaseAddress = new Uri(baseUrl);
    client.Timeout = TimeSpan.FromSeconds(5);
}).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
{
    ConnectTimeout = TimeSpan.FromSeconds(3)
}).AddInternalApiKey();

// Kho (database riêng của CatalogService): mọi thay đổi tồn kho từ WebMvc đi qua API này.
builder.Services.AddHttpClient<IStockApiClient, StockApiClient>((services, client) =>
{
    var configuration = services.GetRequiredService<IConfiguration>();
    var baseUrl = configuration["Services:ApiGateway:BaseUrl"]
        ?? throw new InvalidOperationException("Missing Services:ApiGateway:BaseUrl configuration.");
    client.BaseAddress = new Uri(baseUrl);
    client.Timeout = TimeSpan.FromSeconds(10);
}).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
{
    ConnectTimeout = TimeSpan.FromSeconds(3)
}).AddInternalApiKey();

builder.Services.AddHttpClient<ICartApiClient, CartApiClient>((services, client) =>
{
    var configuration = services.GetRequiredService<IConfiguration>();
    var baseUrl = configuration["Services:ApiGateway:BaseUrl"]
        ?? throw new InvalidOperationException("Missing Services:ApiGateway:BaseUrl configuration.");
    client.BaseAddress = new Uri(baseUrl);
    client.Timeout = TimeSpan.FromSeconds(5);
}).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
{
    ConnectTimeout = TimeSpan.FromSeconds(3)
}).AddInternalApiKey();

// Trang admin: dữ liệu sản phẩm (CatalogService) và đơn hàng (OrderService) đọc/ghi qua API quản trị, không chạm database của 2 service.
void ConfigureAdminClient(IServiceProvider services, HttpClient client)
{
    var baseUrl = services.GetRequiredService<IConfiguration>()["Services:ApiGateway:BaseUrl"]
        ?? throw new InvalidOperationException("Missing Services:ApiGateway:BaseUrl configuration.");
    client.BaseAddress = new Uri(baseUrl);
    client.Timeout = TimeSpan.FromSeconds(10);
}
builder.Services.AddHttpClient<YukiGamingStore.Integrations.Admin.AdminCatalogApiClient>(ConfigureAdminClient)
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(3) })
    .AddInternalApiKey();
builder.Services.AddHttpClient<YukiGamingStore.Integrations.Admin.AdminOrderApiClient>(ConfigureAdminClient)
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(3) })
    .AddInternalApiKey();
// Trang phía khách: sản phẩm/đơn hàng qua API của CatalogService/OrderService (Integrations/Storefront).
builder.Services.AddHttpClient<YukiGamingStore.Integrations.Storefront.IStorefrontApiClient, YukiGamingStore.Integrations.Storefront.StorefrontApiClient>(ConfigureAdminClient)
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(3) })
    .AddInternalApiKey();

// Mã giảm giá: CartService là chủ sở hữu dữ liệu (database riêng), WebMvc chỉ gọi API qua ApiGateway.
builder.Services.AddHttpClient<ICouponApiClient, CouponApiClient>((services, client) =>
{
    var configuration = services.GetRequiredService<IConfiguration>();
    var baseUrl = configuration["Services:ApiGateway:BaseUrl"]
        ?? throw new InvalidOperationException("Missing Services:ApiGateway:BaseUrl configuration.");
    client.BaseAddress = new Uri(baseUrl);
    client.Timeout = TimeSpan.FromSeconds(5);
}).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
{
    ConnectTimeout = TimeSpan.FromSeconds(3)
}).AddInternalApiKey();

builder.Services.AddHttpClient<IOrderApiClient, OrderApiClient>((services, client) =>
{
    var configuration = services.GetRequiredService<IConfiguration>();
    var baseUrl = configuration["Services:ApiGateway:BaseUrl"]
        ?? throw new InvalidOperationException("Missing Services:ApiGateway:BaseUrl configuration.");
    client.BaseAddress = new Uri(baseUrl);
    // Tạo đơn = nhiều thao tác DB + gọi PaymentService; lần đầu sau khi khởi động có thể quá 8 giây.
    // Hết thời gian chờ không còn dẫn tới đơn dự phòng (xem CheckoutController.Place) mà báo khách kiểm tra lại.
    client.Timeout = TimeSpan.FromSeconds(15);
}).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
{
    ConnectTimeout = TimeSpan.FromSeconds(3)
}).AddInternalApiKey();

builder.Services.AddHttpClient<IPaymentApiClient, PaymentApiClient>((services, client) =>
{
    var configuration = services.GetRequiredService<IConfiguration>();
    var baseUrl = configuration["Services:ApiGateway:BaseUrl"]
        ?? throw new InvalidOperationException("Missing Services:ApiGateway:BaseUrl configuration.");
    client.BaseAddress = new Uri(baseUrl);
    client.Timeout = TimeSpan.FromSeconds(10);
}).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
{
    ConnectTimeout = TimeSpan.FromSeconds(3)
}).AddInternalApiKey();

builder.Services.AddHttpClient<IUserApiClient, UserApiClient>((services, client) =>
{
    var configuration = services.GetRequiredService<IConfiguration>();
    var baseUrl = configuration["Services:ApiGateway:BaseUrl"]
        ?? throw new InvalidOperationException("Missing Services:ApiGateway:BaseUrl configuration.");
    client.BaseAddress = new Uri(baseUrl);
    // Mức trần; thời gian chờ thật của từng lời gọi đặt trong UserApiClient (mặc định 8 giây, gửi email 40 giây).
    client.Timeout = TimeSpan.FromSeconds(45);
}).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
{
    ConnectTimeout = TimeSpan.FromSeconds(3)
}).AddInternalApiKey();

// Chatbot tư vấn mua hàng: gọi Gemini API (endpoint ngoài internet, không phải service nội bộ
// nên không cần ConnectTimeout ngặt như các client gọi ApiGateway ở trên).
builder.Services.AddHttpClient("Gemini", client =>
{
    client.Timeout = TimeSpan.FromSeconds(60);
});

// Thanh toán chuyển khoản VietQR (ThanhToanQrController)
builder.Services.Configure<VietQrOptions>(builder.Configuration.GetSection("VietQr"));
builder.Services.Configure<VnPayOptions>(builder.Configuration.GetSection("VnPay"));
builder.Services.AddScoped<QrPaymentProcessor>();
builder.Services.AddSingleton<OrderMailer>(); // email báo đơn hàng cho khách

builder.Services.AddSingleton<DevMailbox>();
builder.Services.AddSingleton<SmtpEmailSender>();
builder.Services.AddSingleton<IEmailSender, ResilientEmailSender>();
builder.Services.Configure<SmtpOptions>(builder.Configuration.GetSection("Smtp"));

// Session (giỏ hàng, sản phẩm đã xem, so sánh)
builder.Services.AddHttpContextAccessor();
builder.Services.AddDistributedMemoryCache();
builder.Services.AddSession(o =>
{
    o.IdleTimeout = TimeSpan.FromDays(7);
    o.Cookie.HttpOnly = true;
    o.Cookie.IsEssential = true;
});

// Xác thực bằng cookie (tài khoản ở UserService, đối chiếu qua API: AccountSession)
builder.Services.AddMemoryCache();
var authBuilder = builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.LoginPath = "/dang-nhap";
        o.AccessDeniedPath = "/dang-nhap";
        o.ExpireTimeSpan = TimeSpan.FromDays(7);
        o.SlidingExpiration = true;
        o.Cookie.HttpOnly = true;                     // JavaScript (kể cả mã độc chèn vào) không đọc được cookie
        o.Cookie.SameSite = SameSiteMode.Lax;
        // Tài khoản bị khóa / đổi quyền / đổi mật khẩu thì cookie cũ hết hiệu lực ngay (xem AccountSession).
        o.Events.OnValidatePrincipal = AccountSession.ValidateAsync;
    });

// Đăng nhập Google/Facebook: chỉ bật khi đã cấu hình Client ID/Secret thật trong appsettings
// (mục "Authentication:Google" / "Authentication:Facebook"), tránh app lỗi khi chưa có khóa.
var googleClientId = builder.Configuration["Authentication:Google:ClientId"];
var googleClientSecret = builder.Configuration["Authentication:Google:ClientSecret"];
if (!string.IsNullOrWhiteSpace(googleClientId) && !string.IsNullOrWhiteSpace(googleClientSecret))
{
    authBuilder.AddGoogle(o =>
    {
        o.ClientId = googleClientId;
        o.ClientSecret = googleClientSecret;
        o.CallbackPath = "/dang-nhap/google/callback";
        o.SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
        // userinfo v3 của Google có "picture" và "email_verified"; SocialLogin dùng để lấy ảnh đại diện
        // và chỉ nhận email Google đã xác minh.
        o.ClaimActions.MapJsonKey(SocialLogin.PictureClaim, "picture");
        o.ClaimActions.MapJsonKey(SocialLogin.EmailVerifiedClaim, "email_verified");
        o.Events.OnCreatingTicket = SocialLogin.LinkAccountAsync;
        o.Events.OnRemoteFailure = context => SocialLogin.RedirectOnFailure(context, "google");
    });
}

var facebookAppId = builder.Configuration["Authentication:Facebook:AppId"];
var facebookAppSecret = builder.Configuration["Authentication:Facebook:AppSecret"];
if (!string.IsNullOrWhiteSpace(facebookAppId) && !string.IsNullOrWhiteSpace(facebookAppSecret))
{
    authBuilder.AddFacebook(o =>
    {
        o.AppId = facebookAppId;
        o.AppSecret = facebookAppSecret;
        o.CallbackPath = "/dang-nhap/facebook/callback";
        o.SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
        o.Fields.Add("email");
        // Ảnh đại diện: Graph API trả {"picture":{"data":{"url":"https://..."}}}.
        o.Fields.Add("picture.type(large)");
        o.ClaimActions.MapCustomJson(SocialLogin.PictureClaim, user =>
            user.TryGetProperty("picture", out var picture)
            && picture.TryGetProperty("data", out var data)
            && data.TryGetProperty("url", out var url)
                ? url.GetString()
                : null);
        o.Events.OnCreatingTicket = SocialLogin.LinkAccountAsync;
        o.Events.OnRemoteFailure = context => SocialLogin.RedirectOnFailure(context, "facebook");
    });
}

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();

// Phản hồi lỗi không có nội dung (NotFound(), BadRequest()...) hiện trang báo lỗi cùng giao diện cửa hàng
// thay vì trang trắng (LoiController). Phản hồi đã có nội dung (JSON lỗi, trang 429) giữ nguyên.
app.UseStatusCodePagesWithReExecute("/loi/{0}");

// Header bảo mật cơ bản: không cho trang khác nhúng website vào iframe (chống lừa bấm),
// trình duyệt không đoán sai kiểu file tải lên, không gửi đường dẫn đầy đủ sang trang ngoài.
// Content-Security-Policy: trình duyệt chỉ chạy script/CSS/font từ chính website và các CDN đang dùng,
// nên dù kẻ xấu chèn được thẻ <script src="trang-la.com/..."> thì script đó cũng bị chặn.
// (Vẫn phải cho 'unsafe-inline' vì giao diện có nhiều script viết trực tiếp trong trang.)
const string contentSecurityPolicy =
    "default-src 'self'; " +
    "script-src 'self' 'unsafe-inline' https://cdnjs.cloudflare.com https://cdn.jsdelivr.net https://unpkg.com; " +
    "style-src 'self' 'unsafe-inline' https://cdnjs.cloudflare.com https://cdn.jsdelivr.net https://unpkg.com https://fonts.googleapis.com; " +
    "font-src 'self' data: https://cdnjs.cloudflare.com https://cdn.jsdelivr.net https://fonts.gstatic.com; " +
    "img-src 'self' data: blob: https:; " +
    "connect-src 'self' https://provinces.open-api.vn; " +
    "frame-src 'self' https://www.google.com; " +
    "object-src 'none'; base-uri 'self'; frame-ancestors 'self'";
app.Use(async (context, next) =>
{
    var headers = context.Response.Headers;
    headers["X-Frame-Options"] = "SAMEORIGIN";
    headers["X-Content-Type-Options"] = "nosniff";
    headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=(), usb=()";
    headers["Cross-Origin-Opener-Policy"] = "same-origin-allow-popups";
    headers.ContentSecurityPolicy = contentSecurityPolicy;
    await next();
});

// Ảnh tải lên lúc web đang chạy (sản phẩm, banner, logo, ảnh đại diện): MapStaticAssets chỉ biết các file có sẵn
// lúc publish nên ảnh mới sẽ 404, phải phục vụ riêng thư mục uploads.
var uploadsPath = Path.Combine(app.Environment.WebRootPath, "uploads");
Directory.CreateDirectory(uploadsPath);
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(uploadsPath),
    RequestPath = "/uploads",
});

app.UseRouting();
app.UseRateLimiter();

app.UseSession();
app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

app.Run();
