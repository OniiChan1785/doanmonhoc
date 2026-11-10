using Microsoft.EntityFrameworkCore;
using YukiGamingStore.PaymentService.Data;
using YukiGamingStore.PaymentService.Services;
using YukiGamingStore.Shared;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddProblemDetails();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddDbContext<PaymentDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("PaymentDatabase")));
builder.Services.AddScoped<IPaymentService, PaymentService>();

var app = builder.Build();

app.UseExceptionHandler();
app.UseInternalApiKey();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(options => options.UseRequestInterceptor(InternalApiKey.SwaggerRequestInterceptor(app)));
}

app.MapGet("/health", async (PaymentDbContext db, CancellationToken cancellationToken) =>
{
    var canConnect = await db.Database.CanConnectAsync(cancellationToken);
    return canConnect
        ? Results.Ok(new { status = "Healthy", service = "YukiGamingStore.PaymentService" })
        : Results.Problem("PaymentService cannot connect to SQL Server.", statusCode: 503);
}).WithTags("System");

app.MapControllers();

app.Run();
