using YukiGamingStore.Models;

namespace YukiGamingStore.Web.Models;

// Phân trang đơn giản (thay cho paginator của Laravel)
public class PagedList<T>
{
    public List<T> Items { get; set; } = new();
    public int Page { get; set; }
    public int PageSize { get; set; }
    public int TotalItems { get; set; }
    public int TotalPages => (int)Math.Ceiling(TotalItems / (double)PageSize);
    public bool HasPrev => Page > 1;
    public bool HasNext => Page < TotalPages;
}

public class CatCount
{
    public string Slug { get; set; } = "";
    public string Ten { get; set; } = "";
    public string? Icon { get; set; }
    public int Count { get; set; }
}

public class ProductFilters
{
    public string? Q { get; set; }
    public string? Category { get; set; }
    public string? Brand { get; set; }
    public long? PriceMin { get; set; }
    public long? PriceMax { get; set; }
    public string? Tag { get; set; }
    public string Sort { get; set; } = "default";
}

public class ProductListViewModel
{
    public PagedList<SanPham> Products { get; set; } = new();
    public List<CatCount> Categories { get; set; } = new();
    public List<CatCount> Brands { get; set; } = new();   // thương hiệu có sản phẩm đang bán (bộ lọc /products)
    public int TotalAllProducts { get; set; }
    public ProductFilters Filters { get; set; } = new();
}

public class ProductDetailViewModel
{
    public SanPham Product { get; set; } = null!;
    public List<SanPham> Related { get; set; } = new();
    public bool HasReviewed { get; set; }
    public bool HasPurchased { get; set; }
    public DanhGiaSanPham? MyReview { get; set; }
    public bool IsWishlisted { get; set; }
    public int WishlistId { get; set; }
}

public class SecondHandProductListViewModel
{
    public PagedList<SanPham2nd> Products { get; set; } = new();
    public List<CatCount> Categories { get; set; } = new();
    public List<CatCount> Brands { get; set; } = new();   // thương hiệu có sản phẩm đang bán (bộ lọc /products)
    public int TotalAllProducts { get; set; }
    public ProductFilters Filters { get; set; } = new();
    public List<SanPham2nd> Featured { get; set; } = new();
}

public class SecondHandProductDetailViewModel
{
    public SanPham2nd Product { get; set; } = null!;
    public List<SanPham2nd> Related { get; set; } = new();
}
