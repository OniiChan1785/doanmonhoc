using System.Net;
using System.Net.Http.Json;

namespace YukiGamingStore.Integrations.Payments;

// Gọi PaymentService qua ApiGateway (api/payments). Dùng khi ghi nhận thanh toán VietQR (QrPaymentProcessor).
public interface IPaymentApiClient
{
    Task<PaymentApiModel?> GetByOrderAsync(long orderId, CancellationToken cancellationToken);

    Task<PaymentApiResult> UpdateStatusAsync(
        long paymentId, string status, string? transactionCode, string? callbackData, CancellationToken cancellationToken);
}

public sealed class PaymentApiClient(HttpClient httpClient) : IPaymentApiClient
{
    public async Task<PaymentApiModel?> GetByOrderAsync(long orderId, CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync($"api/payments/order/{orderId}", cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<PaymentApiModel>(cancellationToken);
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
