using System.ComponentModel.DataAnnotations.Schema;

namespace YukiGamingStore.CatalogService.Models;

// Sổ giữ/trả kho theo đơn hàng (database riêng của CatalogService, db/29_tach_database_catalog_order.sql).
// Mỗi đơn có tối đa 1 dòng "giu" và 1 dòng "tra" (chỉ mục duy nhất ma_don_hang + loai), nhờ vậy
// OrderService gọi lại (thử lại sau lỗi mạng) cũng không trừ hay cộng kho hai lần.
// Phiếu nhập kho của admin cũng ghi vào sổ này theo mã phiếu (PN...): "nhap" khi tạo phiếu, "huy_nhap" khi hủy phiếu.
[Table("kho_theo_don")]
public sealed class KhoTheoDon
{
    public long Id { get; set; }
    public string MaDonHang { get; set; } = "";
    public string Loai { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}
