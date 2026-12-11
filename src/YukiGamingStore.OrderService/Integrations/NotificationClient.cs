using System.Net.Http.Json;

namespace YukiGamingStore.OrderService.Integrations;

public sealed class NotificationClient(HttpClient httpClient) : INotificationClient
{
    public async Task SendAsync(IReadOnlyList<OrderNotification> notifications, CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync("api/noi-bo/thong-bao", new { items = notifications }, cancellationToken);
        response.EnsureSuccessStatusCode();
    }
}
