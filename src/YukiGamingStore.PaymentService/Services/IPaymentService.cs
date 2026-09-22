using YukiGamingStore.PaymentService.DTOs;

namespace YukiGamingStore.PaymentService.Services;

public interface IPaymentService
{
    Task<PaymentOperationResult> CreateAsync(CreatePaymentRequest request, CancellationToken cancellationToken);
    Task<PaymentDto?> GetByOrderIdAsync(long orderId, CancellationToken cancellationToken);
    Task<PaymentOperationResult> UpdateStatusAsync(long paymentId, UpdatePaymentStatusRequest request, CancellationToken cancellationToken);
}
