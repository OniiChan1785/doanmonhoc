namespace YukiGamingStore.Integrations.Catalog;

public interface ICatalogApiClient
{
    Task<PagedCatalogResponse<ProductApiItem>> GetProductsAsync(
        CatalogQuery query,
        CancellationToken cancellationToken);

    Task<ProductApiDetail?> GetProductAsync(string slug, CancellationToken cancellationToken);

    Task<PagedCatalogResponse<SecondHandProductApiItem>> GetSecondHandProductsAsync(
        CatalogQuery query,
        CancellationToken cancellationToken);

    Task<SecondHandPageApiResponse> GetSecondHandPageAsync(
        CatalogQuery query,
        CancellationToken cancellationToken);

    Task<SecondHandProductApiDetail?> GetSecondHandProductAsync(
        string slug,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<CategoryApiItem>> GetCategoriesAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<BrandApiItem>> GetBrandsAsync(CancellationToken cancellationToken);
}
