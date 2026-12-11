using YukiGamingStore.CatalogService.DTOs;

namespace YukiGamingStore.CatalogService.Services;

public interface ICatalogService
{
    Task<PagedResult<ProductListItemDto>> GetProductsAsync(
        string? query,
        string? category,
        string? brand,
        decimal? minimumPrice,
        decimal? maximumPrice,
        string? tag,
        string? sort,
        int page,
        int pageSize,
        CancellationToken cancellationToken);

    Task<ProductDetailDto?> GetProductAsync(string slug, CancellationToken cancellationToken);
    Task<CartProductDto?> GetCartProductAsync(long id, CancellationToken cancellationToken);

    Task<IReadOnlyList<CartProductDto>> GetCartProductsAsync(IReadOnlyList<long> ids, CancellationToken cancellationToken);

    Task<PagedResult<SecondHandProductDto>> GetSecondHandProductsAsync(
        string? query,
        string? category,
        string? brand,
        decimal? minimumPrice,
        decimal? maximumPrice,
        string? sort,
        int page,
        int pageSize,
        CancellationToken cancellationToken);

    Task<SecondHandPageDto> GetSecondHandPageAsync(
        string? query,
        string? category,
        string? brand,
        decimal? minimumPrice,
        decimal? maximumPrice,
        string? sort,
        int page,
        int pageSize,
        CancellationToken cancellationToken);

    Task<SecondHandProductDetailDto?> GetSecondHandProductAsync(
        string slug,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<CategoryDto>> GetCategoriesAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<BrandDto>> GetBrandsAsync(CancellationToken cancellationToken);
}
