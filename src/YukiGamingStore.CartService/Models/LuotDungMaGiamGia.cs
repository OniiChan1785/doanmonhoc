using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace YukiGamingStore.CartService.Models;

// Một đơn hàng đã giữ 1 lượt của một mã giảm giá. Khóa theo mã đơn (duy nhất) nên OrderService/WebMvc
// gửi lại yêu cầu "giữ lượt" hay "trả lượt" nhiều lần (mạng chập chờn, bấm lại) cũng chỉ tính 1 lần.
// Bảng này thuộc database riêng của CartService (Database per Service): service khác không đọc thẳng,
// chỉ gọi API api/cart/coupons/claim và api/cart/coupons/release.
[Table("luot_dung_ma_giam_gias")]
public sealed class LuotDungMaGiamGia
{
    public long Id { get; set; }
    public long MaGiamGiaId { get; set; }
    public string MaDonHang { get; set; } = "";
    [Precision(18, 2)] public decimal SoTienGiam { get; set; }
    public DateTime CreatedAt { get; set; }
    // Có giá trị khi đơn bị hủy hoặc đặt đơn thất bại sau khi đã giữ lượt (bước bù trừ của saga).
    public DateTime? ReleasedAt { get; set; }
}
