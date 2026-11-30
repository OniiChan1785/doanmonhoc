using Microsoft.EntityFrameworkCore;
using YukiGamingStore.CatalogService.Data;
using YukiGamingStore.CatalogService.Models;

namespace YukiGamingStore.CatalogService.Repositories;

public sealed class CatalogRepository(CatalogDbContext db) : ICatalogRepository
{
    public IQueryable<SanPham> QueryProducts() => db.SanPhams
        .AsNoTracking()
        .Include(product => product.DanhMuc)
        .Include(product => product.ThuongHieu)
        .Include(product => product.HinhAnhs)
        .Include(product => product.BienThes) // để tính khoảng giá theo màu cho thẻ sản phẩm
        .Where(product => product.IsActive && product.DeletedAt == null);

    public IQueryable<SanPham2nd> QuerySecondHandProducts() => db.SanPham2nds
        .AsNoTracking()
        .Where(product => product.IsActive);

    public IQueryable<DanhMuc> QueryCategories() => db.DanhMucs.AsNoTracking()
        .Where(category => category.IsActive);

    public IQueryable<ThuongHieu> QueryBrands() => db.ThuongHieus.AsNoTracking()
        .Where(brand => brand.IsActive);

    public Task<SanPham?> GetProductBySlugAsync(string slug, CancellationToken cancellationToken) =>
        db.SanPhams
            .AsNoTracking()
            .Include(product => product.DanhMuc)
            .Include(product => product.ThuongHieu)
            .Include(product => product.HinhAnhs)
            .Include(product => product.BienThes)
            .Include(product => product.ThongSos)
            .AsSplitQuery()
            .FirstOrDefaultAsync(
                product => product.Slug == slug && product.IsActive && product.DeletedAt == null,
                cancellationToken);

    public Task<SanPham2nd?> GetSecondHandProductBySlugAsync(string slug, CancellationToken cancellationToken) =>
        db.SanPham2nds
            .AsNoTracking()
            .FirstOrDefaultAsync(product => product.Slug == slug && product.IsActive, cancellationToken);
}
