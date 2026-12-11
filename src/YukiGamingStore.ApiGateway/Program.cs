var builder = WebApplication.CreateBuilder(args);

// Chế độ mở rộng (chạy với --ScaleMode=true): nạp thêm appsettings.Scale.json để catalog-cluster có 2 instance
// (5180, 5181), chia tải RoundRobin và health check. Mặc định không bật, cấu hình 1 instance giữ nguyên.
if (builder.Configuration.GetValue<bool>("ScaleMode"))
{
    builder.Configuration.AddJsonFile("appsettings.Scale.json", optional: false, reloadOnChange: false);
}

builder.Services.AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"));
builder.Services.AddHttpClient("ServiceHealth", client =>
{
    client.Timeout = TimeSpan.FromSeconds(2);
});

var app = builder.Build();

app.Use(async (context, next) =>
{
    context.Response.OnStarting(() =>
    {
        context.Response.Headers["X-Yuki-Gateway"] = "YukiGamingStore.ApiGateway";
        return Task.CompletedTask;
    });
    await next();
});

app.MapGet("/", () => Results.Ok(new
{
    service = "YukiGamingStore.ApiGateway",
    catalogRoute = "/api/catalog/{**catch-all}",
    cartRoute = "/api/cart/{**catch-all}",
    orderRoute = "/api/orders/{**catch-all}",
    paymentRoute = "/api/payments/{**catch-all}",
    userRoute = "/api/users/{**catch-all}"
}));

app.MapGet("/health", () => Results.Ok(new
{
    status = "Healthy",
    service = "YukiGamingStore.ApiGateway"
}));

app.MapGet("/health/services", async (
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration,
    CancellationToken cancellationToken) =>
{
    var client = httpClientFactory.CreateClient("ServiceHealth");
    var states = new Dictionary<string, object>();
    var allHealthy = true;

    foreach (var service in configuration.GetSection("ServiceHealth").GetChildren())
    {
        var url = service.Value;
        if (string.IsNullOrWhiteSpace(url))
            continue;

        try
        {
            using var response = await client.GetAsync(url, cancellationToken);
            var healthy = response.IsSuccessStatusCode;
            allHealthy &= healthy;
            states[service.Key] = new
            {
                status = healthy ? "Healthy" : "Unhealthy",
                statusCode = (int)response.StatusCode,
                url
            };
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            allHealthy = false;
            states[service.Key] = new
            {
                status = "Offline",
                error = exception.GetType().Name,
                url
            };
        }
    }

    return Results.Json(new
    {
        status = allHealthy ? "Healthy" : "Degraded",
        services = states
    }, statusCode: allHealthy ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable);
});

app.MapReverseProxy();

app.Run();
