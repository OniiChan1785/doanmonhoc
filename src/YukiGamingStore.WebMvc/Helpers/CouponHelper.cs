using Microsoft.EntityFrameworkCore;
using YukiGamingStore.Models;

namespace YukiGamingStore.Helpers;

// Gom logic kiểm tra mã giảm giá dùng chung cho giỏ hàng, thanh toán và việc
// tự kiểm tra lại mã đang áp dụng mỗi khi tải trang (đơn thay đổi có thể khiến mã hết hiệu lực).
public static class CouponHelper
{
    public record Result(bool Success, string? Message, decimal Discount);

    public static async Task<Result> ValidateAsync(
        YukiDbContext db, string? rawCode, decimal subtotal, CancellationToken cancellationToken = default)
    {
        var code = (rawCode ?? "").Trim();
        if (code.Length == 0) return new Result(false, "Vui lòng nhập mã.", 0);

        var mg = await db.MaGiamGias.AsNoTracking()
            .FirstOrDefaultAsync(m => m.MaCode == code && m.TrangThai && m.DeletedAt == null, cancellationToken);
        if (mg == null) return new Result(false, "Mã giảm giá không hợp lệ.", 0);

        var today = DateTime.Today;
        if (mg.NgayBatDau.HasValue && mg.NgayBatDau.Value.Date > today)
            return new Result(false, "Mã chưa đến ngày sử dụng.", 0);
        if (mg.NgayHetHan.HasValue && mg.NgayHetHan.Value.Date < today)
            return new Result(false, "Mã đã hết hạn.", 0);
        if (subtotal < mg.GiaTriDonToiThieu)
            return new Result(false, $"Đơn tối thiểu {ViewHelpers.Vnd(mg.GiaTriDonToiThieu)} để dùng mã.", 0);
        if (mg.SoLanSuDungToiDa.HasValue && mg.SoLanDaDung >= mg.SoLanSuDungToiDa.Value)
            return new Result(false, "Mã đã hết lượt sử dụng.", 0);

        var discount = mg.Loai == "phan_tram" ? subtotal * mg.GiaTri / 100m : mg.GiaTri;
        if (discount > subtotal) discount = subtotal;
        return new Result(true, $"Áp dụng mã thành công! Giảm {ViewHelpers.Vnd(discount)}.", discount);
    }

    // Gọi ở đầu mỗi trang có hiển thị tổng tiền (giỏ hàng, thanh toán): nếu session đang giữ
    // một mã mà nay không còn hợp lệ (hết hạn, hết lượt, đơn không còn đủ tối thiểu do bớt hàng...)
    // thì tự gỡ mã và trả về lý do để hiển thị cho khách, thay vì âm thầm giữ số liệu cũ.
    public static async Task<string?> RevalidateSessionCouponAsync(
        YukiDbContext db, ISession session, decimal subtotal, CancellationToken cancellationToken = default)
    {
        var code = CartHelper.CouponCode(session);
        if (string.IsNullOrWhiteSpace(code)) return null;

        var result = await ValidateAsync(db, code, subtotal, cancellationToken);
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
