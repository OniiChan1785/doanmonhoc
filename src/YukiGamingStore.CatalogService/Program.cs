using Microsoft.EntityFrameworkCore;
using YukiGamingStore.CatalogService.Data;
using YukiGamingStore.CatalogService.Repositories;
using YukiGamingStore.CatalogService.Services;
using YukiGamingStore.Shared;

var builder = WebApplication.CreateBuilder(args);

// File cấu hình cá nhân, không commit vào git (xem .gitignore: appsettings.*.local.json).
builder.Configuration.AddJsonFile(
    $"appsettings.{builder.Environment.EnvironmentName}.local.json", optional: true, reloadOnChange: true);

// IgnoreCycles: API quản trị trả thẳng entity (sản phẩm <-> ảnh/màu có tham chiếu ngược).
builder.Services.AddControllers().AddJsonOptions(options =>
    options.JsonSerializerOptions.ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles);
builder.Services.AddProblemDetails();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

builder.Services.AddDbContext<CatalogDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("CatalogDatabase")));

builder.Services.AddScoped<ICatalogRepository, CatalogRepository>();
builder.Services.AddScoped<ICatalogService, CatalogService>();
builder.Services.AddScoped<IStockService, StockService>();
builder.Services.AddScoped<AdminCatalogService>();
builder.Services.AddScoped<StorefrontCatalogService>();

var app = builder.Build();

// Gắn mã instance vào mọi response (kể cả 401/404) để thấy request đi vào instance nào khi chạy nhiều bản
// CatalogService sau ApiGateway (xem docs/SCALABILITY.md). Đặt INSTANCE_ID để đổi tên; mặc định "catalog-<cổng>".
var configuredInstanceId = app.Configuration["INSTANCE_ID"];
app.Use(async (context, next) =>
{
    var instanceId = string.IsNullOrWhiteSpace(configuredInstanceId)
        ? $"catalog-{context.Connection.LocalPort}"
        : configuredInstanceId;
    context.Response.OnStarting(() =>
    {
        context.Response.Headers["X-Instance-Id"] = instanceId;
        return Task.CompletedTask;
    });
    await next();
});

app.UseExceptionHandler();
app.UseInternalApiKey();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(options => options.UseRequestInterceptor(InternalApiKey.SwaggerRequestInterceptor(app)));
}

app.MapGet("/health", async (CatalogDbContext db, CancellationToken cancellationToken) =>
{
    var canConnect = await db.Database.CanConnectAsync(cancellationToken);
    return canConnect
        ? Results.Ok(new { status = "Healthy", database = "YukiGamingStore" })
        : Results.Problem("CatalogService cannot connect to SQL Server.", statusCode: 503);
}).WithTags("System");

app.MapControllers();

app.Run();
