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

    // Giữ mã giao dịch cho bản ghi này (Success = false: mã đã thuộc về đơn khác).
    Task<PaymentApiResult> ReserveTransactionAsync(long paymentId, string transactionCode, CancellationToken cancellationToken);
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

    public async Task<PaymentApiResult> ReserveTransactionAsync(long paymentId, string transactionCode, CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync($"api/payments/{paymentId}/transaction", new { transactionCode }, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<PaymentApiResult>(cancellationToken)
            ?? throw new HttpRequestException("PaymentService returned an empty response.");
    }

    private async Task<PaymentApiModel?> GetOrNullAsync(string uri, CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync(uri, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<PaymentApiModel>(cancellationToken);
    }
}

public static class PaymentApiClientExtensions
{
    public static bool IsUnavailable(Exception exception, CancellationToken cancellationToken = default) =>
        exception is HttpRequestException or JsonException
        || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested);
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
