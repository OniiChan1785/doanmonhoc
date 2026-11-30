using System.Net.Http.Json;
using YukiGamingStore.Models;

namespace YukiGamingStore.Integrations.Cart;

public sealed class CartApiClient(HttpClient httpClient) : ICartApiClient
{
    public Task<CartApiResult> AddItemAsync(
        IReadOnlyList<CartItem> items,
        long productId,
        int quantity,
        string? color,
        string? couponCode,
        decimal couponDiscount,
        CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, "api/cart/items", new AddCartItemApiRequest
        {
            Items = MapItems(items),
            ProductId = productId,
            Quantity = quantity,
            Color = color,
            CouponCode = couponCode,
            CouponDiscount = couponDiscount
        }, cancellationToken);

    public Task<CartApiResult> UpdateItemAsync(
        IReadOnlyList<CartItem> items,
        int itemId,
        int quantity,
        string? couponCode,
        decimal couponDiscount,
        CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Put, $"api/cart/items/{itemId}", new UpdateCartItemApiRequest
        {
            Items = MapItems(items),
            Quantity = quantity,
            CouponCode = couponCode,
            CouponDiscount = couponDiscount
        }, cancellationToken);

    public Task<CartApiResult> RemoveItemAsync(
        IReadOnlyList<CartItem> items,
        int itemId,
        string? couponCode,
        decimal couponDiscount,
        CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, $"api/cart/items/{itemId}/remove", new CartSnapshotApiRequest
        {
            Items = MapItems(items),
            CouponCode = couponCode,
            CouponDiscount = couponDiscount
        }, cancellationToken);

    public Task<CartApiResult> CalculateAsync(
        IReadOnlyList<CartItem> items,
        string? couponCode,
        decimal couponDiscount,
        CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, "api/cart/totals", new CartSnapshotApiRequest
        {
            Items = MapItems(items),
            CouponCode = couponCode,
            CouponDiscount = couponDiscount
        }, cancellationToken);

    public Task<CartApiResult> RefreshAsync(
        IReadOnlyList<CartItem> items,
        string? couponCode,
        decimal couponDiscount,
        CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, "api/cart/refresh", new CartSnapshotApiRequest
        {
            Items = MapItems(items),
            CouponCode = couponCode,
            CouponDiscount = couponDiscount
        }, cancellationToken);

    public Task<CartApiResult> ApplyCouponAsync(
        IReadOnlyList<CartItem> items,
        string? code,
        string? couponCode,
        decimal couponDiscount,
        CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, "api/cart/coupon", new ApplyCouponApiRequest
        {
            Items = MapItems(items),
            Code = code,
            CouponCode = couponCode,
            CouponDiscount = couponDiscount
        }, cancellationToken);

    private async Task<CartApiResult> SendAsync<TRequest>(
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
