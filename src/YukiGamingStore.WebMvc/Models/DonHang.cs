using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace YukiGamingStore.Models;

[Table("don_hangs")]
public class DonHang
{
    public long Id { get; set; }
    // Khớp db/22_don_hang_ma_unique.sql: nvarchar(50) + unique index.
    [MaxLength(50)]
    public string MaDonHang { get; set; } = "";
    public long? TaiKhoanId { get; set; }
    public long? MaGiamGiaId { get; set; }
    public string TenNguoiNhan { get; set; } = "";
    public string SdtNguoiNhan { get; set; } = "";
    public string? EmailNguoiNhan { get; set; }
    public string DiaChiGiaoHang { get; set; } = "";
    public string? TinhThanh { get; set; }
    public string? QuanHuyen { get; set; }
    public string? PhuongXa { get; set; }
    public decimal TamTinh { get; set; }
    public decimal PhiShip { get; set; }
    public decimal GiamGia { get; set; }
    public decimal TongTien { get; set; }
    public string PhuongThucThanhToan { get; set; } = "cod"; // cod|qr (momo, vnpay: đơn cũ)
    public string TrangThaiThanhToan { get; set; } = "chua_thanh_toan";
    public string TrangThaiDonHang { get; set; } = "cho_xac_nhan";
    public string? GhiChu { get; set; }
    // Hãng vận chuyển + mã vận đơn (db/23_don_hang_van_don.sql), admin/nhân viên nhập khi giao hàng.
    public string? DonViVanChuyen { get; set; }
    public string? MaVanDon { get; set; }
    public DateTime? DeletedAt { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }

    [NotMapped] public TaiKhoan? TaiKhoan { get; set; } // điền qua API UserService (UserLookup), không phải khóa ngoại
    public ICollection<ChiTietDonHang> ChiTiets { get; set; } = new List<ChiTietDonHang>();
    // Bản ghi giao dịch nằm ở database riêng của PaymentService, không phải bảng của YukiDbContext:
    // trang admin tự lấy qua API (IPaymentApiClient) rồi gán vào đây để hiển thị.
    [NotMapped] public ThanhToan? ThanhToan { get; set; }
}
