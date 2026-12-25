using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace YukiGamingStore.UserService.Models;

[Table("tai_khoans")]
public sealed class TaiKhoan
{
    public long Id { get; set; }
    public string HoTen { get; set; } = "";
    [MaxLength(255)]
    public string Email { get; set; } = "";
    public string MatKhau { get; set; } = "";
    public string? SoDienThoai { get; set; }
    public DateTime? NgaySinh { get; set; }
    public string? GioiTinh { get; set; }
    public string? Avatar { get; set; }
    public string HangThanhVien { get; set; } = "bronze";
    public int DiemTichLuy { get; set; }
    public string Role { get; set; } = "customer";
    public bool IsActive { get; set; } = true;
    public DateTime? EmailVerifiedAt { get; set; }
    public DateTime? LanDangNhapCuoi { get; set; }
    public string? RememberToken { get; set; }
    public DateTime? NgayTao { get; set; }
    public DateTime? DeletedAt { get; set; }
    public int SoLanDangNhapSai { get; set; }
    public DateTime? KhoaDangNhapDen { get; set; }
}
