using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.Integrations.Storefront;
using YukiGamingStore.Models;
using YukiGamingStore.Web.Models;

namespace YukiGamingStore.Controllers;

public class HomeController : Controller
{
    private readonly YukiDbContext _db;
    private readonly IStorefrontApiClient _storefront;
    private readonly ILogger<HomeController> _logger;

    public HomeController(YukiDbContext db, IStorefrontApiClient storefront, ILogger<HomeController> logger)
    {
        _db = db;
        _storefront = storefront;
        _logger = logger;
    }

    // Banner, nhà phân phối: dữ liệu của WebMvc. Sản phẩm, danh mục: CatalogService (qua API, Database per Service).
    // CatalogService không phản hồi thì trang chủ vẫn mở, chỉ trống các khối sản phẩm.
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        StorefrontHome products;
        try
        {
            products = await _storefront.HomeAsync(cancellationToken);
        }
        catch (Exception exception) when (YukiGamingStore.Integrations.Admin.AdminApi.IsUnavailable(exception) && !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(exception, "CatalogService is unavailable; the home page is shown without products.");
            products = new StorefrontHome(new(), new(), new(), new());
        }

        var activeBanners = await _db.Banners.Where(b => b.IsActive).OrderBy(b => b.ThuTu).ToListAsync();
        var vm = new HomeViewModel
        {
            Banners = activeBanners.Where(b => b.ViTri == "hero").ToList(),
            AdBlocks = activeBanners.Where(b => b.ViTri == "ad_block").Take(BannerRules.MaxAdBlocks).ToList(),
            SaleProducts = products.SaleProducts,
            FeaturedProducts = products.FeaturedProducts,
            TopSellers = products.TopSellers,
            Categories = products.Categories,
            Partners = await _db.NhaPhanPhois
                .Where(n => n.DeletedAt == null && n.HienTrangChu && n.Logo != null && n.Logo != "")
                .OrderBy(n => n.ThuTu).ThenBy(n => n.Ten)
                .ToListAsync(),
        };
        return View(vm);
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }
}
