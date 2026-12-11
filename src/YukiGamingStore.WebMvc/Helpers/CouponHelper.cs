using YukiGamingStore.Integrations.Coupons;

namespace YukiGamingStore.Helpers;

// Gom logic kiểm tra mã giảm giá dùng chung cho giỏ hàng, thanh toán và việc
// tự kiểm tra lại mã đang áp dụng mỗi khi tải trang (đơn thay đổi có thể khiến mã hết hiệu lực).
// Mã giảm giá thuộc database riêng của CartService: ở đây chỉ gọi API kiểm tra (không giữ lượt).
public static class CouponHelper
{
    // Unavailable: CartService không phản hồi, chưa biết mã đúng hay sai.
    public record Result(bool Success, string? Message, decimal Discount, bool Unavailable = false);

    public const string UnavailableMessage =
        "Chưa kiểm tra được mã giảm giá vì dịch vụ mã giảm giá tạm thời không phản hồi. Vui lòng thử lại sau.";

    public static async Task<Result> ValidateAsync(
        ICouponApiClient coupons, string? rawCode, decimal subtotal, CancellationToken cancellationToken = default)
    {
        var code = (rawCode ?? "").Trim();
        if (code.Length == 0) return new Result(false, "Vui lòng nhập mã.", 0);

        try
        {
            var check = await coupons.CheckAsync(code, subtotal, cancellationToken);
            return check.Valid
                ? new Result(true, check.Message, Math.Min(check.Discount, subtotal))
                : new Result(false, check.Message ?? "Mã giảm giá không hợp lệ.", 0);
        }
        catch (Exception exception) when (CouponApiClientExtensions.IsUnavailable(exception) && !cancellationToken.IsCancellationRequested)
        {
            return new Result(false, UnavailableMessage, 0, Unavailable: true);
        }
    }

    // Gọi ở đầu mỗi trang có hiển thị tổng tiền (giỏ hàng, thanh toán): nếu session đang giữ
    // một mã mà nay không còn hợp lệ (hết hạn, hết lượt, đơn không còn đủ tối thiểu do bớt hàng...)
    // thì tự gỡ mã và trả về lý do để hiển thị cho khách, thay vì âm thầm giữ số liệu cũ.
    // CartService tạm không phản hồi: giữ nguyên mã (chưa biết mã sai), lúc đặt hàng sẽ kiểm tra lại.
    public static async Task<string?> RevalidateSessionCouponAsync(
        ICouponApiClient coupons, ISession session, decimal subtotal, CancellationToken cancellationToken = default)
    {
        var code = CartHelper.CouponCode(session);
        if (string.IsNullOrWhiteSpace(code)) return null;

        var result = await ValidateAsync(coupons, code, subtotal, cancellationToken);
        if (result.Unavailable) return null;
        if (result.Success)
        {
            // Đơn hàng thay đổi có thể làm số tiền giảm thay đổi (ví dụ giảm theo %) — cập nhật lại cho đúng.
            CartHelper.SetCoupon(session, code.Trim(), result.Discount);
            return null;
        }

        CartHelper.ClearCoupon(session);
        return $"Mã \"{code}\" không còn áp dụng được ({result.Message}) nên đã được gỡ khỏi đơn.";
    }
}
