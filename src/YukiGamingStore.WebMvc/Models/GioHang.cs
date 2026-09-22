using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace YukiGamingStore.Models;

[Table("gio_hangs")]
public class GioHang
{
    public long Id { get; set; }
    public long? TaiKhoanId { get; set; }
    public string? SessionId { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public ICollection<GioHangItem> Items { get; set; } = new List<GioHangItem>();
}
