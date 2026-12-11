using System.Net.Http.Json;
using YukiGamingStore.Models;

namespace YukiGamingStore.Integrations.Catalog;

// Kho thuộc database riêng của CatalogService: WebMvc không UPDATE thẳng tồn kho nữa mà gọi các API này
// (qua ApiGateway, khóa nội bộ). Mỗi thao tác có mã (mã đơn hoặc mã phiếu nhập) và CatalogService ghi sổ theo mã,
// nên gọi lại sau lỗi mạng không làm trừ/cộng kho hai lần.
public interface IStockApiClient
{
    Task<StockApiResult> ReserveAsync(string orderCode, IReadOnlyList<StockApiLine> items, CancellationToken cancellationToken = default);
    Task<StockApiResult> ReleaseAsync(string orderCode, IReadOnlyList<StockApiLine> items, bool requireReserved, CancellationToken cancellationToken = default);
    Task<StockApiResult> ReceiveAsync(string receiptCode, IReadOnlyList<StockApiLine> items, CancellationToken cancellationToken = default);
    Task<StockApiResult> UnreceiveAsync(string receiptCode, IReadOnlyList<StockApiLine> items, CancellationToken cancellationToken = default);
}

public sealed record StockApiLine(long ProductId, string? Color, int Quantity);

public sealed record StockApiResult(bool Success, string? Message);

public sealed class StockApiClient(HttpClient httpClient) : IStockApiClient
{
    private const string Base = "api/catalog/stock";

    public Task<StockApiResult> ReserveAsync(string orderCode, IReadOnlyList<StockApiLine> items, CancellationToken cancellationToken = default) =>
        SendAsync("reserve", new { orderCode, items }, cancellationToken);

    public Task<StockApiResult> ReleaseAsync(string orderCode, IReadOnlyList<StockApiLine> items, bool requireReserved, CancellationToken cancellationToken = default) =>
        SendAsync("release", new { orderCode, items, requireReserved }, cancellationToken);

    public Task<StockApiResult> ReceiveAsync(string receiptCode, IReadOnlyList<StockApiLine> items, CancellationToken cancellationToken = default) =>
        SendAsync("receive", new { receiptCode, items }, cancellationToken);

    public Task<StockApiResult> UnreceiveAsync(string receiptCode, IReadOnlyList<StockApiLine> items, CancellationToken cancellationToken = default) =>
        SendAsync("unreceive", new { receiptCode, items }, cancellationToken);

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
    public static List<StockApiLine> StockLines(this IEnumerable<ChiTietDonHang> details) =>
        details.Select(detail => new StockApiLine(detail.SanPhamId, detail.MauSac, detail.SoLuong)).ToList();

    public static bool IsUnavailable(Exception exception) =>
        exception is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException;

    // Trả kho sau khi đơn đã hủy/hoàn xong ở database đơn hàng. CatalogService không phản hồi thì ghi log để xử lý tay
    // (gọi lại an toàn nhờ sổ theo mã đơn); tự thử lại cần hàng đợi/outbox — ngoài phạm vi bản thử.
    public static async Task ReleaseQuietlyAsync(this IStockApiClient stock, string orderCode, IReadOnlyList<StockApiLine> items,
        bool requireReserved, ILogger logger)
    {
        if (items.Count == 0) return;
        try
        {
            var result = await stock.ReleaseAsync(orderCode, items, requireReserved, CancellationToken.None);
            if (!result.Success)
                logger.LogError("CatalogService refused to release stock of order {OrderCode}: {Message}", orderCode, result.Message);
        }
        catch (Exception exception) when (IsUnavailable(exception))
        {
            logger.LogError(exception, "Could not release stock of order {OrderCode} at CatalogService; release it manually.", orderCode);
        }
    }
}
