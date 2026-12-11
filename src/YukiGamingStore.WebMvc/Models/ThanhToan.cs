using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace YukiGamingStore.Models;

// Bản ghi giao dịch thuộc database riêng của PaymentService (Database per Service). Lớp này KHÔNG còn nằm trong
// YukiDbContext, chỉ dùng để hiển thị dữ liệu nhận từ API api/payments ở trang admin.
public class ThanhToan
{
    public long Id { get; set; }
    public long DonHangId { get; set; }
    public string? MaGiaoDich { get; set; }
    public string CongThanhToan { get; set; } = "cod";
    public decimal SoTien { get; set; }
    public string TrangThai { get; set; } = "pending"; // pending|success|failed
    public string? DuLieuCallback { get; set; }
    public DateTime? ThoiGianThanhToan { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}
