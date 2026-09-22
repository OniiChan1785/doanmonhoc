using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.Models;
using YukiGamingStore.Web.Models;

namespace YukiGamingStore.Controllers;

public class HomeController : Controller
{
    private readonly YukiDbContext _db;

    public HomeController(YukiDbContext db)
    {
        _db = db;
    }

    public async Task<IActionResult> Index()
    {
        IQueryable<SanPham> active = _db.SanPhams
            .Where(p => p.IsActive && p.DeletedAt == null)
            .Include(p => p.HinhAnhs)
            .Include(p => p.ThuongHieu)
            .Include(p => p.DanhMuc);

        var vm = new HomeViewModel
        {
            Banners = await _db.Banners.Where(b => b.IsActive).OrderBy(b => b.ThuTu).ToListAsync(),
            SaleProducts = await active.Where(p => p.IsSale).OrderByDescending(p => p.LuotBan).Take(8).ToListAsync(),
            FeaturedProducts = await active.OrderByDescending(p => p.LuotBan).ThenByDescending(p => p.LuotXem).Take(12).ToListAsync(),
            TopSellers = await active.OrderByDescending(p => p.LuotBan).Take(3).ToListAsync(),
            Categories = await _db.DanhMucs.Where(d => d.IsActive).OrderBy(d => d.ThuTu).ToListAsync(),
        };
        return View(vm);
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }
}
