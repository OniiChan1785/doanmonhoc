namespace YukiGamingStore.OrderService.DTOs;

public sealed class CreateOrderItemRequest
{
    public long ProductId { get; init; }
    public string ProductName { get; init; } = "";
    public string? ProductImage { get; init; }
    public string? Color { get; init; }
    public int Quantity { get; init; }
    public decimal UnitPrice { get; init; }
}

public sealed class CreateOrderRequest
{
    public string OrderCode { get; init; } = "";
    public long UserId { get; init; }
    public string RecipientName { get; init; } = "";
    public string RecipientPhone { get; init; } = "";
    public string? RecipientEmail { get; init; }
    public string DeliveryAddress { get; init; } = "";
    public string? Province { get; init; }
    public string? District { get; init; }
    public string? Ward { get; init; }
    public decimal ShippingFee { get; init; }
    public decimal Discount { get; init; }
    public string? CouponCode { get; init; }
    public string PaymentMethod { get; init; } = "cod";
    public string? Note { get; init; }
    public List<CreateOrderItemRequest> Items { get; init; } = new();
}

public sealed record OrderItemDto(
    long Id,
    long ProductId,
    string ProductName,
    string? ProductImage,
    string? Color,
    int Quantity,
    decimal UnitPrice,
    decimal LineTotal);

public sealed record OrderDto(
    long Id,
    string OrderCode,
    long? UserId,
    string RecipientName,
    string RecipientPhone,
    string? RecipientEmail,
    string DeliveryAddress,
    string? Province,
    string? District,
    string? Ward,
    decimal Subtotal,
    decimal ShippingFee,
    decimal Discount,
    decimal Total,
    string PaymentMethod,
    string PaymentStatus,
    string OrderStatus,
    string? Note,
    string? Carrier,
    string? TrackingCode,
    DateTime? CreatedAt,
    DateTime? UpdatedAt,
    IReadOnlyList<OrderItemDto> Items);

public sealed record OrderOperationResult(
    bool Success,
    string? Message,
    OrderDto? Order);
