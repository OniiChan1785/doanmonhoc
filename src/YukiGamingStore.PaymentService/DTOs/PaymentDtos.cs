namespace YukiGamingStore.PaymentService.DTOs;

public sealed class CreatePaymentRequest
{
    public long OrderId { get; init; }
    public string Gateway { get; init; } = "cod";
    public decimal Amount { get; init; }
}

public sealed class UpdatePaymentStatusRequest
{
    public string Status { get; init; } = "pending";
    public string? TransactionCode { get; init; }
    public string? CallbackData { get; init; }
}

public sealed record ReserveTransactionRequest(string? TransactionCode);

public sealed record PaymentDto(
    long Id,
    long OrderId,
    string? TransactionCode,
    string Gateway,
    decimal Amount,
    string Status,
    DateTime? PaidAt,
    DateTime? CreatedAt,
    DateTime? UpdatedAt);

public sealed record PaymentOperationResult(
    bool Success,
    string? Message,
    PaymentDto? Payment);

// Kết quả các thao tác theo đơn (hủy đơn, giao COD, hoàn tiền). Changed: có bản ghi nào đổi trạng thái không.
public sealed record OrderPaymentResult(bool Success, bool Changed, string? Message, PaymentDto? Payment);
