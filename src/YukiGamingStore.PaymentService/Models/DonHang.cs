using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace YukiGamingStore.PaymentService.Models;

[Table("don_hangs")]
public sealed class DonHang
{
    public long Id { get; set; }
    // Khớp db/22_don_hang_ma_unique.sql: nvarchar(50) + unique index.
    [MaxLength(50)]
    public string MaDonHang { get; set; } = "";
    public string TrangThaiThanhToan { get; set; } = "chua_thanh_toan";
    // Chỉ đọc: không cho ghi nhận thanh toán thành công cho đơn đã hủy/đã hoàn tiền.
    public string TrangThaiDonHang { get; set; } = "cho_xac_nhan";
}
