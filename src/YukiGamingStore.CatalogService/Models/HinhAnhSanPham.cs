using System.ComponentModel.DataAnnotations.Schema;

namespace YukiGamingStore.CatalogService.Models;

[Table("hinh_anh_san_pham")]
public class HinhAnhSanPham
{
    public long Id { get; set; }
    public long SanPhamId { get; set; }
    public string DuongDan { get; set; } = "";
    public int ThuTu { get; set; }
    public bool IsMain { get; set; }
    public SanPham? SanPham { get; set; }
}
