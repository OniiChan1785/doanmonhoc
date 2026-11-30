using YukiGamingStore.Shared;

namespace YukiGamingStore.OrderService.Services;

// Tác vụ nền: mỗi phút tìm đơn thanh toán online (QR/MoMo...) chưa thanh toán quá thời hạn và tự hủy
// (hoàn kho, trả lượt mã giảm giá, vô hiệu thanh toán đang chờ) qua IOrderService.ExpireUnpaidOnlineOrdersAsync.
// Thời hạn mặc định lấy từ PaymentMethods.UnpaidOnlineOrderTimeoutMinutes (trang QR của WebMvc báo cùng con số);
// có thể đổi bằng cấu hình Orders:UnpaidOnlineTimeoutMinutes, đặt 0 để tắt.
public sealed class UnpaidOrderExpiryService(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<UnpaidOrderExpiryService> logger) : BackgroundService
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var minutes = configuration.GetValue("Orders:UnpaidOnlineTimeoutMinutes", PaymentMethods.UnpaidOnlineOrderTimeoutMinutes);
        if (minutes <= 0)
        {
            logger.LogInformation("Unpaid online order expiry is disabled (Orders:UnpaidOnlineTimeoutMinutes = {Minutes}).", minutes);
            return;
        }

        var maxAge = TimeSpan.FromMinutes(minutes);
        using var timer = new PeriodicTimer(CheckInterval);
        do
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var orders = scope.ServiceProvider.GetRequiredService<IOrderService>();
                var expired = await orders.ExpireUnpaidOnlineOrdersAsync(maxAge, stoppingToken);
                if (expired > 0)
                    logger.LogInformation("Expired {Count} unpaid online order(s).", expired);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                // CSDL tạm không kết nối được: ghi log rồi thử lại ở lần sau, không làm dừng OrderService.
                logger.LogWarning(exception, "Could not expire unpaid online orders; will retry in {Interval}.", CheckInterval);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
