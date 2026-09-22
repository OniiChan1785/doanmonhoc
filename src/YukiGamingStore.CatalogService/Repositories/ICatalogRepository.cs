using YukiGamingStore.CatalogService.Models;

namespace YukiGamingStore.CatalogService.Repositories;

public interface ICatalogRepository
{
    IQueryable<SanPham> QueryProducts();
    IQueryable<SanPham2nd> QuerySecondHandProducts();
    IQueryable<DanhMuc> QueryCategories();
    IQueryable<ThuongHieu> QueryBrands();
    Task<SanPham?> GetProductBySlugAsync(string slug, CancellationToken cancellationToken);
    Task<SanPham2nd?> GetSecondHandProductBySlugAsync(string slug, CancellationToken cancellationToken);
}
