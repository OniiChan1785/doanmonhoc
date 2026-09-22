using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace YukiGamingStore.Models;

[Table("setups")]
public class Setup
{
    public long Id { get; set; }
    public string TenSetup { get; set; } = "";
    public string? TenGameThu { get; set; }
    public string AnhChinh { get; set; } = "";
    public string? MoTa { get; set; }
    public string? SanPhamsTrongSetup { get; set; }
    public bool NoiBat { get; set; }
    public int ThuTu { get; set; }
    public DateTime? DeletedAt { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}
