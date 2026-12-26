using System.Net.Http.Json;

namespace YukiGamingStore.OrderService.Integrations;

public sealed class PaymentClient(HttpClient httpClient) : IPaymentClient
{
    public async Task<PaymentCreateResult> CreateAsync(
        long orderId,
        string gateway,
        decimal amount,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync("api/payments", new
        {
            orderId,
            gateway,
            amount
        }, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<PaymentCreateResult>(cancellationToken)
            ?? throw new HttpRequestException("PaymentService returned an empty response.");
    }

    public Task CancelForOrderAsync(long orderId, CancellationToken cancellationToken) => PostAsync(orderId, "cancel", cancellationToken);
    public Task MarkCollectedAsync(long orderId, CancellationToken cancellationToken) => PostAsync(orderId, "collected", cancellationToken);
    public Task RefundForOrderAsync(long orderId, CancellationToken cancellationToken) => PostAsync(orderId, "refund", cancellationToken);

    private async Task PostAsync(long orderId, string action, CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync($"api/payments/order/{orderId}/{action}", new { }, cancellationToken);
        response.EnsureSuccessStatusCode();
    }
}
