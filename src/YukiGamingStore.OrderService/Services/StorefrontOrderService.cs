using Microsoft.EntityFrameworkCore;
using YukiGamingStore.OrderService.Data;
using YukiGamingStore.OrderService.Models;

namespace YukiGamingStore.OrderService.Services;

// Nghiệp vụ đơn hàng cho trang phía khách của WebMvc: quyền đánh giá sản phẩm và ghi nhận thanh toán VietQR.
// Database per Service: WebMvc không còn đọc/ghi thẳng bảng don_hangs.
public sealed class StorefrontOrderService(OrderDbContext db)
{
    // Chỉ khách đã mua VÀ đã nhận hàng (trạng thái "đã giao") mới được đánh giá sản phẩm đó.
    public Task<bool> HasPurchasedAsync(long userId, long productId, CancellationToken cancellationToken) =>
        db.DonHangs.AnyAsync(order => order.TaiKhoanId == userId && order.DeletedAt == null && order.TrangThaiDonHang == "da_giao"
            && db.ChiTietDonHangs.Any(line => line.DonHangId == order.Id && line.SanPhamId == productId), cancellationToken);

    // Đơn khớp mã trong nội dung chuyển khoản VietQR (mã đơn bỏ dấu "-").
    public Task<DonHang?> FindForPaymentAsync(string compactCode, CancellationToken cancellationToken) =>
        db.DonHangs.AsNoTracking().FirstOrDefaultAsync(
            order => order.DeletedAt == null && order.MaDonHang.Replace("-", "") == compactCode, cancellationToken);

    // Ghi nhận đã thanh toán bằng 1 câu UPDATE có điều kiện "chưa thanh toán, chưa hủy/hoàn tiền":
    // "Chờ xác nhận" -> "Đang chuẩn bị". Hủy đơn cũng khóa đúng dòng này nên hai việc không thể cùng thành công.
    public async Task<PaymentReceivedResult> MarkPaidAsync(long id, CancellationToken cancellationToken)
    {
        var now = DateTime.Now;
        var accepted = await db.DonHangs
            .Where(order => order.Id == id && order.TrangThaiThanhToan != "da_thanh_toan"
                && order.TrangThaiDonHang != "da_huy" && order.TrangThaiDonHang != "da_hoan_tien")
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(order => order.TrangThaiThanhToan, "da_thanh_toan")
                .SetProperty(order => order.TrangThaiDonHang, order => order.TrangThaiDonHang == "cho_xac_nhan" ? "dang_chuan_bi" : order.TrangThaiDonHang)
                .SetProperty(order => order.UpdatedAt, now), cancellationToken);
        var current = await db.DonHangs.AsNoTracking().FirstOrDefaultAsync(order => order.Id == id, cancellationToken);
        return new PaymentReceivedResult(accepted == 1, current);
    }

    // Đơn đã trả tiền thì tự xác nhận: "Chờ xác nhận" -> "Đang chuẩn bị". Không đụng đơn admin đã chuyển bước khác.
    public Task<int> StartPreparingAsync(long id, CancellationToken cancellationToken)
    {
        var now = DateTime.Now;
        return db.DonHangs
            .Where(order => order.Id == id && order.TrangThaiDonHang == "cho_xac_nhan" && order.TrangThaiThanhToan == "da_thanh_toan")
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(order => order.TrangThaiDonHang, "dang_chuan_bi")
                .SetProperty(order => order.UpdatedAt, now), cancellationToken);
    }
}

public sealed record PaymentReceivedResult(bool Accepted, DonHang? Order);
