using System.ComponentModel.DataAnnotations.Schema;

namespace YukiGamingStore.OrderService.Models;

[Table("thong_baos")]
public sealed class ThongBao
{
    public long Id { get; set; }
    public long? TaiKhoanId { get; set; }
    public string DoiTuong { get; set; } = "admin";
    public string Loai { get; set; } = "don_hang";
    public string TieuDe { get; set; } = "";
    public string NoiDung { get; set; } = "";
    public string? Link { get; set; }
    public bool DaDoc { get; set; }
    public DateTime CreatedAt { get; set; }
}
