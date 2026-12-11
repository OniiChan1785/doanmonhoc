namespace YukiGamingStore.Integrations.Catalog;

public sealed class CatalogQuery
{
    public string? Q { get; init; }
    public string? Category { get; init; }
    public string? Brand { get; init; }
    public long? PriceMin { get; init; }
    public long? PriceMax { get; init; }
    public string? Tag { get; init; }
    public string? Sort { get; init; }
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 12;
}

public sealed class PagedCatalogResponse<T>
{
    public List<T> Items { get; init; } = new();
    public int Page { get; init; }
    public int PageSize { get; init; }
    public int TotalItems { get; init; }
    public int TotalPages { get; init; }
}

public sealed class ProductApiItem
{
    public long Id { get; init; }
    public string Name { get; init; } = "";
    public string Slug { get; init; } = "";
    public string CategoryName { get; init; } = "";
    public string CategorySlug { get; init; } = "";
    public string? BrandName { get; init; }
    public string? BrandSlug { get; init; }
    public string? ShortDescription { get; init; }
    public decimal Price { get; init; }
    public decimal? OriginalPrice { get; init; }
    public int Stock { get; init; }
    public decimal Rating { get; init; }
    public int ReviewCount { get; init; }
    public bool IsHot { get; init; }
    public bool IsSale { get; init; }
    public string? MainImage { get; init; }
    // Khoảng giá theo màu (Shared/VariantPriceRules). 0 khi CatalogService bản cũ chưa gửi trường này.
    public decimal LowestPrice { get; init; }
    public decimal HighestPrice { get; init; }
}

public sealed class ProductApiDetail
{
    public long Id { get; init; }
    public string Name { get; init; } = "";
    public string Slug { get; init; } = "";
    public string CategoryName { get; init; } = "";
    public string CategorySlug { get; init; } = "";
    public string? BrandName { get; init; }
    public string? BrandSlug { get; init; }
    public string? ShortDescription { get; init; }
    public string? Description { get; init; }
    public decimal Price { get; init; }
    public decimal? OriginalPrice { get; init; }
    public int Stock { get; init; }
    public int ViewCount { get; init; }
    public int SoldCount { get; init; }
    public decimal Rating { get; init; }
    public int ReviewCount { get; init; }
    public bool IsHot { get; init; }
    public bool IsSale { get; init; }
    public List<ProductImageApiItem> Images { get; init; } = new();
    public List<ProductVariantApiItem> Variants { get; init; } = new();
    public List<ProductSpecificationApiItem> Specifications { get; init; } = new();
}

public sealed class ProductImageApiItem
{
    public long Id { get; init; }
    public string Path { get; init; } = "";
    public int Order { get; init; }
    public bool IsMain { get; init; }
}

public sealed class ProductVariantApiItem
{
    public long Id { get; init; }
    public string Name { get; init; } = "";
    public string? HexColor { get; init; }
    public long? ImageId { get; init; }
    public decimal PriceAdjustment { get; init; }
    public int Stock { get; init; }
}

public sealed class ProductSpecificationApiItem
{
    public long Id { get; init; }
    public string Name { get; init; } = "";
    public string Value { get; init; } = "";
    public int Order { get; init; }
}

public sealed class SecondHandProductApiItem
{
    public long Id { get; init; }
    public string Name { get; init; } = "";
    public string Slug { get; init; } = "";
    public string CategoryName { get; init; } = "";
    public string CategorySlug { get; init; } = "";
    public string? BrandName { get; init; }
    public string? ShortDescription { get; init; }
    public decimal Price { get; init; }
    public decimal? OriginalPrice { get; init; }
    public int Stock { get; init; }
    public string? Condition { get; init; }
    public string? Tag { get; init; }
    public string MainImage { get; init; } = "";
    public decimal Rating { get; init; }
    public int ReviewCount { get; init; }
}

public sealed class SecondHandProductApiDetail
{
    public long Id { get; init; }
    public string Name { get; init; } = "";
    public string Slug { get; init; } = "";
    public string CategoryName { get; init; } = "";
    public string CategorySlug { get; init; } = "";
    public string? BrandName { get; init; }
    public string? ShortDescription { get; init; }
    public string? Description { get; init; }
    public decimal Price { get; init; }
    public decimal? OriginalPrice { get; init; }
    public int Stock { get; init; }
    public string? Condition { get; init; }
    public string? Tag { get; init; }
    public decimal Rating { get; init; }
    public int ReviewCount { get; init; }
    public int ViewCount { get; init; }
    public List<string> Images { get; init; } = new();
}

public sealed class SecondHandCategoryApiItem
{
    public string Name { get; init; } = "";
    public string Slug { get; init; } = "";
    public string Icon { get; init; } = "";
    public int ProductCount { get; init; }
}

public sealed class SecondHandPageApiResponse
{
    public PagedCatalogResponse<SecondHandProductApiItem> Products { get; init; } = new();
    public int TotalAllProducts { get; init; }
    public List<SecondHandCategoryApiItem> Categories { get; init; } = new();
    public List<SecondHandProductApiItem> Featured { get; init; } = new();
}

public sealed class CategoryApiItem
{
    public long Id { get; init; }
    public string Name { get; init; } = "";
    public string Slug { get; init; } = "";
    public string? Icon { get; init; }
    public int ProductCount { get; init; }
}

public sealed class BrandApiItem
{
    public long Id { get; init; }
    public string Name { get; init; } = "";
    public string Slug { get; init; } = "";
    public string? Logo { get; init; }
    public int ProductCount { get; init; }
}
