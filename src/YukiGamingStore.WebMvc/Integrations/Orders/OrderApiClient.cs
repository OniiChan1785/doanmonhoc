using System.Net;
using System.Net.Http.Json;

namespace YukiGamingStore.Integrations.Orders;

public sealed class OrderApiClient(HttpClient httpClient) : IOrderApiClient
{
    public Task<OrderApiResult> CreateAsync(
        CreateOrderApiRequest request,
        CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, "api/orders", request, cancellationToken);

    public Task<OrderApiModel?> GetPublicOrderAsync(
        string orderCode,
        CancellationToken cancellationToken) =>
        GetOptionalAsync($"api/orders/public/{Uri.EscapeDataString(orderCode)}", cancellationToken);

    public Task<OrderApiModel?> GetOrderAsync(
        string orderCode,
        long userId,
        CancellationToken cancellationToken) =>
        GetOptionalAsync(
            $"api/orders/{Uri.EscapeDataString(orderCode)}?userId={userId}", cancellationToken);

    public async Task<IReadOnlyList<OrderApiModel>> GetUserOrdersAsync(
        long userId,
        string? status,
        CancellationToken cancellationToken)
    {
        var uri = $"api/orders/user/{userId}";
        if (!string.IsNullOrWhiteSpace(status))
            uri += $"?status={Uri.EscapeDataString(status)}";
        using var response = await httpClient.GetAsync(uri, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<List<OrderApiModel>>(cancellationToken) ?? new();
    }

    public Task<OrderApiResult> CancelAsync(
        string orderCode,
        long userId,
        CancellationToken cancellationToken) =>
        SendAsync(
            HttpMethod.Post,
            $"api/orders/{Uri.EscapeDataString(orderCode)}/cancel?userId={userId}",
            new { },
            cancellationToken);

    private async Task<OrderApiResult> SendAsync<TRequest>(
        HttpMethod method,
        string uri,
        TRequest request,
        CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(method, uri)
        {
            Content = JsonContent.Create(request)
        };
        using var response = await httpClient.SendAsync(message, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<OrderApiResult>(cancellationToken)
            ?? throw new HttpRequestException($"OrderService returned an empty response for '{uri}'.");
    }

    private async Task<OrderApiModel?> GetOptionalAsync(string uri, CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync(uri, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<OrderApiModel>(cancellationToken);
    }
}
