namespace YukiGamingStore.Integrations.Orders;

public sealed class CreateOrderItemApiRequest
{
    public long ProductId { get; init; }
    public string ProductName { get; init; } = "";
    public string? ProductImage { get; init; }
    public string? Color { get; init; }
    public int Quantity { get; init; }
    public decimal UnitPrice { get; init; }
}

public sealed class CreateOrderApiRequest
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
    public List<CreateOrderItemApiRequest> Items { get; init; } = new();
}

public sealed class OrderItemApiModel
{
    public long Id { get; init; }
    public long ProductId { get; init; }
    public string ProductName { get; init; } = "";
    public string? ProductImage { get; init; }
    public string? Color { get; init; }
    public int Quantity { get; init; }
    public decimal UnitPrice { get; init; }
    public decimal LineTotal { get; init; }
}

public sealed class OrderApiModel
{
    public long Id { get; init; }
    public string OrderCode { get; init; } = "";
    public long? UserId { get; init; }
    public string RecipientName { get; init; } = "";
    public string RecipientPhone { get; init; } = "";
    public string? RecipientEmail { get; init; }
    public string DeliveryAddress { get; init; } = "";
    public string? Province { get; init; }
    public string? District { get; init; }
    public string? Ward { get; init; }
    public decimal Subtotal { get; init; }
    public decimal ShippingFee { get; init; }
    public decimal Discount { get; init; }
    public decimal Total { get; init; }
    public string PaymentMethod { get; init; } = "cod";
    public string PaymentStatus { get; init; } = "chua_thanh_toan";
    public string OrderStatus { get; init; } = "cho_xac_nhan";
    public string? Carrier { get; init; }
    public string? TrackingCode { get; init; }
    public string? Note { get; init; }
    public DateTime? CreatedAt { get; init; }
    public DateTime? UpdatedAt { get; init; }
    public List<OrderItemApiModel> Items { get; init; } = new();
}

public sealed class OrderApiResult
{
    public bool Success { get; init; }
    public string? Message { get; init; }
    public OrderApiModel? Order { get; init; }
}
