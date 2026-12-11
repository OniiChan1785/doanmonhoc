using System.Net;
using System.Net.Http.Json;
using YukiGamingStore.Models;

namespace YukiGamingStore.Integrations.Storefront;

// Các trang phía khách đọc/ghi dữ liệu sản phẩm và đơn hàng qua API của CatalogService/OrderService
// (api/catalog/storefront/..., api/orders/storefront/...), không chạm database của 2 service đó.
// JSON trả về đúng hình dạng model của WebMvc nên view giữ nguyên.
public interface IStorefrontApiClient
{
    Task<StorefrontHome> HomeAsync(CancellationToken cancellationToken);
    Task<StorefrontSitemap> SitemapAsync(CancellationToken cancellationToken);
    Task<StorefrontStats> StatsAsync(CancellationToken cancellationToken);
    // Kèm ảnh, màu, thương hiệu, danh mục; trả cả sản phẩm đã ẩn/xóa (bên gọi tự lọc).
    Task<List<SanPham>> ProductsByIdsAsync(IEnumerable<long> ids, CancellationToken cancellationToken);
    Task<int?> AddViewAsync(long productId, CancellationToken cancellationToken);
    Task<int?> AddSecondHandViewAsync(long productId, CancellationToken cancellationToken);
    Task<bool> ApplyReviewAsync(long productId, int newStars, int? oldStars, CancellationToken cancellationToken);

    Task<bool> HasPurchasedAsync(long userId, long productId, CancellationToken cancellationToken);
    Task<DonHang?> FindOrderForPaymentAsync(string compactCode, CancellationToken cancellationToken);
    Task<PaymentReceived> MarkPaidAsync(long orderId, CancellationToken cancellationToken);
    Task StartPreparingAsync(long orderId, CancellationToken cancellationToken);
}

public sealed record StorefrontHome(List<SanPham> SaleProducts, List<SanPham> FeaturedProducts, List<SanPham> TopSellers, List<DanhMuc> Categories);
public sealed record SitemapEntry(string Slug, DateTime? Modified);
public sealed record StorefrontSitemap(List<SitemapEntry> Products, List<SitemapEntry> SecondHand);
public sealed record StorefrontStats(int Products, int SecondHand, int Categories, int Brands);
public sealed record PaymentReceived(bool Accepted, DonHang? Order);

public sealed class StorefrontApiClient(HttpClient httpClient) : IStorefrontApiClient
{
    private const string Catalog = "api/catalog/storefront";
    private const string Orders = "api/orders/storefront";

    public Task<StorefrontHome> HomeAsync(CancellationToken cancellationToken) => GetAsync<StorefrontHome>($"{Catalog}/home", cancellationToken);
    public Task<StorefrontSitemap> SitemapAsync(CancellationToken cancellationToken) => GetAsync<StorefrontSitemap>($"{Catalog}/sitemap", cancellationToken);
    public Task<StorefrontStats> StatsAsync(CancellationToken cancellationToken) => GetAsync<StorefrontStats>($"{Catalog}/stats", cancellationToken);

    public async Task<List<SanPham>> ProductsByIdsAsync(IEnumerable<long> ids, CancellationToken cancellationToken)
    {
        var wanted = ids.Distinct().ToList();
        if (wanted.Count == 0) return new List<SanPham>();
        return await PostAsync<List<SanPham>>($"{Catalog}/products/by-ids", new { ids = wanted }, cancellationToken);
    }

    public Task<int?> AddViewAsync(long productId, CancellationToken cancellationToken) =>
        ViewsAsync($"{Catalog}/products/{productId}/view", cancellationToken);

    public Task<int?> AddSecondHandViewAsync(long productId, CancellationToken cancellationToken) =>
        ViewsAsync($"{Catalog}/products-2nd/{productId}/view", cancellationToken);

    public async Task<bool> ApplyReviewAsync(long productId, int newStars, int? oldStars, CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync($"{Catalog}/products/{productId}/review",
            new { newStars, oldStars }, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound) return false;
        response.EnsureSuccessStatusCode();
        return true;
    }

    public async Task<bool> HasPurchasedAsync(long userId, long productId, CancellationToken cancellationToken) =>
        (await GetAsync<PurchasedResponse>($"{Orders}/purchased?userId={userId}&productId={productId}", cancellationToken)).Purchased;

    public async Task<DonHang?> FindOrderForPaymentAsync(string compactCode, CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync($"{Orders}/payment/{Uri.EscapeDataString(compactCode)}", cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<DonHang>(cancellationToken);
    }

    public Task<PaymentReceived> MarkPaidAsync(long orderId, CancellationToken cancellationToken) =>
        PostAsync<PaymentReceived>($"{Orders}/{orderId}/paid", new { }, cancellationToken);

    public async Task StartPreparingAsync(long orderId, CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync($"{Orders}/{orderId}/start-preparing", new { }, cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    private async Task<int?> ViewsAsync(string uri, CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(uri, new { }, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ViewsResponse>(cancellationToken))?.Views;
    }

    private async Task<T> GetAsync<T>(string uri, CancellationToken cancellationToken) =>
        await httpClient.GetFromJsonAsync<T>(uri, cancellationToken)
        ?? throw new HttpRequestException($"Service returned an empty response for '{uri}'.");

    private async Task<T> PostAsync<T>(string uri, object body, CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(uri, body, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>(cancellationToken)
            ?? throw new HttpRequestException($"Service returned an empty response for '{uri}'.");
    }

    private sealed record PurchasedResponse(bool Purchased);
    private sealed record ViewsResponse(int Views);
}
