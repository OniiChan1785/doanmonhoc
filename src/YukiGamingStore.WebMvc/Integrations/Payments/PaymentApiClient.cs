using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace YukiGamingStore.Integrations.Payments;

// Gọi PaymentService qua ApiGateway (api/payments). Bảng thanh toán nằm trong database riêng của PaymentService
// (Database per Service): WebMvc không còn đọc/ghi thẳng bảng thanh_toans, mọi thao tác với bản ghi giao dịch đi qua đây.
// Trạng thái "đơn đã trả tiền chưa" (don_hangs.trang_thai_thanh_toan) vẫn do phía đơn hàng ghi.
public interface IPaymentApiClient
{
    Task<PaymentApiModel?> GetByOrderAsync(long orderId, CancellationToken cancellationToken);

    Task<PaymentApiModel?> GetByTransactionAsync(string transactionCode, CancellationToken cancellationToken);

    Task<PaymentApiResult> CreateAsync(long orderId, string gateway, decimal amount, CancellationToken cancellationToken);

    Task<PaymentApiResult> UpdateStatusAsync(
        long paymentId, string status, string? transactionCode, string? callbackData, CancellationToken cancellationToken);

    // Đơn đã hủy: chờ -> thất bại, đã thu -> đã hoàn tiền.
    Task CancelForOrderAsync(long orderId, CancellationToken cancellationToken);

    // Đơn COD đã giao: ghi nhận đã thu tiền.
    Task MarkCollectedAsync(long orderId, CancellationToken cancellationToken);

    // Đơn được duyệt hoàn tiền.
    Task RefundForOrderAsync(long orderId, CancellationToken cancellationToken);
}

public sealed class PaymentApiClient(HttpClient httpClient) : IPaymentApiClient
{
    public Task<PaymentApiModel?> GetByOrderAsync(long orderId, CancellationToken cancellationToken) =>
        GetOrNullAsync($"api/payments/order/{orderId}", cancellationToken);

    public Task<PaymentApiModel?> GetByTransactionAsync(string transactionCode, CancellationToken cancellationToken) =>
        GetOrNullAsync($"api/payments/transaction/{Uri.EscapeDataString(transactionCode)}", cancellationToken);

    public async Task<PaymentApiResult> CreateAsync(long orderId, string gateway, decimal amount, CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync("api/payments", new { orderId, gateway, amount }, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<PaymentApiResult>(cancellationToken)
            ?? throw new HttpRequestException("PaymentService returned an empty response.");
    }

    public async Task<PaymentApiResult> UpdateStatusAsync(
        long paymentId, string status, string? transactionCode, string? callbackData, CancellationToken cancellationToken)
    {
        using var response = await httpClient.PutAsJsonAsync(
            $"api/payments/{paymentId}/status",
            new { status, transactionCode, callbackData },
            cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<PaymentApiResult>(cancellationToken)
            ?? throw new HttpRequestException("PaymentService returned an empty response.");
    }

    public Task CancelForOrderAsync(long orderId, CancellationToken cancellationToken) =>
        PostAsync($"api/payments/order/{orderId}/cancel", cancellationToken);

    public Task MarkCollectedAsync(long orderId, CancellationToken cancellationToken) =>
        PostAsync($"api/payments/order/{orderId}/collected", cancellationToken);

    public Task RefundForOrderAsync(long orderId, CancellationToken cancellationToken) =>
        PostAsync($"api/payments/order/{orderId}/refund", cancellationToken);

    private async Task<PaymentApiModel?> GetOrNullAsync(string uri, CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync(uri, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<PaymentApiModel>(cancellationToken);
    }

    private async Task PostAsync(string uri, CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(uri, new { }, cancellationToken);
        response.EnsureSuccessStatusCode();
    }
}

public static class PaymentApiClientExtensions
{
    public static bool IsUnavailable(Exception exception, CancellationToken cancellationToken = default) =>
        exception is HttpRequestException or JsonException
        || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested);

    // Cập nhật bản ghi thanh toán sau khi phía đơn hàng đã commit (hủy, giao, hoàn tiền) mà không làm hỏng thao tác đó:
    // PaymentService không phản hồi thì ghi log lỗi để xử lý tay. Muốn tự thử lại cần hàng đợi/outbox — ngoài phạm vi bản thử.
    public static async Task QuietlyAsync(
        this IPaymentApiClient payments, Func<IPaymentApiClient, Task> action, ILogger logger, string orderCode)
    {
        try
        {
            await action(payments);
        }
        catch (Exception exception) when (IsUnavailable(exception))
        {
            logger.LogError(exception, "Could not update the payment record of order {OrderCode} at PaymentService; fix it manually.", orderCode);
        }
    }
}

public sealed class PaymentApiModel
{
    public long Id { get; init; }
    public long OrderId { get; init; }
    public string? TransactionCode { get; init; }
    public string Gateway { get; init; } = "";
    public decimal Amount { get; init; }
    public string Status { get; init; } = "pending";
    public DateTime? PaidAt { get; init; }
}

public sealed class PaymentApiResult
{
    public bool Success { get; init; }
    public string? Message { get; init; }
    public PaymentApiModel? Payment { get; init; }
}
