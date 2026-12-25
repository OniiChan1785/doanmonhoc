using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace YukiGamingStore.PaymentService.Models;

[Table("thanh_toans")]
public sealed class ThanhToan
{
    public long Id { get; set; }
    public long DonHangId { get; set; }
    [MaxLength(255)]
    public string? MaGiaoDich { get; set; }
    public string CongThanhToan { get; set; } = "cod";
    public decimal SoTien { get; set; }
    public string TrangThai { get; set; } = "pending";
    public string? DuLieuCallback { get; set; }
    public DateTime? ThoiGianThanhToan { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}
