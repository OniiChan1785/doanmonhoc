namespace YukiGamingStore.Integrations.Orders;

public interface IOrderApiClient
{
    Task<OrderApiResult> CreateAsync(CreateOrderApiRequest request, CancellationToken cancellationToken);
    Task<OrderApiModel?> GetPublicOrderAsync(string orderCode, CancellationToken cancellationToken);
    Task<OrderApiModel?> GetOrderAsync(string orderCode, long userId, CancellationToken cancellationToken);
    Task<IReadOnlyList<OrderApiModel>> GetUserOrdersAsync(long userId, string? status, CancellationToken cancellationToken);
    Task<OrderApiResult> CancelAsync(string orderCode, long userId, CancellationToken cancellationToken);
}
