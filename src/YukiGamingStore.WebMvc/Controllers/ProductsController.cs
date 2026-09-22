using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.Integrations.Catalog;
using YukiGamingStore.Models;
using YukiGamingStore.Web.Models;

namespace YukiGamingStore.Controllers;

public class ProductsController : Controller
{
    private readonly YukiDbContext _db;
    private readonly ICatalogApiClient _catalogApi;
    private readonly ILogger<ProductsController> _logger;

    public ProductsController(
        YukiDbContext db,
        ICatalogApiClient catalogApi,
        ILogger<ProductsController> logger)
    {
        _db = db;
        _catalogApi = catalogApi;
        _logger = logger;
    }

    [HttpGet("/products")]
    public async Task<IActionResult> Index(string? q, string? category, string? brand,
        long? price_min, long? price_max, string? tag, string? sort, int page = 1,
        CancellationToken cancellationToken = default)
    {
        var filters = new ProductFilters
        {
            Q = q,
            Category = category,
            Brand = brand,
            PriceMin = price_min,
            PriceMax = price_max,
            Tag = tag,
            Sort = string.IsNullOrEmpty(sort) ? "default" : sort
        };

        try
        {
            var apiProducts = await _catalogApi.GetProductsAsync(
                ToCatalogQuery(filters, page), cancellationToken);
            var apiCategories = await _catalogApi.GetCategoriesAsync(cancellationToken);
            var categories = apiCategories.Select(item => item.ToModel()).ToList();

            Response.Headers["X-Catalog-Source"] = "ApiGateway";
            return View(new ProductListViewModel
            {
                Filters = filters,
                Products = new PagedList<SanPham>
                {
                    Items = apiProducts.Items.Select(item => item.ToModel()).ToList(),
                    Page = apiProducts.Page,
                    PageSize = apiProducts.PageSize,
                    TotalItems = apiProducts.TotalItems
                },
                Categories = categories,
                TotalAllProducts = categories.Sum(item => item.Count)
            });
        }
        catch (Exception exception) when (IsCatalogUnavailable(exception, cancellationToken))
        {
            _logger.LogWarning(exception,
                "Catalog API through Gateway is unavailable. Products/Index is using the database fallback.");
            Response.Headers["X-Catalog-Source"] = "DatabaseFallback";
        }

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
                .Where(d => d.IsActive)
                .OrderBy(d => d.ThuTu)
                .ThenBy(d => d.Ten)
                .Select(d => new CatCount
                {
                    Slug = d.Slug,
                    Ten = d.Ten,
                    Icon = d.Icon,
                    Count = d.SanPhams.Count(p => p.IsActive && p.DeletedAt == null)
                }).ToListAsync(),
        };

