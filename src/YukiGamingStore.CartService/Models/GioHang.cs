using System.ComponentModel.DataAnnotations.Schema;

namespace YukiGamingStore.CartService.Models;

// Giỏ hàng do CartService giữ (database riêng YukiGamingStore_Cart, db/28_tach_database_gio_hang.sql).
// MaGio: "u-<tai_khoan_id>" cho tài khoản, "g-<32 hex>" cho khách chưa đăng nhập (mã nằm trong cookie của WebMvc).
[Table("gio_hangs")]
public sealed class GioHang
{
    public long Id { get; set; }
    public string MaGio { get; set; } = "";
    public long? TaiKhoanId { get; set; }
    public string? SessionId { get; set; }
    public string? MaGiamGia { get; set; }
    public decimal GiamGia { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public List<GioHangItem> Items { get; set; } = new();
}

// Một dòng giỏ. SoThuTu là số dòng trong giỏ (trang giỏ hàng sửa/xóa theo số này).
// Tên/ảnh/giá là bản chép lúc thêm; mở giỏ hoặc thanh toán thì CartService lấy lại giá mới từ Catalog.
[Table("gio_hang_items")]
public sealed class GioHangItem
{
    public long Id { get; set; }
    public long GioHangId { get; set; }
    public int SoThuTu { get; set; }
    public long SanPhamId { get; set; }
    public string Ten { get; set; } = "";
    public string? Slug { get; set; }
    public string? Anh { get; set; }
    public string? ThuongHieu { get; set; }
    public decimal GiaTaiThoiDiem { get; set; }
    public int SoLuong { get; set; }
    public string? MauSac { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}
