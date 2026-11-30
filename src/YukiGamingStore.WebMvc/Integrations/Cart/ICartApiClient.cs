using YukiGamingStore.Models;

namespace YukiGamingStore.Integrations.Cart;

public interface ICartApiClient
{
    Task<CartApiResult> AddItemAsync(
        IReadOnlyList<CartItem> items,
        long productId,
        int quantity,
        string? color,
        string? couponCode,
        decimal couponDiscount,
        CancellationToken cancellationToken);

    Task<CartApiResult> UpdateItemAsync(
        IReadOnlyList<CartItem> items,
        int itemId,
        int quantity,
        string? couponCode,
        decimal couponDiscount,
        CancellationToken cancellationToken);

    Task<CartApiResult> RemoveItemAsync(
        IReadOnlyList<CartItem> items,
        int itemId,
        string? couponCode,
        decimal couponDiscount,
        CancellationToken cancellationToken);

    Task<CartApiResult> CalculateAsync(
        IReadOnlyList<CartItem> items,
        string? couponCode,
        decimal couponDiscount,
        CancellationToken cancellationToken);

    // Đồng bộ giỏ trong session với catalog hiện tại (giá, tồn kho, ngừng bán); Notices liệt kê những gì đã đổi.
    Task<CartApiResult> RefreshAsync(
        IReadOnlyList<CartItem> items,
        string? couponCode,
        decimal couponDiscount,
        CancellationToken cancellationToken);

    Task<CartApiResult> ApplyCouponAsync(
        IReadOnlyList<CartItem> items,
        string? code,
        string? couponCode,
        decimal couponDiscount,
        CancellationToken cancellationToken);
}
