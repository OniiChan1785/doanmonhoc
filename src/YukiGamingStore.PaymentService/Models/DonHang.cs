using System.ComponentModel.DataAnnotations.Schema;

namespace YukiGamingStore.PaymentService.Models;

[Table("don_hangs")]
public sealed class DonHang
{
    public long Id { get; set; }
    public string MaDonHang { get; set; } = "";
    public string TrangThaiThanhToan { get; set; } = "chua_thanh_toan";
}
