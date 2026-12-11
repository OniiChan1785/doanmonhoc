namespace YukiGamingStore.OrderService.Integrations;

// Mã giảm giá thuộc database riêng của CartService (Database per Service): OrderService không còn
// đọc/ghi bảng ma_giam_gias mà gọi API của CartService qua client này.
public interface ICouponClient
{
    // Bước 1 của saga đặt hàng: giữ 1 lượt mã cho mã đơn (gọi lại cùng mã đơn chỉ tính 1 lần).
    Task<CouponClaimResult> ClaimAsync(string code, decimal subtotal, string orderCode, CancellationToken cancellationToken);

    // Bước bù trừ: trả lượt đã giữ khi đặt đơn thất bại hoặc đơn bị hủy (gọi lại nhiều lần vẫn chỉ trả 1 lần).
    Task<bool> ReleaseAsync(string orderCode, CancellationToken cancellationToken);
}

public sealed class CouponClaimResult
{
    public bool Success { get; init; }
    public string? Message { get; init; }
    public decimal Discount { get; init; }
    public long? CouponId { get; init; }
}
