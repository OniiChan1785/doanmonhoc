using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace YukiGamingStore.Models;

[Table("san_phams")]
public class SanPham
{
    public long Id { get; set; }
    public long DanhMucId { get; set; }
    public long? ThuongHieuId { get; set; }
    public string Ten { get; set; } = "";
    public string Slug { get; set; } = "";
    public string? MoTaNgan { get; set; }
    public string? MoTaDayDu { get; set; }
    public decimal GiaBan { get; set; }
    public decimal? GiaGoc { get; set; }
    // Khoảng giá theo màu do CatalogService tính sẵn, chỉ để hiện "Từ X" trên thẻ sản phẩm; không có cột trong DB.
    // Để trống thì ViewHelpers.PriceRange tự tính từ BienThes.
    [NotMapped] public decimal? GiaTu { get; set; }
    [NotMapped] public decimal? GiaDen { get; set; }
    public int SoLuongTon { get; set; }
    public int LuotXem { get; set; }
    public int LuotBan { get; set; }
    [Precision(3, 2)] public decimal DiemDanhGia { get; set; }
    public int SoLuongDanhGia { get; set; }
    public bool IsHot { get; set; }
    public bool IsSale { get; set; }
    public string? Tag { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime? NgayTao { get; set; }
    public DateTime? NgayCapNhat { get; set; }
    public DateTime? DeletedAt { get; set; }

    public DanhMuc? DanhMuc { get; set; }
    public ThuongHieu? ThuongHieu { get; set; }
    public ICollection<HinhAnhSanPham> HinhAnhs { get; set; } = new List<HinhAnhSanPham>();
    public ICollection<BienTheSanPham> BienThes { get; set; } = new List<BienTheSanPham>();
    public ICollection<ThongSoSanPham> ThongSos { get; set; } = new List<ThongSoSanPham>();
    public ICollection<DanhGiaSanPham> DanhGias { get; set; } = new List<DanhGiaSanPham>();
}
