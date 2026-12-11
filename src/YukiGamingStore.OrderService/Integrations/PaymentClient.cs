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

    public async Task CancelForOrderAsync(long orderId, CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync($"api/payments/order/{orderId}/cancel", new { }, cancellationToken);
        response.EnsureSuccessStatusCode();
    }
}
