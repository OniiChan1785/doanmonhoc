using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace YukiGamingStore.Models;

[Table("bien_the_san_pham")]
public class BienTheSanPham
{
    public long Id { get; set; }
    public long SanPhamId { get; set; }
    public string TenBienThe { get; set; } = "";
    public string? MaHex { get; set; }
    public long? HinhAnhId { get; set; }
    public decimal GiaChenhLech { get; set; }
    public int SoLuongTon { get; set; }
    public bool IsActive { get; set; } = true;
    public SanPham? SanPham { get; set; }
}
