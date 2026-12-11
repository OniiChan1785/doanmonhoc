using Microsoft.EntityFrameworkCore;
using YukiGamingStore.CatalogService.DTOs;
using YukiGamingStore.CatalogService.Models;
using YukiGamingStore.CatalogService.Repositories;

namespace YukiGamingStore.CatalogService.Services;

public sealed class CatalogService(ICatalogRepository repository) : ICatalogService
{
    public async Task<PagedResult<ProductListItemDto>> GetProductsAsync(
        string? query,
        string? category,
        string? brand,
        decimal? minimumPrice,
        decimal? maximumPrice,
        string? tag,
        string? sort,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var products = repository.QueryProducts();

        if (!string.IsNullOrWhiteSpace(query))
        {
            var keyword = query.Trim();
            products = products.Where(product =>
                product.Ten.Contains(keyword)
                || (product.MoTaNgan != null && product.MoTaNgan.Contains(keyword))
                || (product.ThuongHieu != null && product.ThuongHieu.Ten.Contains(keyword)));
        }

        if (!string.IsNullOrWhiteSpace(category) && category != "all")
            products = products.Where(product => product.DanhMuc != null && product.DanhMuc.Slug == category);
        if (!string.IsNullOrWhiteSpace(brand) && brand != "all")
            products = products.Where(product => product.ThuongHieu != null && product.ThuongHieu.Slug == brand);
        if (minimumPrice.HasValue || maximumPrice.HasValue)
        {
            // Lọc theo giá khách mua được (giá bán + phụ thu màu, quy tắc ở Shared/VariantPriceRules.cs):
            // khớp nếu có ít nhất một mức giá nằm trong khoảng. Trước đây chỉ so giá bán gốc, nên màu rẻ hơn bị lọc mất.
            var hasMin = minimumPrice.HasValue;
            var min = minimumPrice ?? 0;
            var hasMax = maximumPrice.HasValue;
            var max = maximumPrice ?? 0;
            products = products.Where(product =>
                (product.BienThes.Count(variant => variant.IsActive) < 2
                    && (!hasMin || product.GiaBan >= min) && (!hasMax || product.GiaBan <= max))
                || product.BienThes.Any(variant => variant.IsActive
                    && (!hasMin || product.GiaBan + variant.GiaChenhLech >= min)
                    && (!hasMax || product.GiaBan + variant.GiaChenhLech <= max)));
        }
        if (tag == "sale")
            products = products.Where(product => product.IsSale);
        else if (tag == "hot")
            products = products.Where(product => product.IsHot);

        products = (sort ?? "default") switch
        {
            // Sắp theo giá thấp nhất mua được, đúng con số "Từ X" trên thẻ sản phẩm.
            "price-asc" => products.OrderBy(LowestPrice),
            "price-desc" => products.OrderByDescending(LowestPrice),
            "name" => products.OrderBy(product => product.Ten),
            "newest" => products.OrderByDescending(product => product.NgayTao),
            "rating" => products.OrderByDescending(product => product.DiemDanhGia)
                .ThenByDescending(product => product.SoLuongDanhGia),
            "best-seller" => products.OrderByDescending(product => product.LuotBan),
            _ => products.OrderByDescending(product => product.IsHot)
                .ThenByDescending(product => product.IsSale)
                .ThenByDescending(product => product.NgayTao)
        };

        var (safePage, safePageSize) = NormalizePaging(page, pageSize);
        var totalItems = await products.CountAsync(cancellationToken);
        var entities = await products
            .Skip((safePage - 1) * safePageSize)
            .Take(safePageSize)
            .ToListAsync(cancellationToken);
        var items = entities.Select(MapProductListItem).ToList();

        return CreatePagedResult(items, safePage, safePageSize, totalItems);
    }

    public async Task<ProductDetailDto?> GetProductAsync(string slug, CancellationToken cancellationToken)
    {
        var product = await repository.GetProductBySlugAsync(slug, cancellationToken);
        if (product is null)
            return null;

        return new ProductDetailDto(
            product.Id,
            product.Ten,
            product.Slug,
            product.DanhMuc?.Ten ?? "",
            product.DanhMuc?.Slug ?? "",
            product.ThuongHieu?.Ten,
            product.ThuongHieu?.Slug,
            product.MoTaNgan,
            product.MoTaDayDu,
            product.GiaBan,
            product.GiaGoc,
            product.SoLuongTon,
            product.LuotXem,
            product.LuotBan,
            product.DiemDanhGia,
            product.SoLuongDanhGia,
            product.IsHot,
            product.IsSale,
            product.HinhAnhs
                .OrderByDescending(image => image.IsMain)
                .ThenBy(image => image.ThuTu)
                .Select(image => new ProductImageDto(image.Id, image.DuongDan, image.ThuTu, image.IsMain))
                .ToList(),
            product.BienThes
                .Where(variant => variant.IsActive)
                .OrderBy(variant => variant.Id)
                .Select(variant => new ProductVariantDto(
                    variant.Id,
                    variant.TenBienThe,
                    variant.MaHex,
                    variant.HinhAnhId,
                    variant.GiaChenhLech,
                    variant.SoLuongTon))
                .ToList(),
            product.ThongSos
                .OrderBy(specification => specification.ThuTu)
                .Select(specification => new ProductSpecificationDto(
                    specification.Id,
                    specification.Ten,
                    specification.GiaTri,
                    specification.ThuTu))
                .ToList());
    }

