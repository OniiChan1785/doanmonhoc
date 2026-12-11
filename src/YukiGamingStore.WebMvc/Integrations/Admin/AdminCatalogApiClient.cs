using System.Net;
using System.Net.Http.Json;
using YukiGamingStore.Models;

namespace YukiGamingStore.Integrations.Admin;

// Trang admin đọc/ghi dữ liệu sản phẩm qua API quản trị của CatalogService (api/catalog/admin/...), không chạm
// database của CatalogService. JSON trả về đúng hình dạng model của WebMvc nên các view admin giữ nguyên.
public sealed class AdminCatalogApiClient(HttpClient httpClient)
{
    private const string Base = "api/catalog/admin";

    public async Task<List<SanPham>> ProductsAsync(string? query = null, int? take = null, int? lowStock = null, CancellationToken cancellationToken = default)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(query)) parts.Add("q=" + Uri.EscapeDataString(query.Trim()));
        if (take is { } t) parts.Add("take=" + t);
        if (lowStock is { } l) parts.Add("lowStock=" + l);
        return await GetAsync<List<SanPham>>($"{Base}/products{(parts.Count > 0 ? "?" + string.Join("&", parts) : "")}", cancellationToken);
    }

    public Task<ProductStats> ProductStatsAsync(int lowStock, CancellationToken cancellationToken = default) =>
        GetAsync<ProductStats>($"{Base}/products/stats?lowStock={lowStock}", cancellationToken);

    public async Task<List<SanPham>> ProductsByIdsAsync(IEnumerable<long> ids, CancellationToken cancellationToken = default) =>
        await PostAsync<List<SanPham>>($"{Base}/products/by-ids", new { ids = ids.Distinct().ToList() }, cancellationToken);

    public Task<SanPham?> ProductAsync(long id, CancellationToken cancellationToken = default) =>
        GetOptionalAsync<SanPham>($"{Base}/products/{id}", cancellationToken);

    public Task<AdminSaveApiResult> SaveProductAsync(long? id, object request, CancellationToken cancellationToken = default) =>
        id is null
            ? PostAsync<AdminSaveApiResult>($"{Base}/products", request, cancellationToken)
            : SendAsync<AdminSaveApiResult>(HttpMethod.Put, $"{Base}/products/{id}", request, cancellationToken);

    public Task DeleteProductAsync(long id, CancellationToken cancellationToken = default) =>
        PostAsync<object>($"{Base}/products/{id}/delete", new { }, cancellationToken);

    public Task ToggleProductAsync(long id, CancellationToken cancellationToken = default) =>
        PostAsync<object>($"{Base}/products/{id}/toggle", new { }, cancellationToken);

    public Task<List<DanhMuc>> CategoriesAsync(bool activeOnly, CancellationToken cancellationToken = default) =>
        GetAsync<List<DanhMuc>>($"{Base}/categories?activeOnly={(activeOnly ? "true" : "false")}", cancellationToken);

    public Task<Dictionary<long, int>> CategoryProductCountsAsync(CancellationToken cancellationToken = default) =>
        GetAsync<Dictionary<long, int>>($"{Base}/categories/product-counts", cancellationToken);

    public Task<DanhMuc?> CategoryAsync(long id, CancellationToken cancellationToken = default) =>
        GetOptionalAsync<DanhMuc>($"{Base}/categories/{id}", cancellationToken);

    public Task<AdminSaveApiResult> SaveCategoryAsync(long? id, string ten, string slug, string? moTa, int thuTu, CancellationToken cancellationToken = default)
    {
        var body = new { ten, slug, moTa, thuTu };
        return id is null
            ? PostAsync<AdminSaveApiResult>($"{Base}/categories", body, cancellationToken)
            : SendAsync<AdminSaveApiResult>(HttpMethod.Put, $"{Base}/categories/{id}", body, cancellationToken);
    }

    public Task ToggleCategoryAsync(long id, CancellationToken cancellationToken = default) =>
        PostAsync<object>($"{Base}/categories/{id}/toggle", new { }, cancellationToken);

    public Task<List<ThuongHieu>> BrandsAsync(bool activeOnly, CancellationToken cancellationToken = default) =>
        GetAsync<List<ThuongHieu>>($"{Base}/brands?activeOnly={(activeOnly ? "true" : "false")}", cancellationToken);

    public Task<List<SanPham2nd>> SecondHandAsync(string? query, CancellationToken cancellationToken = default) =>
        GetAsync<List<SanPham2nd>>($"{Base}/second-hand{(string.IsNullOrWhiteSpace(query) ? "" : "?q=" + Uri.EscapeDataString(query.Trim()))}", cancellationToken);

    public Task<SanPham2nd?> SecondHandItemAsync(long id, CancellationToken cancellationToken = default) =>
        GetOptionalAsync<SanPham2nd>($"{Base}/second-hand/{id}", cancellationToken);

    public Task<AdminSaveApiResult> SaveSecondHandAsync(long? id, SanPham2nd item, CancellationToken cancellationToken = default) =>
        id is null
            ? PostAsync<AdminSaveApiResult>($"{Base}/second-hand", item, cancellationToken)
            : SendAsync<AdminSaveApiResult>(HttpMethod.Put, $"{Base}/second-hand/{id}", item, cancellationToken);

    public Task ToggleSecondHandAsync(long id, CancellationToken cancellationToken = default) =>
        PostAsync<object>($"{Base}/second-hand/{id}/toggle", new { }, cancellationToken);

    private async Task<T> GetAsync<T>(string uri, CancellationToken cancellationToken) =>
        await httpClient.GetFromJsonAsync<T>(uri, cancellationToken)
        ?? throw new HttpRequestException($"CatalogService returned an empty response for '{uri}'.");

    private async Task<T?> GetOptionalAsync<T>(string uri, CancellationToken cancellationToken) where T : class
    {
        using var response = await httpClient.GetAsync(uri, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>(cancellationToken);
    }

    private Task<T> PostAsync<T>(string uri, object body, CancellationToken cancellationToken) =>
        SendAsync<T>(HttpMethod.Post, uri, body, cancellationToken);

    private async Task<T> SendAsync<T>(HttpMethod method, string uri, object body, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(method, uri) { Content = JsonContent.Create(body) };
        using var response = await httpClient.SendAsync(message, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>(cancellationToken)
            ?? throw new HttpRequestException($"CatalogService returned an empty response for '{uri}'.");
    }
}

public sealed record ProductStats(int ProductCount, int LowStock);

public sealed record AdminSaveApiResult(bool Success, string? Message, long Id, List<string>? RemovedImages, bool NotFound);
