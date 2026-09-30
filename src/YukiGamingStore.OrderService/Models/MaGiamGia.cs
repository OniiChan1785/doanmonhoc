using System.ComponentModel.DataAnnotations.Schema;

namespace YukiGamingStore.OrderService.Models;

[Table("ma_giam_gias")]
public sealed class MaGiamGia
{
    public long Id { get; set; }
    public string MaCode { get; set; } = "";
    public int SoLanDaDung { get; set; }
    public DateTime? UpdatedAt { get; set; }
}
