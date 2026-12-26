using Microsoft.EntityFrameworkCore;
using YukiGamingStore.OrderService.Data;
using YukiGamingStore.OrderService.Integrations;
using YukiGamingStore.OrderService.Services;
using YukiGamingStore.Shared;

var builder = WebApplication.CreateBuilder(args);

// File cấu hình cá nhân, không commit vào git (xem .gitignore: appsettings.*.local.json).
builder.Configuration.AddJsonFile(
    $"appsettings.{builder.Environment.EnvironmentName}.local.json", optional: true, reloadOnChange: true);

builder.Services.AddControllers().AddJsonOptions(options =>
    options.JsonSerializerOptions.ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles);
builder.Services.AddProblemDetails();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddDbContext<OrderDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("OrderDatabase")));
builder.Services.AddScoped<IOrderService, OrderService>();
builder.Services.AddScoped<AdminOrderService>();
builder.Services.AddScoped<StorefrontOrderService>();
builder.Services.AddHostedService<UnpaidOrderExpiryService>();
builder.Services.AddHostedService<CancelCleanupService>();
builder.Services.AddHttpClient<IPaymentClient, PaymentClient>((services, client) =>
{
    var configuration = services.GetRequiredService<IConfiguration>();
    var baseUrl = configuration["Services:PaymentService:BaseUrl"]
        ?? throw new InvalidOperationException("Missing Services:PaymentService:BaseUrl configuration.");
    client.BaseAddress = new Uri(baseUrl);
    client.Timeout = TimeSpan.FromSeconds(5);
}).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
{
    ConnectTimeout = TimeSpan.FromSeconds(3)
}).AddInternalApiKey();

// Mã giảm giá: gọi CartService (chủ sở hữu dữ liệu mã giảm giá) thay vì đọc thẳng bảng của nó.
builder.Services.AddHttpClient<ICouponClient, CouponClient>((services, client) =>
{
    var configuration = services.GetRequiredService<IConfiguration>();
    var baseUrl = configuration["Services:CartService:BaseUrl"]
        ?? throw new InvalidOperationException("Missing Services:CartService:BaseUrl configuration.");
    client.BaseAddress = new Uri(baseUrl);
    client.Timeout = TimeSpan.FromSeconds(5);
}).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
{
    ConnectTimeout = TimeSpan.FromSeconds(3)
}).AddInternalApiKey();

// Sản phẩm và tồn kho: gọi CatalogService (chủ dữ liệu, database riêng) — giữ/trả kho là 1 bước của saga đặt hàng.
builder.Services.AddHttpClient<ICatalogClient, CatalogClient>((services, client) =>
{
    var configuration = services.GetRequiredService<IConfiguration>();
    var baseUrl = configuration["Services:CatalogService:BaseUrl"]
        ?? throw new InvalidOperationException("Missing Services:CatalogService:BaseUrl configuration.");
    client.BaseAddress = new Uri(baseUrl);
    client.Timeout = TimeSpan.FromSeconds(10);
}).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
{
    ConnectTimeout = TimeSpan.FromSeconds(3)
}).AddInternalApiKey();
// Thông báo admin/khách: WebMvc giữ, gửi qua API nội bộ của WebMvc.
builder.Services.AddHttpClient<INotificationClient, NotificationClient>((services, client) =>
{
    var configuration = services.GetRequiredService<IConfiguration>();
    var baseUrl = configuration["Services:WebMvc:BaseUrl"]
        ?? throw new InvalidOperationException("Missing Services:WebMvc:BaseUrl configuration.");
    client.BaseAddress = new Uri(baseUrl);
    client.Timeout = TimeSpan.FromSeconds(5);
}).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
{
    ConnectTimeout = TimeSpan.FromSeconds(3)
}).AddInternalApiKey();
var app = builder.Build();

app.UseExceptionHandler();
app.UseInternalApiKey();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(options => options.UseRequestInterceptor(InternalApiKey.SwaggerRequestInterceptor(app)));
}

app.MapGet("/health", async (OrderDbContext db, CancellationToken cancellationToken) =>
{
    var canConnect = await db.Database.CanConnectAsync(cancellationToken);
    return canConnect
        ? Results.Ok(new { status = "Healthy", service = "YukiGamingStore.OrderService" })
        : Results.Problem("OrderService cannot connect to SQL Server.", statusCode: 503);
}).WithTags("System");

app.MapControllers();

app.Run();
