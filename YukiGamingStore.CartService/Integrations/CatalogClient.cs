using System.Net;
using System.Net.Http.Json;

namespace YukiGamingStore.CartService.Integrations;

public sealed class CatalogClient(HttpClient httpClient) : ICatalogClient
{
    public async Task<CatalogProductDto?> GetCartProductAsync(
        long productId,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync(
            $"api/catalog/products/{productId}/cart", cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<CatalogProductDto>(cancellationToken);
    }
}
