using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace YukiGamingStore.CatalogService.Models;

[Table("danh_mucs")]
public class DanhMuc
{
    public long Id { get; set; }
    public string Ten { get; set; } = "";
    [MaxLength(255)]
    public string Slug { get; set; } = "";
    public string? Icon { get; set; }
    public string? MoTa { get; set; }
    public string? HinhAnh { get; set; }
    public int ThuTu { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime? NgayTao { get; set; }
    public ICollection<SanPham> SanPhams { get; set; } = new List<SanPham>();
}
