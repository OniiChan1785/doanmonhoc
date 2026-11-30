using System.ComponentModel.DataAnnotations.Schema;

namespace YukiGamingStore.OrderService.Models;

// Chỉ đọc: dùng để tính giá theo màu (giá bán + chênh lệch) khi kiểm tra đơn hàng.
// Tồn kho theo màu không được trừ ở đây; đơn hàng trừ tồn kho theo sản phẩm.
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
