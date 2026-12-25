using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.Helpers;
using YukiGamingStore.Integrations.Catalog;
using YukiGamingStore.Integrations.Storefront;
using YukiGamingStore.Models;
using YukiGamingStore.Web.Models;

namespace YukiGamingStore.Controllers;

public class ProductsController : Controller
{
    // Database per Service: sản phẩm, đánh giá tổng, lượt xem thuộc CatalogService; "đã mua" thuộc OrderService.
    // Trang này chỉ gọi API; CatalogService không phản hồi thì báo 503 (trang "Dịch vụ tạm thời gián đoạn").
    // Đánh giá và danh sách yêu thích là dữ liệu của WebMvc (database riêng).
    private readonly YukiDbContext _db;
    private readonly ICatalogApiClient _catalogApi;
    private readonly IStorefrontApiClient _storefront;
    private readonly ILogger<ProductsController> _logger;

    public ProductsController(
        YukiDbContext db,
        ICatalogApiClient catalogApi,
        IStorefrontApiClient storefront,
        ILogger<ProductsController> logger)
    {
        _db = db;
        _catalogApi = catalogApi;
        _storefront = storefront;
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
            var brands = (await _catalogApi.GetBrandsAsync(cancellationToken))
                .Where(item => item.ProductCount > 0)
                .Select(item => new CatCount { Slug = item.Slug, Ten = item.Name, Count = item.ProductCount })
                .ToList();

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
                Brands = brands,
                TotalAllProducts = categories.Sum(item => item.Count)
            });
        }
        catch (Exception exception) when (IsCatalogUnavailable(exception, cancellationToken))
        {
            return CatalogUnavailable(exception, "Products/Index");
        }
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
            return CatalogUnavailable(exception, "Products/SecondHandIndex");
        }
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
            // Lượt xem cộng ở CatalogService (1 câu UPDATE, xem cùng lúc không mất lượt).
            product.LuotXem = await _storefront.AddViewAsync(product.Id, cancellationToken) ?? product.LuotXem;

            product.DanhGias = await _db.DanhGiaSanPhams
                .AsNoTracking()
                .Where(review => review.SanPhamId == product.Id)
                .ToListAsync(cancellationToken);
            // Tên người đánh giá lấy từ UserService (database riêng); không phản hồi thì hiện "Khách hàng".
            await UserLookup.FillAsync(HttpContext, product.DanhGias, review => review.TaiKhoanId, (review, user) => review.TaiKhoan = user);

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
                viewModel.MyReview = await _db.DanhGiaSanPhams.AsNoTracking().FirstOrDefaultAsync(
                    review => review.TaiKhoanId == userId && review.SanPhamId == product.Id,
                    cancellationToken);
                viewModel.HasReviewed = viewModel.MyReview != null;
                viewModel.HasPurchased = await HasPurchasedAsync(userId, product.Id, cancellationToken);
            }

            Response.Headers["X-Catalog-Source"] = "ApiGateway";
            return View(viewModel);
        }
        catch (Exception exception) when (IsCatalogUnavailable(exception, cancellationToken))
        {
            return CatalogUnavailable(exception, "Products/Show");
        }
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
            // Chỉ tăng lượt xem, không đổi "ngày cập nhật" (danh sách sắp theo ngày cập nhật không bị đảo).
            product.LuotXem = await _storefront.AddSecondHandViewAsync(product.Id, cancellationToken) ?? product.LuotXem;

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
            return CatalogUnavailable(exception, "Products/SecondHandShow");
        }
    }

    // Chỉ khách đã mua VÀ đã nhận hàng (trạng thái "đã giao") mới được đánh giá sản phẩm đó. Đơn hàng thuộc OrderService:
    // hỏi qua API; OrderService không phản hồi thì coi như chưa xác nhận được (không cho đánh giá mới lúc đó).
    private async Task<bool> HasPurchasedAsync(long taiKhoanId, long sanPhamId, CancellationToken cancellationToken)
    {
        try
        {
            return await _storefront.HasPurchasedAsync(taiKhoanId, sanPhamId, cancellationToken);
        }
        catch (Exception exception) when (IsCatalogUnavailable(exception, cancellationToken))
        {
            _logger.LogWarning(exception, "OrderService is unavailable; cannot check purchase of product {ProductId}.", sanPhamId);
            return false;
        }
    }

    // Sản phẩm theo slug qua CatalogService (null: không có hoặc ngừng bán). Ném lỗi nếu CatalogService không phản hồi.
    private async Task<SanPham?> FindProductAsync(string slug, CancellationToken cancellationToken) =>
        (await _catalogApi.GetProductAsync(slug, cancellationToken))?.ToModel();

    [HttpPost("/products/{slug}/reviews")]
    public async Task<IActionResult> ReviewStore(string slug, int so_sao, string? noi_dung)
    {
        if (User.Identity?.IsAuthenticated != true) return Redirect("/dang-nhap");
        SanPham? sp;
        try
        {
            sp = await FindProductAsync(slug, HttpContext.RequestAborted);
        }
        catch (Exception exception) when (IsCatalogUnavailable(exception, HttpContext.RequestAborted))
        {
            _logger.LogWarning(exception, "CatalogService is unavailable; review for {Slug} was not saved.", slug);
            TempData["ProductError"] = "Hệ thống sản phẩm tạm thời không phản hồi, vui lòng gửi đánh giá lại sau ít phút.";
            return Redirect("/products/" + slug);
        }
        if (sp == null) return NotFound();
        var uid = long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

        var existing = await _db.DanhGiaSanPhams.FirstOrDefaultAsync(d => d.TaiKhoanId == uid && d.SanPhamId == sp.Id);
        if (existing == null && !await HasPurchasedAsync(uid, sp.Id, HttpContext.RequestAborted))
        {
            TempData["ProductError"] = "Bạn cần mua và nhận hàng thành công sản phẩm này trước khi đánh giá.";
            return Redirect("/products/" + slug);
        }

        noi_dung = noi_dung?.Trim();
        if (noi_dung?.Length > 1000)
        {
            TempData["ProductError"] = "Nội dung đánh giá tối đa 1000 ký tự.";
            return Redirect("/products/" + slug);
        }

        // Giao diện chỉ gửi 1-5 sao; giá trị khác (form sửa tay) bị từ chối thay vì âm thầm đổi thành 1 hoặc 5.
        if (so_sao is < 1 or > 5)
        {
            TempData["ProductError"] = "Vui lòng chọn từ 1 đến 5 sao.";
            return Redirect("/products/" + slug);
        }
        var soSao = (byte)so_sao;
        if (existing != null)
        {
            // Sửa lại đánh giá đã viết trước đó (chỉ đánh giá đang hiện mới nằm trong điểm tổng).
            var oldStars = existing.SoSao;
            var counted = existing.IsActive;
            existing.SoSao = soSao;
            existing.NoiDung = noi_dung;
            existing.NgayCapNhat = DateTime.Now;
            await _db.SaveChangesAsync();
            if (counted) await ApplyReviewQuietlyAsync(sp, soSao, oldStars);
            TempData["ProductMsg"] = "Đã cập nhật đánh giá của bạn.";
        }
        else
        {
            _db.DanhGiaSanPhams.Add(new DanhGiaSanPham
            {
                SanPhamId = sp.Id,
                TaiKhoanId = uid,
                SoSao = soSao,
                NoiDung = noi_dung,
                IsVerifiedPurchase = true,
                IsActive = true,
                NgayTao = DateTime.Now,
            });
            try
            {
                await _db.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                // Bấm gửi 2 lần liền: lần sau vướng chỉ mục duy nhất (db/31). Không cộng điểm đánh giá lần hai.
                _db.ChangeTracker.Clear();
                if (!await _db.DanhGiaSanPhams.AnyAsync(d => d.TaiKhoanId == uid && d.SanPhamId == sp.Id)) throw;
                TempData["ProductMsg"] = "Đánh giá của bạn đã được ghi nhận.";
                return Redirect("/products/" + slug);
            }
            await ApplyReviewQuietlyAsync(sp, soSao, null);

            _db.ThongBaos.Add(new ThongBao
            {
                TaiKhoanId = uid, DoiTuong = "customer", Loai = "danh_gia",
                TieuDe = "Đã gửi đánh giá",
                NoiDung = $"Bạn vừa đánh giá {soSao} sao cho \"{sp.Ten}\". Cảm ơn đóng góp của bạn!",
                HinhAnh = sp.MainImagePath(),
                Link = "/products/" + slug, DaDoc = false, CreatedAt = DateTime.Now,
            });
            await _db.SaveChangesAsync();
            TempData["ProductMsg"] = "Cảm ơn bạn đã đánh giá sản phẩm!";
        }

        return Redirect("/products/" + slug);
    }

    // Điểm tổng trên sản phẩm (Shared/ReviewStats.cs) cộng dồn ở CatalogService, sau khi đánh giá đã lưu ở WebMvc.
    // CatalogService không phản hồi đúng lúc đó: đánh giá vẫn lưu, điểm tổng chưa cộng và chỉ ghi log.
    private async Task ApplyReviewQuietlyAsync(SanPham product, int newStars, int? oldStars)
    {
        try
        {
            if (!await _storefront.ApplyReviewAsync(product.Id, newStars, oldStars, CancellationToken.None))
                _logger.LogWarning("CatalogService did not update the rating of product {ProductId}.", product.Id);
        }
        catch (Exception exception) when (IsCatalogUnavailable(exception, CancellationToken.None))
        {
            _logger.LogError(exception, "Review saved but CatalogService did not update the rating of product {ProductId}.", product.Id);
        }
    }

    [HttpPost("/products/{slug}/wishlist")]
    public async Task<IActionResult> WishlistAdd(string slug)
    {
        if (User.Identity?.IsAuthenticated != true) return Redirect("/dang-nhap");
        SanPham? sp;
        try
        {
            sp = await FindProductAsync(slug, HttpContext.RequestAborted);
        }
        catch (Exception exception) when (IsCatalogUnavailable(exception, HttpContext.RequestAborted))
        {
            return CatalogUnavailable(exception, "Products/WishlistAdd");
        }
        if (sp == null) return NotFound();
        var uid = long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        if (!await _db.Wishlists.AnyAsync(w => w.TaiKhoanId == uid && w.SanPhamId == sp.Id))
        {
            _db.Wishlists.Add(new Wishlist { TaiKhoanId = uid, SanPhamId = sp.Id, NgayTao = DateTime.Now });
            try
            {
                await _db.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                // Bấm tim 2 lần liền: mục yêu thích đã có thì coi như xong.
                _db.ChangeTracker.Clear();
                if (!await _db.Wishlists.AnyAsync(w => w.TaiKhoanId == uid && w.SanPhamId == sp.Id)) throw;
            }
        }
        return Redirect("/products/" + slug);
    }

    [HttpPost("/wishlist/{id:int}/xoa")]
    public async Task<IActionResult> WishlistRemove(int id, string? slug)
    {
        if (User.Identity?.IsAuthenticated != true) return Redirect("/dang-nhap");
        var uid = long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        // Chỉ xóa được mục yêu thích của chính mình (trước đây đoán id là xóa được của người khác).
        var wl = await _db.Wishlists.FirstOrDefaultAsync(w => w.Id == id && w.TaiKhoanId == uid);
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

    private IActionResult CatalogUnavailable(Exception exception, string action)
    {
        _logger.LogWarning(exception, "Catalog API through Gateway is unavailable ({Action}).", action);
        Response.Headers["X-Catalog-Source"] = "Unavailable";
        return StatusCode(StatusCodes.Status503ServiceUnavailable);
    }
}
