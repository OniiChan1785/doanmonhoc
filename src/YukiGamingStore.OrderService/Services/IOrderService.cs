using YukiGamingStore.OrderService.DTOs;

namespace YukiGamingStore.OrderService.Services;

public interface IOrderService
{
    Task<OrderOperationResult> CreateAsync(CreateOrderRequest request, CancellationToken cancellationToken);
    Task<OrderDto?> GetByCodeAsync(string orderCode, long? userId, CancellationToken cancellationToken);
    Task<IReadOnlyList<OrderDto>> GetUserOrdersAsync(long userId, string? status, CancellationToken cancellationToken);
    Task<OrderOperationResult> CancelAsync(string orderCode, long userId, CancellationToken cancellationToken);
    Task<int> ExpireUnpaidOnlineOrdersAsync(TimeSpan maxAge, CancellationToken cancellationToken);
    Task<int> RetryCancelCleanupAsync(TimeSpan minAge, CancellationToken cancellationToken);
    Task<bool> FinishPendingAsync(long orderId, CancellationToken cancellationToken);
    Task<int> ReleaseAbandonedAsync(TimeSpan minAge, CancellationToken cancellationToken);
}