    public async Task<CartProductDto?> GetCartProductAsync(long id, CancellationToken cancellationToken)
    {
        var product = await repository.QueryProducts()
            .Include(item => item.BienThes)
            .FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        return product is null ? null : ToCartProduct(product);
    }

    public async Task<IReadOnlyList<CartProductDto>> GetCartProductsAsync(IReadOnlyList<long> ids, CancellationToken cancellationToken)
    {
        var distinct = ids.Distinct().Take(200).ToList();
        var products = await repository.QueryProducts()
            .Where(item => distinct.Contains(item.Id))
            .ToListAsync(cancellationToken);
        return products.Select(ToCartProduct).ToList();
    }

    private static CartProductDto ToCartProduct(SanPham product)
    {
        var mainImage = product.HinhAnhs
            .OrderByDescending(image => image.IsMain)
            .ThenBy(image => image.ThuTu)
            .Select(image => image.DuongDan)
            .FirstOrDefault();

        return new CartProductDto(
            product.Id,
            product.Ten,
            product.Slug,
            product.ThuongHieu?.Ten,
            product.GiaBan,
            product.SoLuongTon,
            mainImage,
            product.BienThes
                .Where(variant => variant.IsActive)
                .OrderBy(variant => variant.Id)
                .Select(variant => new CartVariantDto(variant.TenBienThe, variant.GiaChenhLech, variant.SoLuongTon))
                .ToList());
    }

    public async Task<PagedResult<SecondHandProductDto>> GetSecondHandProductsAsync(
        string? query,
        string? category,
        string? brand,
        decimal? minimumPrice,
        decimal? maximumPrice,
        string? sort,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var products = repository.QuerySecondHandProducts();

        if (!string.IsNullOrWhiteSpace(query))
        {
            var keyword = query.Trim();
            products = products.Where(product =>
                product.Ten.Contains(keyword)
                || (product.MoTaNgan != null && product.MoTaNgan.Contains(keyword))
                || (product.ThuongHieu != null && product.ThuongHieu.Contains(keyword)));
        }

        if (!string.IsNullOrWhiteSpace(category) && category != "all")
            products = products.Where(product => product.DanhMucSlug == category);
        if (!string.IsNullOrWhiteSpace(brand) && brand != "all")
            products = products.Where(product => product.ThuongHieu == brand);
        if (minimumPrice.HasValue)
            products = products.Where(product => product.GiaBan >= minimumPrice.Value);
        if (maximumPrice.HasValue)
            products = products.Where(product => product.GiaBan <= maximumPrice.Value);

        products = (sort ?? "default") switch
        {
            "price-asc" => products.OrderBy(product => product.GiaBan),
            "price-desc" => products.OrderByDescending(product => product.GiaBan),
            "name" => products.OrderBy(product => product.Ten),
            "rating" => products.OrderByDescending(product => product.DiemDanhGia)
                .ThenByDescending(product => product.SoLuongDanhGia),
            _ => products.OrderByDescending(product => product.NgayTao)
        };

        var (safePage, safePageSize) = NormalizePaging(page, pageSize);
        var totalItems = await products.CountAsync(cancellationToken);
        var entities = await products
            .Skip((safePage - 1) * safePageSize)
            .Take(safePageSize)
            .ToListAsync(cancellationToken);
        var items = entities.Select(MapSecondHandProduct).ToList();

        return CreatePagedResult(items, safePage, safePageSize, totalItems);
    }

    public async Task<SecondHandPageDto> GetSecondHandPageAsync(
        string? query,
        string? category,
        string? brand,
        decimal? minimumPrice,
        decimal? maximumPrice,
        string? sort,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var products = await GetSecondHandProductsAsync(
            query,
            category,
            brand,
            minimumPrice,
            maximumPrice,
            sort,
            page,
            pageSize,
            cancellationToken);

        var allProducts = repository.QuerySecondHandProducts();
        var totalAllProducts = await allProducts.CountAsync(cancellationToken);
        var categoryRows = await allProducts
            .GroupBy(product => new { product.DanhMucSlug, product.DanhMucTen })
            .Select(group => new
            {
                Slug = group.Key.DanhMucSlug,
                Name = group.Key.DanhMucTen,
                ProductCount = group.Count()
            })
            .OrderBy(categoryRow => categoryRow.Name)
            .ToListAsync(cancellationToken);
        var featuredEntities = await allProducts
            .OrderByDescending(product => product.NgayTao)
            .Take(10)
            .ToListAsync(cancellationToken);

        return new SecondHandPageDto(
            products,
            totalAllProducts,
            categoryRows.Select(categoryRow => new SecondHandCategoryDto(
                categoryRow.Name,
                categoryRow.Slug,
                SecondHandCategoryIcon(categoryRow.Slug),
                categoryRow.ProductCount)).ToList(),
            featuredEntities.Select(MapSecondHandProduct).ToList());
    }

