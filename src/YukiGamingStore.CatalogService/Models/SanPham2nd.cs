using System.ComponentModel.DataAnnotations.Schema;

namespace YukiGamingStore.CatalogService.Models;

[Table("san_pham_2nd")]
public class SanPham2nd
{
    public long Id { get; set; }
    public string Ten { get; set; } = "";
    public string Slug { get; set; } = "";
    public string DanhMucSlug { get; set; } = "";
    public string DanhMucTen { get; set; } = "";
    public string? ThuongHieu { get; set; }
    public string? MoTaNgan { get; set; }
    public string? MoTaDayDu { get; set; }
    public decimal GiaBan { get; set; }
    public decimal? GiaGoc { get; set; }
    public int SoLuongTon { get; set; }
    public string? TinhTrang { get; set; }
    public string? KichThuoc { get; set; }
    public string? MauSac { get; set; }
    public string? Tag { get; set; }
    public string AnhChinh { get; set; } = "";
    public string? AnhPhu { get; set; }
    public decimal DiemDanhGia { get; set; } = 5;
    public int SoLuongDanhGia { get; set; }
    public int LuotXem { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime? NgayTao { get; set; }
    public DateTime? NgayCapNhat { get; set; }
}
