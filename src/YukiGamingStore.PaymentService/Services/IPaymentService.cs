using YukiGamingStore.PaymentService.DTOs;

namespace YukiGamingStore.PaymentService.Services;

public interface IPaymentService
{
    Task<PaymentOperationResult> CreateAsync(CreatePaymentRequest request, CancellationToken cancellationToken);
    Task<PaymentDto?> GetByOrderIdAsync(long orderId, CancellationToken cancellationToken);
    Task<PaymentDto?> GetByTransactionAsync(string transactionCode, CancellationToken cancellationToken);
    Task<PaymentOperationResult> UpdateStatusAsync(long paymentId, UpdatePaymentStatusRequest request, CancellationToken cancellationToken);
    Task<PaymentOperationResult> ReserveTransactionAsync(long paymentId, string? transactionCode, CancellationToken cancellationToken);
    Task<OrderPaymentResult> CancelForOrderAsync(long orderId, CancellationToken cancellationToken);
    Task<OrderPaymentResult> MarkCollectedAsync(long orderId, CancellationToken cancellationToken);
    Task<OrderPaymentResult> RefundForOrderAsync(long orderId, CancellationToken cancellationToken);
}
