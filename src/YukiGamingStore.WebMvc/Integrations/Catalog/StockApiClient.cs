using System.Net.Http.Json;
using YukiGamingStore.Models;

namespace YukiGamingStore.Integrations.Catalog;

// Kho thuộc database riêng của CatalogService: WebMvc không UPDATE thẳng tồn kho nữa mà gọi các API này
// (qua ApiGateway, khóa nội bộ). Mỗi thao tác có mã (mã đơn hoặc mã phiếu nhập) và CatalogService ghi sổ theo mã,
// nên gọi lại sau lỗi mạng không làm trừ/cộng kho hai lần.
public interface IStockApiClient
{
    Task<StockApiResult> ReceiveAsync(string receiptCode, IReadOnlyList<StockApiLine> items, CancellationToken cancellationToken = default);
    Task<StockApiResult> UnreceiveAsync(string receiptCode, IReadOnlyList<StockApiLine> items, CancellationToken cancellationToken = default, bool requireReceived = false);
}

public sealed record StockApiLine(long ProductId, string? Color, int Quantity);

public sealed record StockApiResult(bool Success, string? Message);

public sealed class StockApiClient(HttpClient httpClient) : IStockApiClient
{
    private const string Base = "api/catalog/stock";

    public Task<StockApiResult> ReceiveAsync(string receiptCode, IReadOnlyList<StockApiLine> items, CancellationToken cancellationToken = default) =>
        SendAsync("receive", new { receiptCode, items }, cancellationToken);

    public Task<StockApiResult> UnreceiveAsync(string receiptCode, IReadOnlyList<StockApiLine> items, CancellationToken cancellationToken = default, bool requireReceived = false) =>
        SendAsync("unreceive", new { receiptCode, items, requireReceived }, cancellationToken);

    private async Task<StockApiResult> SendAsync(string action, object body, CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync($"{Base}/{action}", body, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<StockApiResult>(cancellationToken)
            ?? throw new HttpRequestException($"CatalogService returned an empty response for '{action}'.");
    }
}

public static class StockApiClientExtensions
{
    public static bool IsUnavailable(Exception exception) =>
        exception is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException;
}
