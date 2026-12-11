using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace YukiGamingStore.Models;

// Tài khoản thuộc database riêng của UserService (Database per Service). Lớp này KHÔNG còn nằm trong YukiDbContext,
// chỉ dùng để hiển thị dữ liệu nhận từ API api/users (UserApiMapper).
public class TaiKhoan
{
    public long Id { get; set; }
    public string HoTen { get; set; } = "";
    public string Email { get; set; } = "";
    public string MatKhau { get; set; } = "";
    public string? SoDienThoai { get; set; }
    public DateTime? NgaySinh { get; set; }
    public string? GioiTinh { get; set; }          // nam | nu | khac
    public string? Avatar { get; set; }
    public string HangThanhVien { get; set; } = "bronze"; // bronze|silver|gold|diamond
    public int DiemTichLuy { get; set; }
    public string Role { get; set; } = "customer";  // customer | admin
    public bool IsActive { get; set; } = true;
    public DateTime? EmailVerifiedAt { get; set; }
    public DateTime? LanDangNhapCuoi { get; set; }
    public string? RememberToken { get; set; }
    public DateTime? NgayTao { get; set; }
    public DateTime? DeletedAt { get; set; }
    public int SoLanDangNhapSai { get; set; }       // số lần nhập sai mật khẩu liên tiếp
    public DateTime? KhoaDangNhapDen { get; set; }  // tạm khóa đăng nhập tới thời điểm này

    public ICollection<DiaChi> DiaChis { get; set; } = new List<DiaChi>();
    public ICollection<DonHang> DonHangs { get; set; } = new List<DonHang>();
    public ICollection<Wishlist> Wishlists { get; set; } = new List<Wishlist>();
}
