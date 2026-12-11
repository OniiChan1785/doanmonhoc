using Microsoft.AspNetCore.Mvc;
using YukiGamingStore.CatalogService.DTOs;
using YukiGamingStore.CatalogService.Models;
using YukiGamingStore.CatalogService.Services;

namespace YukiGamingStore.CatalogService.Controllers;

// API cho các trang phía khách của WebMvc (cần khóa nội bộ như mọi /api/* của service).
[ApiController]
[Route("api/catalog/storefront")]
public sealed class StorefrontController(StorefrontCatalogService storefront) : ControllerBase
{
    [HttpGet("home")]
    public async Task<ActionResult<StorefrontHomeDto>> Home(CancellationToken cancellationToken) =>
        Ok(await storefront.HomeAsync(cancellationToken));

    [HttpGet("sitemap")]
    public async Task<ActionResult<StorefrontSitemapDto>> Sitemap(CancellationToken cancellationToken) =>
        Ok(await storefront.SitemapAsync(cancellationToken));

    [HttpGet("stats")]
    public async Task<ActionResult<StorefrontStatsDto>> Stats(CancellationToken cancellationToken) =>
        Ok(await storefront.StatsAsync(cancellationToken));

    [HttpPost("products/by-ids")]
    public async Task<ActionResult<List<SanPham>>> ProductsByIds([FromBody] ProductIdsRequest request, CancellationToken cancellationToken) =>
        Ok(await storefront.ProductsByIdsAsync(request.Ids ?? new List<long>(), cancellationToken));

    [HttpPost("products/{id:long}/view")]
    public async Task<IActionResult> View(long id, CancellationToken cancellationToken) =>
        await storefront.AddViewAsync(id, cancellationToken) is { } views ? Ok(new { views }) : NotFound();

    [HttpPost("products-2nd/{id:long}/view")]
    public async Task<IActionResult> SecondHandView(long id, CancellationToken cancellationToken) =>
        await storefront.AddSecondHandViewAsync(id, cancellationToken) is { } views ? Ok(new { views }) : NotFound();

    [HttpPost("products/{id:long}/review")]
    public async Task<IActionResult> Review(long id, [FromBody] ReviewRatingRequest request, CancellationToken cancellationToken) =>
        await storefront.ApplyReviewAsync(id, request, cancellationToken) ? Ok(new { success = true }) : NotFound(new { success = false });
}
