namespace YukiGamingStore.OrderService.Services;

// Tác vụ nền, mỗi phút làm 2 việc. Gọi lại nhiều lần vẫn chỉ tính 1 lần.
// 1. Đơn còn cờ cho_hoan_tat_huy (db/32): CatalogService, CartService hoặc PaymentService không phản hồi lúc đơn được tạo,
//    hủy, giao xong hay hoàn tiền thì gọi lại.
// 2. Lần đặt hàng dở dang (db/33): OrderService tắt giữa lúc giữ hàng và lúc tạo đơn thì trả kho, trả lượt mã.
public sealed class CancelCleanupService(
    IServiceScopeFactory scopeFactory,
    ILogger<CancelCleanupService> logger) : BackgroundService
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(1);
    // Đặt hàng bình thường xong trong vài giây, WebMvc bỏ cuộc sau 15 giây: quá 2 phút chắc chắn là dở dang.
    private static readonly TimeSpan AbandonedAfter = TimeSpan.FromMinutes(2);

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
                    logger.LogInformation("Finished cleanup of {Count} order(s).", finished);
                var released = await orders.ReleaseAbandonedAsync(AbandonedAfter, stoppingToken);
                if (released > 0)
                    logger.LogInformation("Released {Count} abandoned checkout(s).", released);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Could not finish cleanup of orders; will retry in {Interval}.", CheckInterval);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
