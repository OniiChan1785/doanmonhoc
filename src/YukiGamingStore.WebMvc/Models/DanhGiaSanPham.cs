using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace YukiGamingStore.Models;

[Table("danh_gia_san_pham")]
public class DanhGiaSanPham
{
    public long Id { get; set; }
    public long SanPhamId { get; set; }
    public long TaiKhoanId { get; set; }
    public long? DonHangId { get; set; }
    public byte SoSao { get; set; }
    public string? NoiDung { get; set; }
    public string? HinhAnh { get; set; }
    public bool IsVerifiedPurchase { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime NgayTao { get; set; }
    public DateTime? NgayCapNhat { get; set; }
    public SanPham? SanPham { get; set; }
    [NotMapped] public TaiKhoan? TaiKhoan { get; set; } // điền qua API UserService (UserLookup), không phải khóa ngoại
}
