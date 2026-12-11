using Microsoft.AspNetCore.Mvc;
using YukiGamingStore.CatalogService.DTOs;
using YukiGamingStore.CatalogService.Models;
using YukiGamingStore.CatalogService.Services;

namespace YukiGamingStore.CatalogService.Controllers;

// API quản trị cho trang admin của WebMvc (sản phẩm, màu, ảnh, danh mục, thương hiệu, hàng 2ND).
// Như mọi /api/* của service: bắt buộc khóa nội bộ X-Internal-Api-Key. Phân quyền admin/nhân viên làm ở WebMvc.
[ApiController]
[Route("api/catalog/admin")]
public sealed class AdminCatalogController(AdminCatalogService admin) : ControllerBase
{
    [HttpGet("products")]
    public async Task<ActionResult<List<SanPham>>> Products(string? q, int? take, int? lowStock, CancellationToken cancellationToken) =>
        Ok(await admin.ListProductsAsync(q, take, lowStock, cancellationToken));

    [HttpGet("products/stats")]
    public async Task<IActionResult> ProductStats(int lowStock = 5, CancellationToken cancellationToken = default) =>
        Ok(await admin.ProductStatsAsync(lowStock, cancellationToken));

    [HttpPost("products/by-ids")]
    public async Task<ActionResult<List<SanPham>>> ProductsByIds([FromBody] ProductIdsRequest request, CancellationToken cancellationToken) =>
        Ok(await admin.ProductsByIdsAsync(request.Ids ?? new List<long>(), cancellationToken));

    [HttpGet("products/{id:long}")]
    public async Task<ActionResult<SanPham>> Product(long id, CancellationToken cancellationToken) =>
        await admin.GetProductAsync(id, cancellationToken) is { } product ? Ok(product) : NotFound();

    [HttpPost("products")]
    public async Task<ActionResult<AdminSaveResult>> CreateProduct([FromBody] AdminProductSaveRequest request, CancellationToken cancellationToken) =>
        Ok(await admin.SaveProductAsync(null, request, cancellationToken));

    [HttpPut("products/{id:long}")]
    public async Task<ActionResult<AdminSaveResult>> UpdateProduct(long id, [FromBody] AdminProductSaveRequest request, CancellationToken cancellationToken) =>
        Ok(await admin.SaveProductAsync(id, request, cancellationToken));

    [HttpPost("products/{id:long}/delete")]
    public async Task<IActionResult> DeleteProduct(long id, CancellationToken cancellationToken) =>
        Ok(new { success = await admin.DeleteProductAsync(id, cancellationToken) });

    [HttpPost("products/{id:long}/toggle")]
    public async Task<IActionResult> ToggleProduct(long id, CancellationToken cancellationToken) =>
        Ok(new { success = await admin.ToggleProductAsync(id, cancellationToken) });

    [HttpGet("categories")]
    public async Task<ActionResult<List<DanhMuc>>> Categories(bool activeOnly = false, CancellationToken cancellationToken = default) =>
        Ok(await admin.ListCategoriesAsync(activeOnly, cancellationToken));

    [HttpGet("categories/product-counts")]
    public async Task<ActionResult<Dictionary<long, int>>> CategoryCounts(CancellationToken cancellationToken) =>
        Ok(await admin.CategoryProductCountsAsync(cancellationToken));

    [HttpGet("categories/{id:long}")]
    public async Task<ActionResult<DanhMuc>> Category(long id, CancellationToken cancellationToken) =>
        await admin.GetCategoryAsync(id, cancellationToken) is { } category ? Ok(category) : NotFound();

    [HttpPost("categories")]
    public async Task<ActionResult<AdminSaveResult>> CreateCategory([FromBody] AdminCategorySaveRequest request, CancellationToken cancellationToken) =>
        Ok(await admin.SaveCategoryAsync(null, request, cancellationToken));

    [HttpPut("categories/{id:long}")]
    public async Task<ActionResult<AdminSaveResult>> UpdateCategory(long id, [FromBody] AdminCategorySaveRequest request, CancellationToken cancellationToken) =>
        Ok(await admin.SaveCategoryAsync(id, request, cancellationToken));

    [HttpPost("categories/{id:long}/toggle")]
    public async Task<IActionResult> ToggleCategory(long id, CancellationToken cancellationToken) =>
        Ok(new { success = await admin.ToggleCategoryAsync(id, cancellationToken) });

    [HttpGet("brands")]
    public async Task<ActionResult<List<ThuongHieu>>> Brands(bool activeOnly = false, CancellationToken cancellationToken = default) =>
        Ok(await admin.ListBrandsAsync(activeOnly, cancellationToken));

    [HttpGet("second-hand")]
    public async Task<ActionResult<List<SanPham2nd>>> SecondHand(string? q, CancellationToken cancellationToken) =>
        Ok(await admin.ListSecondHandAsync(q, cancellationToken));

    [HttpGet("second-hand/{id:long}")]
    public async Task<ActionResult<SanPham2nd>> SecondHandItem(long id, CancellationToken cancellationToken) =>
        await admin.GetSecondHandAsync(id, cancellationToken) is { } item ? Ok(item) : NotFound();

    [HttpPost("second-hand")]
    public async Task<ActionResult<AdminSaveResult>> CreateSecondHand([FromBody] SanPham2nd input, CancellationToken cancellationToken) =>
        Ok(await admin.SaveSecondHandAsync(null, input, cancellationToken));

    [HttpPut("second-hand/{id:long}")]
    public async Task<ActionResult<AdminSaveResult>> UpdateSecondHand(long id, [FromBody] SanPham2nd input, CancellationToken cancellationToken) =>
        Ok(await admin.SaveSecondHandAsync(id, input, cancellationToken));

    [HttpPost("second-hand/{id:long}/toggle")]
    public async Task<IActionResult> ToggleSecondHand(long id, CancellationToken cancellationToken) =>
        Ok(new { success = await admin.ToggleSecondHandAsync(id, cancellationToken) });
}
