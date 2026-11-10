using Microsoft.EntityFrameworkCore;
using YukiGamingStore.Models;

namespace YukiGamingStore.Helpers;

// Đơn hàng trừ kho lúc tạo; mọi thao tác đưa đơn ra/vào trạng thái "không còn giữ hàng"
// phải hoàn/trừ lại đúng số lượng, nếu không tồn kho sẽ lệch dần theo thời gian.
public static class OrderStock
{
    public static readonly string[] Statuses =
        { "cho_xac_nhan", "dang_chuan_bi", "dang_giao", "da_giao", "da_huy", "da_hoan_tien" };

    public static bool HoldsStock(string? status) => status is not ("da_huy" or "da_hoan_tien");

    public static async Task ReleaseAsync(YukiDbContext db, IEnumerable<ChiTietDonHang> items, CancellationToken cancellationToken = default)
    {
        foreach (var item in items)
        {
            await db.SanPhams.Where(sp => sp.Id == item.SanPhamId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(sp => sp.SoLuongTon, sp => sp.SoLuongTon + item.SoLuong)
                    .SetProperty(sp => sp.LuotBan, sp => sp.LuotBan > item.SoLuong ? sp.LuotBan - item.SoLuong : 0),
                    cancellationToken);
        }
    }

    // Trả về tên sản phẩm không đủ hàng (bên gọi phải rollback transaction), null nếu trừ đủ.
    public static async Task<string?> TryReserveAsync(YukiDbContext db, IEnumerable<ChiTietDonHang> items, CancellationToken cancellationToken = default)
    {
        foreach (var item in items)
        {
            var rows = await db.SanPhams.Where(sp => sp.Id == item.SanPhamId && sp.SoLuongTon >= item.SoLuong)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(sp => sp.SoLuongTon, sp => sp.SoLuongTon - item.SoLuong)
                    .SetProperty(sp => sp.LuotBan, sp => sp.LuotBan + item.SoLuong),
                    cancellationToken);
            if (rows == 0) return item.TenSanPham;
        }
        return null;
    }
}
