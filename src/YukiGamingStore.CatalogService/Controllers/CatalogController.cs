using Microsoft.AspNetCore.Mvc;
using YukiGamingStore.CatalogService.DTOs;
using YukiGamingStore.CatalogService.Services;

namespace YukiGamingStore.CatalogService.Controllers;

[ApiController]
[Route("api/catalog")]
public sealed class CatalogController(ICatalogService catalogService) : ControllerBase
{
    [HttpGet("products")]
    [ProducesResponseType<PagedResult<ProductListItemDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<ProductListItemDto>>> GetProducts(
        [FromQuery] string? q,
        [FromQuery] string? category,
        [FromQuery] string? brand,
        [FromQuery(Name = "price_min")] decimal? minimumPrice,
        [FromQuery(Name = "price_max")] decimal? maximumPrice,
        [FromQuery] string? tag,
        [FromQuery] string? sort,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 12,
        CancellationToken cancellationToken = default) =>
        Ok(await catalogService.GetProductsAsync(
            q, category, brand, minimumPrice, maximumPrice, tag, sort, page, pageSize, cancellationToken));

    [HttpGet("products/{slug}")]
    [ProducesResponseType<ProductDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProductDetailDto>> GetProduct(
        string slug,
        CancellationToken cancellationToken)
    {
        var product = await catalogService.GetProductAsync(slug, cancellationToken);
        return product is null
            ? NotFound(new ProblemDetails { Title = "Product not found", Detail = $"No active product has slug '{slug}'." })
            : Ok(product);
    }

    [HttpGet("products/{id:long}/cart")]
    [ProducesResponseType<CartProductDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<CartProductDto>> GetCartProduct(
        long id,
        CancellationToken cancellationToken)
    {
        var product = await catalogService.GetCartProductAsync(id, cancellationToken);
        return product is null
            ? NotFound(new ProblemDetails { Title = "Product not found", Detail = $"No active product has id '{id}'." })
            : Ok(product);
    }

    // Nhiều sản phẩm một lần (OrderService kiểm tra giá/màu khi tạo đơn). Chỉ trả sản phẩm đang bán.
    [HttpPost("products/cart-batch")]
    public async Task<ActionResult<IReadOnlyList<CartProductDto>>> GetCartProducts(
        [FromBody] ProductIdsRequest request,
        CancellationToken cancellationToken) =>
        Ok(await catalogService.GetCartProductsAsync(request.Ids ?? new List<long>(), cancellationToken));

    [HttpGet("products-2nd")]
    [ProducesResponseType<PagedResult<SecondHandProductDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<SecondHandProductDto>>> GetSecondHandProducts(
        [FromQuery] string? q,
        [FromQuery] string? category,
        [FromQuery] string? brand,
        [FromQuery(Name = "price_min")] decimal? minimumPrice,
        [FromQuery(Name = "price_max")] decimal? maximumPrice,
        [FromQuery] string? sort,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 12,
        CancellationToken cancellationToken = default) =>
        Ok(await catalogService.GetSecondHandProductsAsync(
            q, category, brand, minimumPrice, maximumPrice, sort, page, pageSize, cancellationToken));

    [HttpGet("products-2nd/page")]
    [ProducesResponseType<SecondHandPageDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<SecondHandPageDto>> GetSecondHandPage(
        [FromQuery] string? q,
        [FromQuery] string? category,
        [FromQuery] string? brand,
        [FromQuery(Name = "price_min")] decimal? minimumPrice,
        [FromQuery(Name = "price_max")] decimal? maximumPrice,
        [FromQuery] string? sort,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 12,
        CancellationToken cancellationToken = default) =>
        Ok(await catalogService.GetSecondHandPageAsync(
            q, category, brand, minimumPrice, maximumPrice, sort, page, pageSize, cancellationToken));

    [HttpGet("products-2nd/{slug}")]
    [ProducesResponseType<SecondHandProductDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SecondHandProductDetailDto>> GetSecondHandProduct(
        string slug,
        CancellationToken cancellationToken)
    {
        var product = await catalogService.GetSecondHandProductAsync(slug, cancellationToken);
        return product is null
            ? NotFound(new ProblemDetails { Title = "Second-hand product not found", Detail = $"No active 2ND product has slug '{slug}'." })
            : Ok(product);
    }

    [HttpGet("categories")]
    [ProducesResponseType<IReadOnlyList<CategoryDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<CategoryDto>>> GetCategories(CancellationToken cancellationToken) =>
        Ok(await catalogService.GetCategoriesAsync(cancellationToken));

    [HttpGet("brands")]
    [ProducesResponseType<IReadOnlyList<BrandDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<BrandDto>>> GetBrands(CancellationToken cancellationToken) =>
        Ok(await catalogService.GetBrandsAsync(cancellationToken));
}
