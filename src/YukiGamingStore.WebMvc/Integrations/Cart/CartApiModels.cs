namespace YukiGamingStore.Integrations.Cart;

public sealed class CartItemApiModel
{
    public int Id { get; init; }
    public long ProductId { get; init; }
    public string Name { get; init; } = "";
    public string Slug { get; init; } = "";
    public string? Image { get; init; }
    public string? Brand { get; init; }
    public decimal Price { get; init; }
    public int Quantity { get; init; }
    public string? Color { get; init; }
}

public class CartSnapshotApiRequest
{
    public List<CartItemApiModel> Items { get; init; } = new();
    public string? CouponCode { get; init; }
    public decimal CouponDiscount { get; init; }
}

public sealed class AddCartItemApiRequest : CartSnapshotApiRequest
{
    public long ProductId { get; init; }
    public int Quantity { get; init; }
    public string? Color { get; init; }
}

public sealed class UpdateCartItemApiRequest : CartSnapshotApiRequest
{
    public int Quantity { get; init; }
}

public sealed class ApplyCouponApiRequest : CartSnapshotApiRequest
{
    public string? Code { get; init; }
}

public sealed class CartTotalsApiModel
{
    public decimal Subtotal { get; init; }
    public decimal ShippingFee { get; init; }
    public decimal Discount { get; init; }
    public decimal Total { get; init; }
}

public sealed class CartStateApiModel
{
    public List<CartItemApiModel> Items { get; init; } = new();
    public CartTotalsApiModel Totals { get; init; } = new();
    public int CartCount { get; init; }
    public string? CouponCode { get; init; }
    public decimal CouponDiscount { get; init; }
}

public sealed class CartApiResult
{
    public bool Success { get; init; }
    public string? Message { get; init; }
    public CartStateApiModel? Data { get; init; }
    public List<string>? Notices { get; init; }
}