        return View(vm);
    }

    [HttpGet("/products-2nd")]
    public async Task<IActionResult> SecondHandIndex(string? q, string? category, string? brand,
        long? price_min, long? price_max, string? tag, string? sort, int page = 1,
        CancellationToken cancellationToken = default)
    {
        var filters = new ProductFilters
        {
            Q = q,
            Category = category,
            Brand = brand,
            PriceMin = price_min,
            PriceMax = price_max,
            Tag = tag,
            Sort = string.IsNullOrEmpty(sort) ? "default" : sort
        };

        try
        {
            var apiPage = await _catalogApi.GetSecondHandPageAsync(
                ToCatalogQuery(filters, page), cancellationToken);

            Response.Headers["X-Catalog-Source"] = "ApiGateway";
            return View("SecondHandIndex", new SecondHandProductListViewModel
            {
                Filters = filters,
                Products = new PagedList<SanPham2nd>
                {
                    Items = apiPage.Products.Items.Select(item => item.ToModel()).ToList(),
                    Page = apiPage.Products.Page,
                    PageSize = apiPage.Products.PageSize,
                    TotalItems = apiPage.Products.TotalItems
                },
                TotalAllProducts = apiPage.TotalAllProducts,
                Categories = apiPage.Categories.Select(categoryItem => new CatCount
                    {
                        Slug = categoryItem.Slug,
                        Ten = categoryItem.Name,
                        Icon = categoryItem.Icon,
                        Count = categoryItem.ProductCount
                    }).ToList(),
                Featured = apiPage.Featured.Select(item => item.ToModel()).ToList()
            });
        }
        catch (Exception exception) when (IsCatalogUnavailable(exception, cancellationToken))
        {
            _logger.LogWarning(exception,
                "Catalog API through Gateway is unavailable. Products/SecondHandIndex is using the database fallback.");
            Response.Headers["X-Catalog-Source"] = "DatabaseFallback";
        }

        await EnsureSecondHandProductsAsync();

        var query = _db.SanPham2nds.Where(p => p.IsActive).AsQueryable();

        if (!string.IsNullOrWhiteSpace(q))
        {
            var k = q.Trim();
            query = query.Where(p => p.Ten.Contains(k)
                || (p.MoTaNgan != null && p.MoTaNgan.Contains(k))
                || (p.ThuongHieu != null && p.ThuongHieu.Contains(k)));
        }

        if (!string.IsNullOrWhiteSpace(category) && category != "all")
            query = query.Where(p => p.DanhMucSlug == category);
        if (!string.IsNullOrWhiteSpace(brand) && brand != "all")
            query = query.Where(p => p.ThuongHieu == brand);
        if (price_min.HasValue) query = query.Where(p => p.GiaBan >= price_min.Value);
        if (price_max.HasValue) query = query.Where(p => p.GiaBan <= price_max.Value);

        query = filters.Sort switch
        {
            "price-asc" => query.OrderBy(p => p.GiaBan),
            "price-desc" => query.OrderByDescending(p => p.GiaBan),
            "name" => query.OrderBy(p => p.Ten),
            "newest" => query.OrderByDescending(p => p.NgayTao),
            "rating" => query.OrderByDescending(p => p.DiemDanhGia).ThenByDescending(p => p.SoLuongDanhGia),
            _ => query.OrderByDescending(p => p.NgayTao),
        };

        const int pageSize = 12;
        if (page < 1) page = 1;
        var total = await query.CountAsync();
        var items = await query.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        var allActive = await _db.SanPham2nds.Where(p => p.IsActive).ToListAsync();

        var vm = new SecondHandProductListViewModel
        {
            Filters = filters,
            Products = new PagedList<SanPham2nd> { Items = items, Page = page, PageSize = pageSize, TotalItems = total },
            TotalAllProducts = allActive.Count,
            Categories = allActive
                .GroupBy(p => new { p.DanhMucSlug, p.DanhMucTen })
                .OrderBy(g => g.Key.DanhMucTen)
                .Select(g => new CatCount
                {
                    Slug = g.Key.DanhMucSlug,
                    Ten = g.Key.DanhMucTen,
                    Icon = g.Key.DanhMucSlug switch
                    {
                        "keyboard2nd" => "fa-keyboard",
                        "mice2nd" => "fa-computer-mouse",
                        "mousepad2nd" => "fa-grip",
                        _ => "fa-plug"
                    },
                    Count = g.Count()
                }).ToList(),
            Featured = allActive.OrderByDescending(p => p.NgayTao).Take(10).ToList()
        };

        return View("SecondHandIndex", vm);
    }

    [HttpGet("/products/{slug}")]
    public async Task<IActionResult> Show(string slug, CancellationToken cancellationToken = default)
    {
        try
        {
            var apiProduct = await _catalogApi.GetProductAsync(slug, cancellationToken);
            if (apiProduct is null)
                return NotFound();

            var product = apiProduct.ToModel();
            var trackedProduct = await _db.SanPhams
                .FirstOrDefaultAsync(item => item.Id == product.Id, cancellationToken);
            if (trackedProduct is not null)
            {
                trackedProduct.LuotXem += 1;
                product.LuotXem = trackedProduct.LuotXem;
                await _db.SaveChangesAsync(cancellationToken);
            }

            product.DanhGias = await _db.DanhGiaSanPhams
                .AsNoTracking()
                .Include(review => review.TaiKhoan)
                .Where(review => review.SanPhamId == product.Id)
                .ToListAsync(cancellationToken);

            var relatedResponse = await _catalogApi.GetProductsAsync(new CatalogQuery
            {
                Category = product.DanhMuc?.Slug,
                Sort = "best-seller",
                Page = 1,
                PageSize = 12
            }, cancellationToken);

            var viewModel = new ProductDetailViewModel
            {
                Product = product,
                Related = relatedResponse.Items
                    .Where(item => item.Id != product.Id)
                    .Take(8)
                    .Select(item => item.ToModel())
                    .ToList()
            };

            if (User.Identity?.IsAuthenticated == true)
            {
                var userId = long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
                var wishlist = await _db.Wishlists.FirstOrDefaultAsync(
                    item => item.TaiKhoanId == userId && item.SanPhamId == product.Id,
                    cancellationToken);
                viewModel.IsWishlisted = wishlist is not null;
                viewModel.WishlistId = wishlist?.Id ?? 0;
                viewModel.HasReviewed = await _db.DanhGiaSanPhams.AnyAsync(
                    review => review.TaiKhoanId == userId && review.SanPhamId == product.Id,
                    cancellationToken);
            }

            Response.Headers["X-Catalog-Source"] = "ApiGateway";
            return View(viewModel);
        }
        catch (Exception exception) when (IsCatalogUnavailable(exception, cancellationToken))
        {
            _logger.LogWarning(exception,
                "Catalog API through Gateway is unavailable. Products/Show is using the database fallback.");
            Response.Headers["X-Catalog-Source"] = "DatabaseFallback";
        }

        var sp = await _db.SanPhams
            .Include(p => p.HinhAnhs)
            .Include(p => p.ThuongHieu)
            .Include(p => p.DanhMuc)
            .Include(p => p.BienThes)
            .Include(p => p.ThongSos)
            .Include(p => p.DanhGias).ThenInclude(d => d.TaiKhoan)
            .FirstOrDefaultAsync(p => p.Slug == slug && p.IsActive && p.DeletedAt == null);
        if (sp == null) return NotFound();

        sp.LuotXem += 1;
        await _db.SaveChangesAsync();

        var related = await _db.SanPhams
            .Include(p => p.HinhAnhs)
            .Include(p => p.ThuongHieu)
            .Include(p => p.DanhMuc)
            .Where(p => p.IsActive && p.DeletedAt == null && p.Id != sp.Id && p.DanhMucId == sp.DanhMucId)
            .OrderByDescending(p => p.IsHot)
            .ThenByDescending(p => p.LuotBan)
            .Take(8)
            .ToListAsync();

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

    [HttpGet("/products-2nd/{slug}")]
    public async Task<IActionResult> SecondHandShow(
        string slug,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var apiProduct = await _catalogApi.GetSecondHandProductAsync(slug, cancellationToken);
            if (apiProduct is null)
                return NotFound();

            var product = apiProduct.ToModel();
            var trackedProduct = await _db.SanPham2nds
                .FirstOrDefaultAsync(item => item.Id == product.Id, cancellationToken);
            if (trackedProduct is not null)
            {
                trackedProduct.LuotXem += 1;
                trackedProduct.NgayCapNhat = DateTime.Now;
                product.LuotXem = trackedProduct.LuotXem;
                await _db.SaveChangesAsync(cancellationToken);
            }

            var relatedResponse = await _catalogApi.GetSecondHandProductsAsync(new CatalogQuery
            {
                Category = product.DanhMucSlug,
                Sort = "newest",
                Page = 1,
                PageSize = 12
            }, cancellationToken);

            Response.Headers["X-Catalog-Source"] = "ApiGateway";
            return View("SecondHandShow", new SecondHandProductDetailViewModel
            {
                Product = product,
                Related = relatedResponse.Items
                    .Where(item => item.Id != product.Id)
                    .Take(8)
                    .Select(item => item.ToModel())
                    .ToList()
            });
        }
        catch (Exception exception) when (IsCatalogUnavailable(exception, cancellationToken))
        {
            _logger.LogWarning(exception,
                "Catalog API through Gateway is unavailable. Products/SecondHandShow is using the database fallback.");
            Response.Headers["X-Catalog-Source"] = "DatabaseFallback";
        }

        await EnsureSecondHandProductsAsync();

        var second = await _db.SanPham2nds.FirstOrDefaultAsync(p => p.Slug == slug && p.IsActive);
        if (second == null) return NotFound();

        second.LuotXem += 1;
        second.NgayCapNhat = DateTime.Now;
        await _db.SaveChangesAsync();

        var related = await _db.SanPham2nds
            .Where(p => p.IsActive && p.Id != second.Id && p.DanhMucSlug == second.DanhMucSlug)
            .OrderByDescending(p => p.NgayTao)
            .Take(8)
            .ToListAsync();

        return View("SecondHandShow", new SecondHandProductDetailViewModel { Product = second, Related = related });
    }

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
                SanPhamId = sp.Id,
                TaiKhoanId = uid,
                SoSao = (byte)Math.Clamp(so_sao, 1, 5),
                NoiDung = noi_dung,
                IsActive = true,
                NgayTao = DateTime.Now,
            });
            await _db.SaveChangesAsync();

            var all = await _db.DanhGiaSanPhams.Where(d => d.SanPhamId == sp.Id && d.IsActive).ToListAsync();
            sp.SoLuongDanhGia = all.Count;
            sp.DiemDanhGia = all.Count > 0 ? (decimal)all.Average(d => d.SoSao) : 0;
            await _db.SaveChangesAsync();
        }

        TempData["ProductMsg"] = "Cảm ơn bạn đã đánh giá sản phẩm!";
        return Redirect("/products/" + slug);
    }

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

    [HttpPost("/wishlist/{id:int}/xoa")]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> WishlistRemove(int id, string? slug)
    {
        var wl = await _db.Wishlists.FindAsync(id);
        if (wl != null)
        {
            _db.Wishlists.Remove(wl);
            await _db.SaveChangesAsync();
        }
        return Redirect(string.IsNullOrEmpty(slug) ? "/products" : "/products/" + slug);
    }

    private static CatalogQuery ToCatalogQuery(ProductFilters filters, int page) => new()
    {
        Q = filters.Q,
        Category = filters.Category,
        Brand = filters.Brand,
        PriceMin = filters.PriceMin,
        PriceMax = filters.PriceMax,
        Tag = filters.Tag,
        Sort = filters.Sort,
        Page = Math.Max(page, 1),
        PageSize = 12
    };

    private static bool IsCatalogUnavailable(Exception exception, CancellationToken cancellationToken) =>
        exception is HttpRequestException
        || exception is JsonException
        || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested);

    private async Task EnsureSecondHandProductsAsync()
    {
        await _db.Database.ExecuteSqlRawAsync("""
IF OBJECT_ID(N'[dbo].[san_pham_2nd]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[san_pham_2nd] (
        [id] BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [ten] NVARCHAR(255) NOT NULL,
        [slug] NVARCHAR(255) NOT NULL UNIQUE,
        [danh_muc_slug] NVARCHAR(80) NOT NULL,
        [danh_muc_ten] NVARCHAR(120) NOT NULL,
        [thuong_hieu] NVARCHAR(120) NULL,
        [mo_ta_ngan] NVARCHAR(500) NULL,
        [mo_ta_day_du] NVARCHAR(MAX) NULL,
        [gia_ban] DECIMAL(18,2) NOT NULL,
        [gia_goc] DECIMAL(18,2) NULL,
        [so_luong_ton] INT NOT NULL DEFAULT 1,
        [tinh_trang] NVARCHAR(120) NULL,
        [tag] NVARCHAR(80) NULL,
        [anh_chinh] NVARCHAR(500) NOT NULL,
        [anh_phu] NVARCHAR(MAX) NULL,
        [diem_danh_gia] DECIMAL(18,2) NOT NULL DEFAULT 5,
        [so_luong_danh_gia] INT NOT NULL DEFAULT 0,
        [luot_xem] INT NOT NULL DEFAULT 0,
        [is_active] BIT NOT NULL DEFAULT 1,
        [ngay_tao] DATETIME2 NULL,
        [ngay_cap_nhat] DATETIME2 NULL
    );
END
""");

        if (await _db.SanPham2nds.AnyAsync()) return;

        var now = DateTime.Now;
        _db.SanPham2nds.AddRange(new[]
        {
            new SanPham2nd { Ten = "WLMouse Beast X Celadon 2ND", Slug = "beast-x-celadon-2nd", DanhMucSlug = "mice2nd", DanhMucTen = "Chuột gaming 2ND", ThuongHieu = "WLMouse", GiaBan = 2490000, GiaGoc = 3190000, SoLuongTon = 1, TinhTrang = "Like new 95%", Tag = "Like new", AnhChinh = "assets/images/products/2nd/mice2nd/beastxceladon/celadon1.jpg", AnhPhu = "assets/images/products/2nd/mice2nd/beastxceladon/celadon2.jpg|assets/images/products/2nd/mice2nd/beastxceladon/celadon3.jpg", MoTaNgan = "Chuột siêu nhẹ, ngoại hình đẹp, đã kiểm tra click và cảm biến.", MoTaDayDu = "Sản phẩm 2ND được kiểm tra ngoại hình, nút bấm, feet chuột và cảm biến trước khi đưa lên kệ. Phù hợp cho người muốn trải nghiệm gear cao cấp với chi phí mềm hơn hàng mới.", DiemDanhGia = 4.9m, SoLuongDanhGia = 12, NgayTao = now },
            new SanPham2nd { Ten = "Arbiter Studio Akitsu 2ND", Slug = "akitsu-2nd", DanhMucSlug = "mice2nd", DanhMucTen = "Chuột gaming 2ND", ThuongHieu = "Arbiter Studio", GiaBan = 2190000, GiaGoc = 2790000, SoLuongTon = 1, TinhTrang = "Fullbox", Tag = "Fullbox", AnhChinh = "assets/images/products/2nd/mice2nd/akitsu/ak1.jpg", AnhPhu = "assets/images/products/2nd/mice2nd/akitsu/ak2.jpg|assets/images/products/2nd/mice2nd/akitsu/ak3.jpg", MoTaNgan = "Bản 2ND còn hộp, form nhẹ, phù hợp FPS.", MoTaDayDu = "Chuột đã được test polling, click trái phải, side button và scroll. Ngoại hình theo tình trạng 2ND, ảnh thật tại shop.", DiemDanhGia = 4.8m, SoLuongDanhGia = 9, NgayTao = now.AddMinutes(-1) },
            new SanPham2nd { Ten = "Lamzu Maya X Fnatic 2ND", Slug = "maya-x-fnatic-2nd", DanhMucSlug = "mice2nd", DanhMucTen = "Chuột gaming 2ND", ThuongHieu = "Lamzu", GiaBan = 2090000, GiaGoc = 2690000, SoLuongTon = 1, TinhTrang = "Đã test", Tag = "Đã test", AnhChinh = "assets/images/products/2nd/mice2nd/mayaxfnatic/mxf1.jpg", AnhPhu = "assets/images/products/2nd/mice2nd/mayaxfnatic/mxf2.jpg|assets/images/products/2nd/mice2nd/mayaxfnatic/mxf3.jpg", MoTaNgan = "Maya X bản Fnatic, ảnh thật, hiệu năng ổn định.", MoTaDayDu = "Sản phẩm phù hợp game thủ cần chuột nhẹ, form thoải mái và mức giá dễ tiếp cận hơn hàng mới.", DiemDanhGia = 4.8m, SoLuongDanhGia = 7, NgayTao = now.AddMinutes(-2) },
            new SanPham2nd { Ten = "Fnatic Thorn 2ND", Slug = "thorn-fnatic-2nd", DanhMucSlug = "mice2nd", DanhMucTen = "Chuột gaming 2ND", ThuongHieu = "Fnatic", GiaBan = 1790000, GiaGoc = 2390000, SoLuongTon = 1, TinhTrang = "Đẹp", Tag = "Giá tốt", AnhChinh = "assets/images/products/2nd/mice2nd/thornfnatic/thorn1.jpg", AnhPhu = "assets/images/products/2nd/mice2nd/thornfnatic/thorn2.jpg|assets/images/products/2nd/mice2nd/thornfnatic/thorn3.jpg", MoTaNgan = "Form ergonomic dễ cầm, giá tốt cho hàng 2ND.", MoTaDayDu = "Tình trạng đã qua sử dụng, shop đã kiểm tra ngoại hình và chức năng cơ bản.", DiemDanhGia = 4.7m, SoLuongDanhGia = 6, NgayTao = now.AddMinutes(-3) },
            new SanPham2nd { Ten = "Razer Viper V3 Pro 2ND", Slug = "viper-v3-pro-2nd", DanhMucSlug = "mice2nd", DanhMucTen = "Chuột gaming 2ND", ThuongHieu = "Razer", GiaBan = 2690000, GiaGoc = 3690000, SoLuongTon = 1, TinhTrang = "Hot", Tag = "Hot", AnhChinh = "assets/images/products/2nd/mice2nd/vv3p/vv3p1.jpg", AnhPhu = "assets/images/products/2nd/mice2nd/vv3p/vv3p2.jpg|assets/images/products/2nd/mice2nd/vv3p/vv3p3.jpg", MoTaNgan = "Viper V3 Pro hàng 2ND, phù hợp FPS competitive.", MoTaDayDu = "Ảnh thật sản phẩm, đã test click, scroll, feet và kết nối.", DiemDanhGia = 4.9m, SoLuongDanhGia = 14, NgayTao = now.AddMinutes(-4) },
            new SanPham2nd { Ten = "Waizowl 2ND", Slug = "waizowl-2nd", DanhMucSlug = "mice2nd", DanhMucTen = "Chuột gaming 2ND", ThuongHieu = "Waizowl", GiaBan = 1650000, GiaGoc = 2190000, SoLuongTon = 1, TinhTrang = "Đẹp", Tag = "Đẹp", AnhChinh = "assets/images/products/2nd/mice2nd/waizowl/wo1.jpg", AnhPhu = "assets/images/products/2nd/mice2nd/waizowl/wo2.jpg|assets/images/products/2nd/mice2nd/waizowl/wo3.jpg", MoTaNgan = "Chuột 2ND form dễ làm quen, giá mềm.", MoTaDayDu = "Hàng 2ND được chọn lọc, tình trạng thực tế thể hiện trong ảnh sản phẩm.", DiemDanhGia = 4.6m, SoLuongDanhGia = 5, NgayTao = now.AddMinutes(-5) },
            new SanPham2nd { Ten = "Finalmouse Tenz 2ND", Slug = "finalmouse-tenz-2nd", DanhMucSlug = "mice2nd", DanhMucTen = "Chuột gaming 2ND", ThuongHieu = "Finalmouse", GiaBan = 3290000, GiaGoc = 4290000, SoLuongTon = 1, TinhTrang = "Collector", Tag = "Collector", AnhChinh = "assets/images/products/2nd/mice2nd/tenz/tenz2.jpg", AnhPhu = "assets/images/products/2nd/mice2nd/tenz/tenz 1.jpg|assets/images/products/2nd/mice2nd/tenz/tenz 3.jpg", MoTaNgan = "Finalmouse Tenz 2ND cho người thích gear sưu tầm.", MoTaDayDu = "Sản phẩm số lượng ít, ảnh thật từ kho 2ND.", DiemDanhGia = 4.8m, SoLuongDanhGia = 8, NgayTao = now.AddMinutes(-6) },
            new SanPham2nd { Ten = "RS7 Air 2ND", Slug = "rs7-air-2nd", DanhMucSlug = "keyboard2nd", DanhMucTen = "Bàn phím 2ND", ThuongHieu = "RS", GiaBan = 1890000, GiaGoc = 2490000, SoLuongTon = 1, TinhTrang = "Layout gọn", Tag = "Layout gọn", AnhChinh = "assets/images/products/2nd/keyboard2nd/rs7air/rs1.jpg", MoTaNgan = "Bàn phím 2ND layout gọn, phù hợp setup gaming.", MoTaDayDu = "Đã kiểm tra phím, case và kết nối trước khi đưa lên kệ.", DiemDanhGia = 4.7m, SoLuongDanhGia = 4, NgayTao = now.AddMinutes(-7) },
            new SanPham2nd { Ten = "Yuki Aim Oni Mousepad 2ND", Slug = "yuki-aim-oni-2nd", DanhMucSlug = "mousepad2nd", DanhMucTen = "Lót chuột 2ND", ThuongHieu = "Yuki Aim", GiaBan = 690000, GiaGoc = 990000, SoLuongTon = 1, TinhTrang = "Sưu tầm", Tag = "Sưu tầm", AnhChinh = "assets/images/products/2nd/mousepad2nd/oni/o1.jpg", MoTaNgan = "Lót chuột Yuki Aim Oni bản 2ND.", MoTaDayDu = "Ảnh thật sản phẩm, phù hợp người muốn sưu tầm pad Yuki Aim với giá dễ chịu.", DiemDanhGia = 4.8m, SoLuongDanhGia = 3, NgayTao = now.AddMinutes(-8) },
            new SanPham2nd { Ten = "Yasheng Mousepad 2ND", Slug = "yasheng-mousepad-2nd", DanhMucSlug = "mousepad2nd", DanhMucTen = "Lót chuột 2ND", ThuongHieu = "Yasheng", GiaBan = 590000, GiaGoc = 890000, SoLuongTon = 1, TinhTrang = "Giá mềm", Tag = "Giá mềm", AnhChinh = "assets/images/products/2nd/mousepad2nd/yasheng/ys1.jpg", MoTaNgan = "Mousepad 2ND giá mềm, ảnh thật tại kho.", MoTaDayDu = "Sản phẩm đã qua sử dụng, được vệ sinh và kiểm tra bề mặt trước khi đăng bán.", DiemDanhGia = 4.6m, SoLuongDanhGia = 2, NgayTao = now.AddMinutes(-9) },
        });

        await _db.SaveChangesAsync();
    }
}
