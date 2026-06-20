using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace YukiGamingStore.Models;

[Table("gio_hang_items")]
public class GioHangItem
{
    public long Id { get; set; }
    public long GioHangId { get; set; }
    public long SanPhamId { get; set; }
    public int SoLuong { get; set; }
    public decimal GiaTaiThoiDiem { get; set; }
    public string? MauSac { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public GioHang? GioHang { get; set; }
    public SanPham? SanPham { get; set; }
}
