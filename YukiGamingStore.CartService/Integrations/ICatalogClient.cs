namespace YukiGamingStore.CartService.Integrations;

public interface ICatalogClient
{
    Task<CatalogProductDto?> GetCartProductAsync(long productId, CancellationToken cancellationToken);
}

public sealed class CatalogProductDto
{
    public long Id { get; init; }
    public string Name { get; init; } = "";
    public string Slug { get; init; } = "";
    public string? BrandName { get; init; }
    public decimal Price { get; init; }
    public int Stock { get; init; }
    public string? MainImage { get; init; }
}
