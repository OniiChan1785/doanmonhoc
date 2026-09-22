using System.ComponentModel.DataAnnotations.Schema;

namespace YukiGamingStore.CatalogService.Models;

[Table("thuong_hieu")]
public class ThuongHieu
{
    public long Id { get; set; }
    public string Ten { get; set; } = "";
    public string Slug { get; set; } = "";
    public string? Logo { get; set; }
    public bool IsActive { get; set; } = true;
    public ICollection<SanPham> SanPhams { get; set; } = new List<SanPham>();
}
