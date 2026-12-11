namespace YukiGamingStore.OrderService.Integrations;

// CatalogService là chủ dữ liệu sản phẩm và tồn kho (database riêng YukiGamingStore_Catalog).
// OrderService không đọc/ghi thẳng bảng sản phẩm nữa mà gọi các API dưới đây.
public interface ICatalogClient
{
    // Sản phẩm đang bán (giá, màu, tồn) để kiểm tra đơn. Sản phẩm ngừng bán/không tồn tại thì không có trong kết quả.
    Task<IReadOnlyList<CatalogProduct>> GetProductsAsync(IReadOnlyList<long> ids, CancellationToken cancellationToken);

    Task<StockResult> ReserveAsync(string orderCode, IReadOnlyList<StockLine> items, CancellationToken cancellationToken);

    // requireReserved = true: bước bù trừ (chỉ cộng lại nếu đơn đã giữ kho); false: hủy đơn.
    Task<StockResult> ReleaseAsync(string orderCode, IReadOnlyList<StockLine> items, bool requireReserved,
        CancellationToken cancellationToken);
}

public sealed record CatalogProduct(long Id, string Name, string Slug, string? BrandName, decimal Price, int Stock,
    string? MainImage, List<CatalogVariant> Variants);

public sealed record CatalogVariant(string Name, decimal PriceDiff, int Stock);

public sealed record StockLine(long ProductId, string? Color, int Quantity);

public sealed record StockResult(bool Success, string? Message);
