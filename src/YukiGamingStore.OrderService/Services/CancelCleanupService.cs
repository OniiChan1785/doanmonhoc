namespace YukiGamingStore.OrderService.Services;

// Tác vụ nền: mỗi phút gọi lại phần dọn dẹp của các đơn đã hủy mà CatalogService/CartService/PaymentService
// không phản hồi đúng lúc hủy (cờ cho_hoan_tat_huy, db/32). Ba lời gọi đó gọi lại nhiều lần vẫn chỉ tính 1 lần.
public sealed class CancelCleanupService(
    IServiceScopeFactory scopeFactory,
    ILogger<CancelCleanupService> logger) : BackgroundService
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(CheckInterval);
        do
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var orders = scope.ServiceProvider.GetRequiredService<IOrderService>();
                // Chừa 1 phút để không chen vào yêu cầu hủy đang tự dọn dẹp.
                var finished = await orders.RetryCancelCleanupAsync(CheckInterval, stoppingToken);
                if (finished > 0)
                    logger.LogInformation("Finished cleanup of {Count} cancelled order(s).", finished);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Could not finish cleanup of cancelled orders; will retry in {Interval}.", CheckInterval);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
