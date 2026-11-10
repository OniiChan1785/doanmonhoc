using YukiGamingStore.Models;

namespace YukiGamingStore.Web.Models;

public class HomeViewModel
{
    public List<Banner> Banners { get; set; } = new();
    public List<Banner> AdBlocks { get; set; } = new();
    public List<SanPham> SaleProducts { get; set; } = new();
    public List<SanPham> FeaturedProducts { get; set; } = new();
    public List<SanPham> TopSellers { get; set; } = new();
    public List<DanhMuc> Categories { get; set; } = new();
    public List<NhaPhanPhoi> Partners { get; set; } = new();
}
