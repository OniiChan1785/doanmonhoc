using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace YukiGamingStore.Models;

[Table("wishlists")]
public class Wishlist
{
    public int Id { get; set; }
    public long TaiKhoanId { get; set; }
    public long SanPhamId { get; set; }
    public DateTime? NgayTao { get; set; }
    public SanPham? SanPham { get; set; }
}
