using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace YukiGamingStore.Models;

// Yêu cầu hoàn tiền / hoàn hàng của khách cho một đơn đã giao.
[Table("yeu_cau_hoan_tra")]
public class YeuCauHoanTra
{
    public long Id { get; set; }
    public long DonHangId { get; set; }
    public long TaiKhoanId { get; set; }
    public string LyDo { get; set; } = "";
    [Precision(18, 2)] public decimal SoTienHoan { get; set; }
    public string TrangThai { get; set; } = "cho_duyet"; // cho_duyet | da_duyet | tu_choi
    public string? GhiChuAdmin { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? XuLyLuc { get; set; }

    public DonHang? DonHang { get; set; }
    [NotMapped] public TaiKhoan? TaiKhoan { get; set; } // điền qua API UserService (UserLookup), không phải khóa ngoại
}
