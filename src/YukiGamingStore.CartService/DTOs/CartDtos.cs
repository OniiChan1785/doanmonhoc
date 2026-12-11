namespace YukiGamingStore.CartService.DTOs;

public sealed class CartItemDto
{
    public int Id { get; init; }
    public long ProductId { get; init; }
    public string Name { get; init; } = "";
    public string Slug { get; init; } = "";
    public string? Image { get; init; }
    public string? Brand { get; init; }
    public decimal Price { get; init; }
    public int Quantity { get; set; }
    public string? Color { get; init; }
    public decimal LineTotal => Price * Quantity;
}

public class CartSnapshotRequest
{
    public List<CartItemDto> Items { get; init; } = new();
    public string? CouponCode { get; init; }
    public decimal CouponDiscount { get; init; }
}

public sealed class AddCartItemRequest : CartSnapshotRequest
{
    public long ProductId { get; init; }
    public int Quantity { get; init; } = 1;
    public string? Color { get; init; }
}

public sealed class UpdateCartItemRequest : CartSnapshotRequest
{
    public int Quantity { get; init; } = 1;
}

public sealed class ApplyCouponRequest : CartSnapshotRequest
{
    public string? Code { get; init; }
}

public sealed record CartTotalsDto(
    decimal Subtotal,
    decimal ShippingFee,
    decimal Discount,
    decimal Total);

public sealed record CartStateDto(
    IReadOnlyList<CartItemDto> Items,
    CartTotalsDto Totals,
    int CartCount,
    string? CouponCode,
    decimal CouponDiscount);

// Notices: các thay đổi khi đồng bộ giỏ với catalog (giá đổi, hết hàng, ngừng bán...) để WebMvc báo cho khách.
public sealed record CartOperationResult(
    bool Success,
    string? Message,
    CartStateDto? Data,
    IReadOnlyList<string>? Notices = null);

// Giỏ lưu ở CartService (api/cart/store/{cartKey}/...): WebMvc chỉ gửi thao tác, không gửi cả giỏ.
public sealed record StoredAddItemRequest(long ProductId, int Quantity = 1, string? Color = null);

public sealed record StoredQuantityRequest(int Quantity = 1);

public sealed record StoredCouponRequest(string? Code);

// Gộp giỏ khách (FromKey = g-...) vào giỏ tài khoản khi khách đăng nhập.
public sealed record MergeCartRequest(string FromKey);
