using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace YukiGamingStore.Models;

// Nội dung popup do admin sửa. Ma: "dang_nhap" (sau đăng nhập) | "dat_hang" (đặt hàng thành công).
[Table("popup_contents")]
public class PopupContent
{
    public const string DangNhap = "dang_nhap";
    public const string DatHang = "dat_hang";

    [Key]
    public string Ma { get; set; } = "";
    public string? Nhan { get; set; }
    public string TieuDe { get; set; } = "";
    public string? NoiDung { get; set; }
    public string? NutChu { get; set; }
    public string HinhAnh { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public DateTime? UpdatedAt { get; set; }
}
