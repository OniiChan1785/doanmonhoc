using System.ComponentModel.DataAnnotations.Schema;

namespace YukiGamingStore.OrderService.Models;

[Table("san_phams")]
public sealed class SanPham
{
    public long Id { get; set; }
    public string Ten { get; set; } = string.Empty;
    public decimal GiaBan { get; set; }
    public int SoLuongTon { get; set; }
    public int LuotBan { get; set; }
    public bool IsActive { get; set; }
    public DateTime? DeletedAt { get; set; }
}
