namespace YukiGamingStore.OrderService.Integrations;

public interface IPaymentClient
{
    Task<PaymentCreateResult> CreateAsync(
        long orderId,
        string gateway,
        decimal amount,
        CancellationToken cancellationToken);

    // Đơn đã hủy xong ở database đơn hàng: báo PaymentService (chờ -> thất bại, đã thu -> đã hoàn tiền).
    Task CancelForOrderAsync(long orderId, CancellationToken cancellationToken);
}

public sealed class PaymentCreateResult
{
    public bool Success { get; init; }
    public string? Message { get; init; }
}
