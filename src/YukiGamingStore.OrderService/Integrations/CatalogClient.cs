using System.Net.Http.Json;

namespace YukiGamingStore.OrderService.Integrations;

public sealed class CatalogClient(HttpClient httpClient) : ICatalogClient
{
    public async Task<IReadOnlyList<CatalogProduct>> GetProductsAsync(IReadOnlyList<long> ids, CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync("api/catalog/products/cart-batch", new { ids }, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<List<CatalogProduct>>(cancellationToken)
            ?? throw new HttpRequestException("CatalogService returned an empty product list.");
    }

    public Task<StockResult> ReserveAsync(string orderCode, IReadOnlyList<StockLine> items, CancellationToken cancellationToken) =>
        PostAsync("api/catalog/stock/reserve", new { orderCode, items }, cancellationToken);

    public Task<StockResult> ReleaseAsync(string orderCode, IReadOnlyList<StockLine> items, bool requireReserved,
        CancellationToken cancellationToken) =>
        PostAsync("api/catalog/stock/release", new { orderCode, items, requireReserved }, cancellationToken);

    private async Task<StockResult> PostAsync(string uri, object body, CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(uri, body, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<StockResult>(cancellationToken)
            ?? throw new HttpRequestException($"CatalogService returned an empty response for '{uri}'.");
    }
}
