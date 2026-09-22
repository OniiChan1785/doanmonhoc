namespace YukiGamingStore.OrderService.Integrations;

public interface IPaymentClient
{
    Task<PaymentCreateResult> CreateAsync(
        long orderId,
        string gateway,
        decimal amount,
        CancellationToken cancellationToken);
}

public sealed class PaymentCreateResult
{
    public bool Success { get; init; }
    public string? Message { get; init; }
}
