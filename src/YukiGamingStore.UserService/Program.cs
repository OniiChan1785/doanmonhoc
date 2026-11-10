using Microsoft.EntityFrameworkCore;
using YukiGamingStore.UserService.Data;
using YukiGamingStore.UserService.Services;
using YukiGamingStore.Shared;

var builder = WebApplication.CreateBuilder(args);

// File cấu hình cá nhân, không commit vào git (xem .gitignore: appsettings.*.local.json).
builder.Configuration.AddJsonFile(
    $"appsettings.{builder.Environment.EnvironmentName}.local.json", optional: true, reloadOnChange: true);

builder.Services.AddControllers();
builder.Services.AddProblemDetails();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddDbContext<UserDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("UserDatabase")));
builder.Services.AddScoped<IUserService, UserService>();
builder.Services.AddSingleton<IEmailSender, SmtpEmailSender>();
builder.Services.Configure<SmtpOptions>(builder.Configuration.GetSection("Smtp"));

var app = builder.Build();
app.UseExceptionHandler();
app.UseInternalApiKey();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(options => options.UseRequestInterceptor(InternalApiKey.SwaggerRequestInterceptor(app)));
}

app.MapGet("/health", async (UserDbContext db, CancellationToken cancellationToken) =>
{
    var canConnect = await db.Database.CanConnectAsync(cancellationToken);
    return canConnect
        ? Results.Ok(new { status = "Healthy", service = "YukiGamingStore.UserService" })
        : Results.Problem("UserService cannot connect to SQL Server.", statusCode: 503);
}).WithTags("System");

app.MapControllers();
app.Run();
