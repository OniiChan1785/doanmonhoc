using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.Models;
using YukiGamingStore.Web.Models;

namespace YukiGamingStore.Controllers;

public class ProductsController : Controller
{
    private readonly YukiDbContext _db;
    public ProductsController(YukiDbContext db) => _db = db;

    // GET /products  (lọc, tìm kiếm, sắp xếp, phân trang)
    [HttpGet("/products")]
    public async Task<IActionResult> Index(string? q, string? category, string? brand,
        long? price_min, long? price_max, string? tag, string? sort, int page = 1)
    {
        var filters = new ProductFilters
        {
            Q = q, Category = category, Brand = brand,
            PriceMin = price_min, PriceMax = price_max, Tag = tag,
            Sort = string.IsNullOrEmpty(sort) ? "default" : sort
        };

        var query = _db.SanPhams
            .Where(p => p.IsActive && p.DeletedAt == null)
            .Include(p => p.HinhAnhs)
            .Include(p => p.ThuongHieu)
            .Include(p => p.DanhMuc)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(q))
        {
            var k = q.Trim();
            query = query.Where(p => p.Ten.Contains(k)
                || (p.MoTaNgan != null && p.MoTaNgan.Contains(k))
                || (p.ThuongHieu != null && p.ThuongHieu.Ten.Contains(k)));
        }
        if (!string.IsNullOrWhiteSpace(category) && category != "all")
            query = query.Where(p => p.DanhMuc != null && p.DanhMuc.Slug == category);
        if (!string.IsNullOrWhiteSpace(brand) && brand != "all")
            query = query.Where(p => p.ThuongHieu != null && p.ThuongHieu.Slug == brand);
        if (price_min.HasValue) query = query.Where(p => p.GiaBan >= price_min.Value);
        if (price_max.HasValue) query = query.Where(p => p.GiaBan <= price_max.Value);
        if (tag == "sale") query = query.Where(p => p.IsSale);
        else if (tag == "hot") query = query.Where(p => p.IsHot);

        query = filters.Sort switch
        {
            "price-asc" => query.OrderBy(p => p.GiaBan),
            "price-desc" => query.OrderByDescending(p => p.GiaBan),
            "name" => query.OrderBy(p => p.Ten),
            "newest" => query.OrderByDescending(p => p.NgayTao),
            "rating" => query.OrderByDescending(p => p.DiemDanhGia).ThenByDescending(p => p.SoLuongDanhGia),
            "best-seller" => query.OrderByDescending(p => p.LuotBan),
            _ => query.OrderByDescending(p => p.IsHot).ThenByDescending(p => p.IsSale).ThenByDescending(p => p.NgayTao),
        };

        const int pageSize = 12;
        if (page < 1) page = 1;
        var total = await query.CountAsync();
        var items = await query.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();

