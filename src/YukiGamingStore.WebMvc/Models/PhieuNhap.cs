using System.ComponentModel.DataAnnotations.Schema;

namespace YukiGamingStore.Models;

[Table("phieu_nhaps")]
public class PhieuNhap
{
    public long Id { get; set; }
    public string MaPhieu { get; set; } = "";
    public long NhaPhanPhoiId { get; set; }
    public long? TaiKhoanId { get; set; }
    public int TongSoLuong { get; set; }
    public decimal TongTien { get; set; }
    public string TrangThai { get; set; } = "hoan_tat"; // hoan_tat | da_huy
    public string? GhiChu { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? HuyLuc { get; set; }

    public NhaPhanPhoi? NhaPhanPhoi { get; set; }
    public TaiKhoan? TaiKhoan { get; set; }
    public ICollection<ChiTietPhieuNhap> ChiTiets { get; set; } = new List<ChiTietPhieuNhap>();
}

[Table("chi_tiet_phieu_nhaps")]
public class ChiTietPhieuNhap
{
    public long Id { get; set; }
    public long PhieuNhapId { get; set; }
    public long SanPhamId { get; set; }
    public string TenSanPham { get; set; } = "";
    public int SoLuong { get; set; }
    public decimal DonGia { get; set; }
    public decimal ThanhTien { get; set; }

    public PhieuNhap? PhieuNhap { get; set; }
    public SanPham? SanPham { get; set; }
}
