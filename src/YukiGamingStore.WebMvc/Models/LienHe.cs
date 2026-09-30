using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace YukiGamingStore.Models;

[Table("lien_hes")]
public class LienHe
{
    public long Id { get; set; }
    public string HoTen { get; set; } = "";
    public string Email { get; set; } = "";
    public string? SoDienThoai { get; set; }
    public string ChuDe { get; set; } = "";
    public string NoiDung { get; set; } = "";
    public string? PhanHoi { get; set; }
    public DateTime? PhanHoiAt { get; set; }
    public bool DaXuLy { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}
