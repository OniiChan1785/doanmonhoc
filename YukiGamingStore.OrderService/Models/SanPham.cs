using System.ComponentModel.DataAnnotations.Schema;

namespace YukiGamingStore.OrderService.Models;

[Table("san_phams")]
public sealed class SanPham
{
    public long Id { get; set; }
    public int SoLuongTon { get; set; }
    public int LuotBan { get; set; }
}
