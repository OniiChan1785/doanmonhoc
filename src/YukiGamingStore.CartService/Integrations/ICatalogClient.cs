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
    public List<CatalogVariantDto> Variants { get; init; } = new();
}

// Màu đang bán, theo thứ tự Id như trang chi tiết sản phẩm.
public sealed class CatalogVariantDto
{
    public string Name { get; init; } = "";
    public decimal PriceDiff { get; init; }
    // Tồn riêng của màu (chỉ dùng khi sản phẩm có từ 2 màu, Shared/ColorStockRules.cs).
    public int Stock { get; init; }
}
