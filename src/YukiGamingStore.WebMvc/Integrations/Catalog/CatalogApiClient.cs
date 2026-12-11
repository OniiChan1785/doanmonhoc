using System.Globalization;
using System.Net;
using System.Net.Http.Json;

namespace YukiGamingStore.Integrations.Catalog;

public sealed class CatalogApiClient(HttpClient httpClient) : ICatalogApiClient
{
    public Task<PagedCatalogResponse<ProductApiItem>> GetProductsAsync(
        CatalogQuery query,
        CancellationToken cancellationToken) =>
        GetRequiredAsync<PagedCatalogResponse<ProductApiItem>>(
            BuildListUri("api/catalog/products", query), cancellationToken);

    public Task<ProductApiDetail?> GetProductAsync(string slug, CancellationToken cancellationToken) =>
        GetOptionalAsync<ProductApiDetail>(
            $"api/catalog/products/{Uri.EscapeDataString(slug)}", cancellationToken);

    public Task<PagedCatalogResponse<SecondHandProductApiItem>> GetSecondHandProductsAsync(
        CatalogQuery query,
        CancellationToken cancellationToken) =>
        GetRequiredAsync<PagedCatalogResponse<SecondHandProductApiItem>>(
            BuildListUri("api/catalog/products-2nd", query), cancellationToken);

    public Task<SecondHandPageApiResponse> GetSecondHandPageAsync(
        CatalogQuery query,
        CancellationToken cancellationToken) =>
        GetRequiredAsync<SecondHandPageApiResponse>(
            BuildListUri("api/catalog/products-2nd/page", query), cancellationToken);

    public Task<SecondHandProductApiDetail?> GetSecondHandProductAsync(
        string slug,
        CancellationToken cancellationToken) =>
        GetOptionalAsync<SecondHandProductApiDetail>(
            $"api/catalog/products-2nd/{Uri.EscapeDataString(slug)}", cancellationToken);

    public async Task<IReadOnlyList<CategoryApiItem>> GetCategoriesAsync(CancellationToken cancellationToken) =>
        await GetRequiredAsync<List<CategoryApiItem>>("api/catalog/categories", cancellationToken);

    public async Task<IReadOnlyList<BrandApiItem>> GetBrandsAsync(CancellationToken cancellationToken) =>
        await GetRequiredAsync<List<BrandApiItem>>("api/catalog/brands", cancellationToken);

    private async Task<T> GetRequiredAsync<T>(string uri, CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync(uri, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>(cancellationToken)
            ?? throw new HttpRequestException($"CatalogService returned an empty response for '{uri}'.");
    }

    private async Task<T?> GetOptionalAsync<T>(string uri, CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync(uri, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return default;

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>(cancellationToken);
    }

    private static string BuildListUri(string path, CatalogQuery query)
    {
        var parameters = new List<KeyValuePair<string, string?>>
        {
            new("q", query.Q),
            new("category", query.Category),
            new("brand", query.Brand),
            new("price_min", query.PriceMin?.ToString(CultureInfo.InvariantCulture)),
            new("price_max", query.PriceMax?.ToString(CultureInfo.InvariantCulture)),
            new("tag", query.Tag),
            new("sort", query.Sort),
            new("page", query.Page.ToString(CultureInfo.InvariantCulture)),
            new("pageSize", query.PageSize.ToString(CultureInfo.InvariantCulture))
        };

        var queryString = string.Join("&", parameters
            .Where(parameter => !string.IsNullOrWhiteSpace(parameter.Value))
            .Select(parameter =>
                $"{Uri.EscapeDataString(parameter.Key)}={Uri.EscapeDataString(parameter.Value!)}"));

        return string.IsNullOrEmpty(queryString) ? path : $"{path}?{queryString}";
    }
}
