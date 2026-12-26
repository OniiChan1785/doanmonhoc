using Microsoft.EntityFrameworkCore;
using YukiGamingStore.CartService.Data;
using YukiGamingStore.CartService.Integrations;
using YukiGamingStore.CartService.Services;
using YukiGamingStore.Shared;

var builder = WebApplication.CreateBuilder(args);

// File cấu hình cá nhân, không commit vào git (xem .gitignore: appsettings.*.local.json).
builder.Configuration.AddJsonFile(
    $"appsettings.{builder.Environment.EnvironmentName}.local.json", optional: true, reloadOnChange: true);

builder.Services.AddControllers();
builder.Services.AddProblemDetails();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

builder.Services.AddDbContext<CartDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("CartDatabase")));
builder.Services.AddScoped<ICartService, CartService>();
builder.Services.AddScoped<ICartStoreService, CartStoreService>();
builder.Services.AddScoped<ICouponService, CouponService>();

builder.Services.AddHttpClient<ICatalogClient, CatalogClient>((services, client) =>
{
    var configuration = services.GetRequiredService<IConfiguration>();
    var baseUrl = configuration["Services:CatalogService:BaseUrl"]
        ?? throw new InvalidOperationException("Missing Services:CatalogService:BaseUrl configuration.");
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

app.MapGet("/health", async (CartDbContext db, CancellationToken cancellationToken) =>
{
    var canConnect = await db.Database.CanConnectAsync(cancellationToken);
    return canConnect
        ? Results.Ok(new { status = "Healthy", service = "YukiGamingStore.CartService" })
        : Results.Problem("CartService cannot connect to SQL Server.", statusCode: 503);
}).WithTags("System");

app.MapControllers();

app.Run();
