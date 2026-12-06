using Microsoft.EntityFrameworkCore;
using YukiGamingStore.Models;

namespace YukiGamingStore.Helpers;

// Đơn hàng trừ kho lúc tạo; mọi thao tác đưa đơn ra/vào trạng thái "không còn giữ hàng"
// phải hoàn/trừ lại đúng số lượng, nếu không tồn kho sẽ lệch dần theo thời gian.
public static class OrderStock
{
    public static readonly string[] Statuses =
        { "cho_xac_nhan", "dang_chuan_bi", "dang_giao", "da_giao", "da_huy", "da_hoan_tien" };

    // Hãng vận chuyển chọn được khi nhập mã vận đơn (mã do hãng cấp, admin/nhân viên nhập tay).
    public static readonly string[] Carriers =
        { "Giao Hàng Nhanh (GHN)", "Giao Hàng Tiết Kiệm (GHTK)", "Viettel Post", "J&T Express", "VNPost", "Ninja Van", "Shop tự giao" };

    public static bool HoldsStock(string? status) => status is not ("da_huy" or "da_hoan_tien");

    // Trạng thái admin được chuyển tới từ trạng thái hiện tại: luồng giao hàng chỉ đi tới (được bỏ qua bước),
    // hủy được khi chưa giao, đã giao chỉ còn hoàn tiền; "da_huy"/"da_hoan_tien" là trạng thái cuối.
    // Chặn lùi để không phải đảo ngược thanh toán đã thu, lượt mã giảm giá và kho đã hoàn.
    public static IReadOnlyList<string> NextStatuses(string? current) => current switch
    {
        "cho_xac_nhan" => new[] { "dang_chuan_bi", "dang_giao", "da_giao", "da_huy" },
        "dang_chuan_bi" => new[] { "dang_giao", "da_giao", "da_huy" },
        "dang_giao" => new[] { "da_giao", "da_huy" },
        "da_giao" => new[] { "da_hoan_tien" },
        _ => Array.Empty<string>(),
    };

    public static bool CanChange(string? from, string to) => NextStatuses(from).Contains(to);

    // Đơn thanh toán online (QR/MoMo mô phỏng) mà khách chưa trả tiền thì chưa được giao: trước đây admin chuyển
    // "Đã giao" là thanh toán bị ghi "đã thu" như COD dù khách chưa trả gì (MarkPaymentPaidAsync).
    public static bool AwaitingOnlinePayment(DonHang order) =>
        order.PhuongThucThanhToan != "cod" && order.TrangThaiThanhToan != "da_thanh_toan";

    public static bool IsShippingStatus(string status) => status is "dang_giao" or "da_giao";

    // Các bước admin chọn được cho đơn này (luồng trạng thái + điều kiện thanh toán online).
    public static IReadOnlyList<string> NextStatuses(DonHang order) =>
        NextStatuses(order.TrangThaiDonHang)
            .Where(s => !(AwaitingOnlinePayment(order) && IsShippingStatus(s)))
            .ToList();

    public static async Task ReleaseAsync(YukiDbContext db, IEnumerable<ChiTietDonHang> items, CancellationToken cancellationToken = default)
    {
        // Hoàn kho theo Id sản phẩm tăng dần, cùng thứ tự khóa với lúc đặt hàng, tránh deadlock khi chạy song song.
        foreach (var item in items.OrderBy(i => i.SanPhamId))
        {
            await db.SanPhams.Where(sp => sp.Id == item.SanPhamId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(sp => sp.SoLuongTon, sp => sp.SoLuongTon + item.SoLuong)
                    .SetProperty(sp => sp.LuotBan, sp => sp.LuotBan > item.SoLuong ? sp.LuotBan - item.SoLuong : 0),
                    cancellationToken);
            // Sản phẩm có tồn theo màu: cộng lại cả tồn của màu đã bán (Helpers/ColorStock.cs).
            await ColorStock.ReleaseAsync(db, item.SanPhamId, item.MauSac, item.SoLuong, cancellationToken);
        }
    }

    // Hủy đơn: trả lại lượt mã giảm giá đã tính lúc đặt, vô hiệu thanh toán chưa hoàn tất, và hoàn tiền mô phỏng
    // cho đơn đã thanh toán online (QR/MoMo mô phỏng) — cùng luật với OrderService.CancelAsync. Trả về true nếu có hoàn tiền.
    public static async Task<bool> ReleaseCouponAndPaymentAsync(YukiDbContext db, DonHang order, CancellationToken cancellationToken = default)
    {
        var now = DateTime.Now;
        if (order.MaGiamGiaId.HasValue)
        {
            await db.MaGiamGias
                .Where(m => m.Id == order.MaGiamGiaId.Value && m.SoLanDaDung > 0)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(m => m.SoLanDaDung, m => m.SoLanDaDung - 1)
                    .SetProperty(m => m.UpdatedAt, now), cancellationToken);
        }
        await db.ThanhToans
            .Where(t => t.DonHangId == order.Id && t.TrangThai == "pending")
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(t => t.TrangThai, "failed")
                .SetProperty(t => t.UpdatedAt, now), cancellationToken);

        // Không nối cổng thanh toán thật nên không có tiền thật cần hoàn; nối thật thì phải gọi API hoàn tiền ở đây.
        var refunded = await db.ThanhToans
            .Where(t => t.DonHangId == order.Id && t.TrangThai == "success")
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(t => t.TrangThai, "refunded")
                .SetProperty(t => t.UpdatedAt, now), cancellationToken);
        if (refunded == 0) return false;
        await db.DonHangs.Where(d => d.Id == order.Id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(d => d.TrangThaiThanhToan, "da_hoan_tien"), cancellationToken);
        order.TrangThaiThanhToan = "da_hoan_tien"; // giữ entity đang theo dõi khớp DB nếu bên gọi SaveChanges sau đó
        return true;
    }

    // Đơn đã giao (COD thu tiền khi giao): bản ghi thanh toán đang chờ phải ghi nhận đã thu, khớp với
    // don_hangs.trang_thai_thanh_toan = "da_thanh_toan".
    public static Task MarkPaymentPaidAsync(YukiDbContext db, DonHang order, CancellationToken cancellationToken = default)
    {
        var now = DateTime.Now;
        return db.ThanhToans
            .Where(t => t.DonHangId == order.Id && t.TrangThai == "pending")
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(t => t.TrangThai, "success")
                .SetProperty(t => t.ThoiGianThanhToan, now)
                .SetProperty(t => t.UpdatedAt, now), cancellationToken);
    }

    // Đơn được duyệt hoàn tiền: thanh toán đã thu chuyển "refunded", đơn đổi sang "da_hoan_tien"
    // (cùng quy ước với PaymentService). Chỉ áp dụng khi đơn đã được ghi nhận là đã thanh toán.
    public static async Task MarkPaymentRefundedAsync(YukiDbContext db, DonHang order, CancellationToken cancellationToken = default)
    {
        if (order.TrangThaiThanhToan != "da_thanh_toan") return;
        var now = DateTime.Now;
        await db.ThanhToans
            .Where(t => t.DonHangId == order.Id && (t.TrangThai == "success" || t.TrangThai == "pending"))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(t => t.TrangThai, "refunded")
                .SetProperty(t => t.UpdatedAt, now), cancellationToken);
        order.TrangThaiThanhToan = "da_hoan_tien";
    }
}
