using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace YukiGamingStore.Models;

[Table("banners")]
public class Banner
{
    public long Id { get; set; }
    public string TieuDe { get; set; } = "";
    public string? MoTa { get; set; }
    public string HinhAnh { get; set; } = "";
    public string? Link { get; set; }
    public int ThuTu { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}
