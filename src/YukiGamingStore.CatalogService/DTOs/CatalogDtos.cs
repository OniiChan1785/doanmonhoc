namespace YukiGamingStore.CatalogService.DTOs;

public sealed record PagedResult<T>(
    IReadOnlyList<T> Items,
    int Page,
    int PageSize,
    int TotalItems,
    int TotalPages);

public sealed record ProductListItemDto(
    long Id,
    string Name,
    string Slug,
    string CategoryName,
    string CategorySlug,
    string? BrandName,
    string? BrandSlug,
    string? ShortDescription,
    decimal Price,
    decimal? OriginalPrice,
    int Stock,
    decimal Rating,
    int ReviewCount,
    bool IsHot,
    bool IsSale,
    string? MainImage,
    // Khoảng giá theo màu (Shared/VariantPriceRules); bằng Price khi các màu cùng giá.
    decimal LowestPrice,
    decimal HighestPrice);

public sealed record CartProductDto(
    long Id,
    string Name,
    string Slug,
    string? BrandName,
    decimal Price,
    int Stock,
    string? MainImage,
    IReadOnlyList<CartVariantDto> Variants);

// Màu đang bán (theo thứ tự Id như trang chi tiết). Giỏ/đơn dùng để cộng giá chênh lệch theo màu.
// Không trả tồn theo màu: tồn kho dùng để chặn đặt hàng là tồn của sản phẩm (bien_the_san_pham.so_luong_ton
// không được cập nhật khi bán hay nhập kho).
public sealed record CartVariantDto(string Name, decimal PriceDiff);

public sealed record ProductImageDto(long Id, string Path, int Order, bool IsMain);

public sealed record ProductVariantDto(
    long Id,
    string Name,
    string? HexColor,
    long? ImageId,
    decimal PriceAdjustment,
    int Stock);

public sealed record ProductSpecificationDto(long Id, string Name, string Value, int Order);

public sealed record ProductDetailDto(
    long Id,
    string Name,
    string Slug,
    string CategoryName,
    string CategorySlug,
    string? BrandName,
    string? BrandSlug,
    string? ShortDescription,
    string? Description,
    decimal Price,
    decimal? OriginalPrice,
    int Stock,
    int ViewCount,
    int SoldCount,
    decimal Rating,
    int ReviewCount,
    bool IsHot,
    bool IsSale,
    IReadOnlyList<ProductImageDto> Images,
    IReadOnlyList<ProductVariantDto> Variants,
    IReadOnlyList<ProductSpecificationDto> Specifications);

public sealed record SecondHandProductDto(
    long Id,
    string Name,
    string Slug,
    string CategoryName,
    string CategorySlug,
    string? BrandName,
    string? ShortDescription,
    decimal Price,
    decimal? OriginalPrice,
    int Stock,
    string? Condition,
    string? Tag,
    string MainImage,
    decimal Rating,
    int ReviewCount);

public sealed record SecondHandProductDetailDto(
    long Id,
    string Name,
    string Slug,
    string CategoryName,
    string CategorySlug,
    string? BrandName,
    string? ShortDescription,
    string? Description,
    decimal Price,
    decimal? OriginalPrice,
    int Stock,
    string? Condition,
    string? Tag,
    decimal Rating,
    int ReviewCount,
    int ViewCount,
    IReadOnlyList<string> Images);

public sealed record SecondHandCategoryDto(
    string Name,
    string Slug,
    string Icon,
    int ProductCount);

public sealed record SecondHandPageDto(
    PagedResult<SecondHandProductDto> Products,
    int TotalAllProducts,
    IReadOnlyList<SecondHandCategoryDto> Categories,
    IReadOnlyList<SecondHandProductDto> Featured);

public sealed record CategoryDto(long Id, string Name, string Slug, string? Icon, int ProductCount);

public sealed record BrandDto(long Id, string Name, string Slug, string? Logo, int ProductCount);
