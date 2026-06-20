using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace YukiGamingStore.Models;

[Table("thong_so_san_pham")]
public class ThongSoSanPham
{
    public long Id { get; set; }
    public long SanPhamId { get; set; }
    public string Ten { get; set; } = "";
    public string GiaTri { get; set; } = "";
    public int ThuTu { get; set; }
    public SanPham? SanPham { get; set; }
}
