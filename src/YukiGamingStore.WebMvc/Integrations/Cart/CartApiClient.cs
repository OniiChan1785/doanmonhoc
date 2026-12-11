using System.Net.Http.Json;
using YukiGamingStore.Models;

namespace YukiGamingStore.Integrations.Cart;

public sealed class CartApiClient(HttpClient httpClient) : ICartApiClient
{
    private static string Base(string cartKey) => $"api/cart/store/{Uri.EscapeDataString(cartKey)}";

    public Task<CartApiResult> GetAsync(string cartKey, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Get, Base(cartKey), null, cancellationToken);

    public Task<CartApiResult> AddItemAsync(string cartKey, long productId, int quantity, string? color,
        CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, $"{Base(cartKey)}/items",
            new { productId, quantity, color }, cancellationToken);

    public Task<CartApiResult> UpdateItemAsync(string cartKey, int itemId, int quantity, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Put, $"{Base(cartKey)}/items/{itemId}", new { quantity }, cancellationToken);

    public Task<CartApiResult> RemoveItemAsync(string cartKey, int itemId, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, $"{Base(cartKey)}/items/{itemId}/remove", null, cancellationToken);

    public Task<CartApiResult> ApplyCouponAsync(string cartKey, string? code, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, $"{Base(cartKey)}/coupon", new { code }, cancellationToken);

    public Task<CartApiResult> RefreshAsync(string cartKey, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, $"{Base(cartKey)}/refresh", null, cancellationToken);

    public Task<CartApiResult> ReplaceAsync(string cartKey, IReadOnlyList<CartItem> items, string? couponCode,
        decimal couponDiscount, bool merge, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Put, merge ? Base(cartKey) + "?merge=true" : Base(cartKey), new CartSnapshotApiRequest
        {
            Items = MapItems(items),
            CouponCode = couponCode,
            CouponDiscount = couponDiscount
        }, cancellationToken);

    public Task<CartApiResult> ClearAsync(string cartKey, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, $"{Base(cartKey)}/clear", null, cancellationToken);

    public Task<CartApiResult> MergeAsync(string cartKey, string fromKey, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, $"{Base(cartKey)}/merge", new { fromKey }, cancellationToken);

    private async Task<CartApiResult> SendAsync(
        HttpMethod method,
        string uri,
        object? request,
        CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(method, uri);
        if (request is not null)
            message.Content = JsonContent.Create(request, request.GetType());
        using var response = await httpClient.SendAsync(message, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<CartApiResult>(cancellationToken)
            ?? throw new HttpRequestException($"CartService returned an empty response for '{uri}'.");
    }

    private static List<CartItemApiModel> MapItems(IEnumerable<CartItem> items) =>
        items.Select(item => new CartItemApiModel
        {
            Id = item.Id,
            ProductId = item.SanPhamId,
            Name = item.Ten,
            Slug = item.Slug,
            Image = item.Anh,
            Brand = item.ThuongHieu,
            Price = item.Gia,
            Quantity = item.SoLuong,
            Color = item.MauSac
        }).ToList();
}
