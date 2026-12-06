using System.ComponentModel.DataAnnotations.Schema;

namespace YukiGamingStore.OrderService.Models;

// Tính giá theo màu (giá bán + chênh lệch) khi kiểm tra đơn hàng, và tồn theo màu: sản phẩm có từ 2 màu
// thì đặt hàng trừ / hủy đơn cộng lại so_luong_ton của màu (Shared/ColorStockRules.cs), cùng lúc với tồn sản phẩm.
[Table("bien_the_san_pham")]
public sealed class BienTheSanPham
{
    public long Id { get; set; }
    public long SanPhamId { get; set; }
    public string TenBienThe { get; set; } = string.Empty;
    public decimal GiaChenhLech { get; set; }
    public int SoLuongTon { get; set; }
    public bool IsActive { get; set; }
}