        var vm = new ProductListViewModel
        {
            Filters = filters,
            Products = new PagedList<SanPham> { Items = items, Page = page, PageSize = pageSize, TotalItems = total },
            TotalAllProducts = await _db.SanPhams.CountAsync(p => p.IsActive && p.DeletedAt == null),
            Categories = await _db.DanhMucs
                .Where(d => d.IsActive).OrderBy(d => d.ThuTu).ThenBy(d => d.Ten)
                .Select(d => new CatCount
                {
                    Slug = d.Slug, Ten = d.Ten, Icon = d.Icon,
                    Count = d.SanPhams.Count(p => p.IsActive && p.DeletedAt == null)
                }).ToListAsync(),
        };
        return View(vm);
    }

    // GET /products/{slug} — chi tiết sản phẩm
    [HttpGet("/products/{slug}")]
    public async Task<IActionResult> Show(string slug)
    {
        var sp = await _db.SanPhams
            .Include(p => p.HinhAnhs)
            .Include(p => p.ThuongHieu)
            .Include(p => p.DanhMuc)
            .Include(p => p.BienThes)
            .Include(p => p.ThongSos)
            .Include(p => p.DanhGias).ThenInclude(d => d.TaiKhoan)
            .FirstOrDefaultAsync(p => p.Slug == slug && p.IsActive);
        if (sp == null) return NotFound();

        sp.LuotXem += 1;
        await _db.SaveChangesAsync();

        var related = await _db.SanPhams
            .Include(p => p.HinhAnhs).Include(p => p.ThuongHieu).Include(p => p.DanhMuc)
            .Where(p => p.IsActive && p.DeletedAt == null && p.Id != sp.Id && p.DanhMucId == sp.DanhMucId)
            .OrderByDescending(p => p.IsHot).ThenByDescending(p => p.LuotBan).Take(8).ToListAsync();

        var vm = new ProductDetailViewModel { Product = sp, Related = related };
        if (User.Identity?.IsAuthenticated == true)
        {
            var uid = long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            var wl = await _db.Wishlists.FirstOrDefaultAsync(w => w.TaiKhoanId == uid && w.SanPhamId == sp.Id);
            vm.IsWishlisted = wl != null;
            vm.WishlistId = wl?.Id ?? 0;
            vm.HasReviewed = await _db.DanhGiaSanPhams.AnyAsync(d => d.TaiKhoanId == uid && d.SanPhamId == sp.Id);
        }
        return View(vm);
    }

    // POST /products/{slug}/reviews — gửi đánh giá (cần đăng nhập)
    [HttpPost("/products/{slug}/reviews")]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> ReviewStore(string slug, int so_sao, string? noi_dung)
    {
        if (User.Identity?.IsAuthenticated != true) return Redirect("/dang-nhap");
        var sp = await _db.SanPhams.FirstOrDefaultAsync(p => p.Slug == slug);
        if (sp == null) return NotFound();
        var uid = long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

        if (!await _db.DanhGiaSanPhams.AnyAsync(d => d.TaiKhoanId == uid && d.SanPhamId == sp.Id))
        {
            _db.DanhGiaSanPhams.Add(new DanhGiaSanPham
            {
                SanPhamId = sp.Id, TaiKhoanId = uid,
                SoSao = (byte)Math.Clamp(so_sao, 1, 5),
                NoiDung = noi_dung, IsActive = true, NgayTao = DateTime.Now,
            });
            await _db.SaveChangesAsync();

            // cập nhật điểm trung bình
            var all = await _db.DanhGiaSanPhams.Where(d => d.SanPhamId == sp.Id && d.IsActive).ToListAsync();
            sp.SoLuongDanhGia = all.Count;
            sp.DiemDanhGia = all.Count > 0 ? (decimal)all.Average(d => d.SoSao) : 0;
            await _db.SaveChangesAsync();
        }
        TempData["ProductMsg"] = "Cảm ơn bạn đã đánh giá sản phẩm!";
        return Redirect("/products/" + slug);
    }

    // POST /products/{slug}/wishlist — thêm yêu thích
    [HttpPost("/products/{slug}/wishlist")]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> WishlistAdd(string slug)
    {
        if (User.Identity?.IsAuthenticated != true) return Redirect("/dang-nhap");
        var sp = await _db.SanPhams.FirstOrDefaultAsync(p => p.Slug == slug);
        if (sp == null) return NotFound();
        var uid = long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        if (!await _db.Wishlists.AnyAsync(w => w.TaiKhoanId == uid && w.SanPhamId == sp.Id))
        {
            _db.Wishlists.Add(new Wishlist { TaiKhoanId = uid, SanPhamId = sp.Id, NgayTao = DateTime.Now });
            await _db.SaveChangesAsync();
        }
        return Redirect("/products/" + slug);
    }

    // POST /wishlist/{id}/xoa — bỏ yêu thích
    [HttpPost("/wishlist/{id:int}/xoa")]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> WishlistRemove(int id, string? slug)
    {
        var wl = await _db.Wishlists.FindAsync(id);
        if (wl != null) { _db.Wishlists.Remove(wl); await _db.SaveChangesAsync(); }
        return Redirect(string.IsNullOrEmpty(slug) ? "/products" : "/products/" + slug);
    }
}
