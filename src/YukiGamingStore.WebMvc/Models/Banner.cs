using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace YukiGamingStore.Models;

public static class BannerRules
{
    // Số ô quảng cáo tối đa hiển thị ở sidebar trang chủ.
    public const int MaxAdBlocks = 4;
}

[Table("banners")]
public class Banner
{
    public long Id { get; set; }
    public string TieuDe { get; set; } = "";
    public string? MoTa { get; set; }
    public string? Nhan { get; set; }
    public string HinhAnh { get; set; } = "";
    public string? Link { get; set; }
    public string ViTri { get; set; } = "hero"; // hero | ad_block
    public int ThuTu { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}
