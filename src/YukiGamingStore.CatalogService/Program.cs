using Microsoft.EntityFrameworkCore;
using YukiGamingStore.CatalogService.Data;
using YukiGamingStore.CatalogService.Repositories;
using YukiGamingStore.CatalogService.Services;
using YukiGamingStore.Shared;

var builder = WebApplication.CreateBuilder(args);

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