    public async Task<SecondHandProductDetailDto?> GetSecondHandProductAsync(
        string slug,
        CancellationToken cancellationToken)
    {
        var product = await repository.GetSecondHandProductBySlugAsync(slug, cancellationToken);
        if (product is null)
            return null;

        var images = new[] { product.AnhChinh }
            .Concat((product.AnhPhu ?? "")
                .Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new SecondHandProductDetailDto(
            product.Id,
            product.Ten,
            product.Slug,
            product.DanhMucTen,
            product.DanhMucSlug,
            product.ThuongHieu,
            product.MoTaNgan,
            product.MoTaDayDu,
            product.GiaBan,
            product.GiaGoc,
            product.SoLuongTon,
            product.TinhTrang,
            product.Tag,
            product.DiemDanhGia,
            product.SoLuongDanhGia,
            product.LuotXem,
            images);
    }

    public async Task<IReadOnlyList<CategoryDto>> GetCategoriesAsync(CancellationToken cancellationToken) =>
        await repository.QueryCategories()
            .OrderBy(category => category.ThuTu)
            .ThenBy(category => category.Ten)
            .Select(category => new CategoryDto(
                category.Id,
                category.Ten,
                category.Slug,
                category.Icon,
                category.SanPhams.Count(product => product.IsActive && product.DeletedAt == null)))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<BrandDto>> GetBrandsAsync(CancellationToken cancellationToken) =>
        await repository.QueryBrands()
            .OrderBy(brand => brand.Ten)
            .Select(brand => new BrandDto(
                brand.Id,
                brand.Ten,
                brand.Slug,
                brand.Logo,
                brand.SanPhams.Count(product => product.IsActive && product.DeletedAt == null)))
            .ToListAsync(cancellationToken);

    // Giá thấp nhất mua được, viết dạng biểu thức để chạy trong SQL (cùng quy tắc Shared/VariantPriceRules.Range):
    // từ 2 màu thì là phụ thu nhỏ nhất; 0–1 màu thì giá gốc, trừ khi màu duy nhất có phụ thu âm.
    private static readonly System.Linq.Expressions.Expression<Func<SanPham, decimal>> LowestPrice = product =>
        product.GiaBan + (product.BienThes.Count(variant => variant.IsActive) >= 2
            ? product.BienThes.Where(variant => variant.IsActive).Min(variant => (decimal?)variant.GiaChenhLech) ?? 0m
            : product.BienThes.Where(variant => variant.IsActive && variant.GiaChenhLech < 0).Min(variant => (decimal?)variant.GiaChenhLech) ?? 0m);

    private static ProductListItemDto MapProductListItem(SanPham product)
    {
        var (lowestPrice, highestPrice) = YukiGamingStore.Shared.VariantPriceRules.Range(
            product.GiaBan,
            product.BienThes.Where(variant => variant.IsActive).Select(variant => variant.GiaChenhLech));
        var mainImage = product.HinhAnhs
            .OrderByDescending(image => image.IsMain)
            .ThenBy(image => image.ThuTu)
            .Select(image => image.DuongDan)
            .FirstOrDefault();

        return new ProductListItemDto(
            product.Id,
            product.Ten,
            product.Slug,
            product.DanhMuc?.Ten ?? "",
            product.DanhMuc?.Slug ?? "",
            product.ThuongHieu?.Ten,
            product.ThuongHieu?.Slug,
            product.MoTaNgan,
            product.GiaBan,
            product.GiaGoc,
            product.SoLuongTon,
            product.DiemDanhGia,
            product.SoLuongDanhGia,
            product.IsHot,
            product.IsSale,
            mainImage,
            lowestPrice,
            highestPrice);
    }

    private static SecondHandProductDto MapSecondHandProduct(SanPham2nd product) => new(
        product.Id,
        product.Ten,
        product.Slug,
        product.DanhMucTen,
        product.DanhMucSlug,
        product.ThuongHieu,
        product.MoTaNgan,
        product.GiaBan,
        product.GiaGoc,
        product.SoLuongTon,
        product.TinhTrang,
        product.Tag,
        product.AnhChinh,
        product.DiemDanhGia,
        product.SoLuongDanhGia);

    private static string SecondHandCategoryIcon(string categorySlug) => categorySlug switch
    {
        "keyboard2nd" => "fa-keyboard",
        "mice2nd" => "fa-computer-mouse",
        "mousepad2nd" => "fa-grip",
        _ => "fa-plug"
    };

    private static (int Page, int PageSize) NormalizePaging(int page, int pageSize) =>
        (Math.Max(page, 1), Math.Clamp(pageSize, 1, 50));

    private static PagedResult<T> CreatePagedResult<T>(
        IReadOnlyList<T> items,
        int page,
        int pageSize,
        int totalItems) =>
        new(items, page, pageSize, totalItems, (int)Math.Ceiling(totalItems / (double)pageSize));
}
