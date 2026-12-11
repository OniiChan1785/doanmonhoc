using Microsoft.EntityFrameworkCore;
using YukiGamingStore.CatalogService.Data;
using YukiGamingStore.CatalogService.Models;
using YukiGamingStore.Shared;

namespace YukiGamingStore.CatalogService.Services;

// Dữ liệu cho các trang phía khách của WebMvc (trang chủ, sitemap, giới thiệu, giỏ hàng, yêu thích, đánh giá).
// Database per Service: WebMvc không còn đọc/ghi thẳng bảng sản phẩm mà gọi các API này.
public sealed class StorefrontCatalogService(CatalogDbContext db)
{
    private IQueryable<SanPham> Active() => db.SanPhams.AsNoTracking().Where(item => item.IsActive && item.DeletedAt == null);

    // Trang chủ: giữ đúng cách chọn cũ của WebMvc (HomeController).
    public async Task<StorefrontHomeDto> HomeAsync(CancellationToken cancellationToken)
    {
        var withImages = Active().Include(item => item.HinhAnhs).Include(item => item.ThuongHieu).Include(item => item.DanhMuc);
        return new StorefrontHomeDto(
            await withImages.Where(item => item.IsSale).OrderByDescending(item => item.LuotBan).Take(8).ToListAsync(cancellationToken),
            await withImages.OrderByDescending(item => item.LuotBan).ThenByDescending(item => item.LuotXem).Take(12).ToListAsync(cancellationToken),
            await withImages.OrderByDescending(item => item.LuotBan).Take(3).ToListAsync(cancellationToken),
            await db.DanhMucs.AsNoTracking().Where(item => item.IsActive).OrderBy(item => item.ThuTu).ToListAsync(cancellationToken));
    }

    public async Task<StorefrontSitemapDto> SitemapAsync(CancellationToken cancellationToken) => new(
        await Active().Select(item => new SitemapEntryDto(item.Slug, item.NgayCapNhat)).ToListAsync(cancellationToken),
        await db.SanPham2nds.AsNoTracking().Where(item => item.IsActive)
            .Select(item => new SitemapEntryDto(item.Slug, item.NgayCapNhat)).ToListAsync(cancellationToken));

    public async Task<StorefrontStatsDto> StatsAsync(CancellationToken cancellationToken) => new(
        await Active().CountAsync(cancellationToken),
        await db.SanPham2nds.CountAsync(item => item.IsActive, cancellationToken),
        await db.DanhMucs.CountAsync(item => item.IsActive, cancellationToken),
        await db.ThuongHieus.CountAsync(item => item.IsActive, cancellationToken));

    // Sản phẩm theo danh sách id, kèm ảnh, màu, thương hiệu, danh mục. Trả cả sản phẩm đã ẩn/xóa (danh sách yêu thích,
    // đánh giá cũ vẫn cần tên/ảnh); bên gọi tự lọc IsActive/DeletedAt khi cần (giỏ hàng).
    public Task<List<SanPham>> ProductsByIdsAsync(IReadOnlyCollection<long> ids, CancellationToken cancellationToken)
    {
        var wanted = ids.Distinct().Take(500).ToList();
        return db.SanPhams.AsNoTracking()
            .Include(item => item.HinhAnhs).Include(item => item.BienThes)
            .Include(item => item.ThuongHieu).Include(item => item.DanhMuc)
            .Where(item => wanted.Contains(item.Id))
            .ToListAsync(cancellationToken);
    }

    // Tăng lượt xem bằng 1 câu UPDATE (không đọc rồi ghi, nhiều người xem cùng lúc không mất lượt).
    public async Task<int?> AddViewAsync(long id, CancellationToken cancellationToken)
    {
        var updated = await db.SanPhams.Where(item => item.Id == id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.LuotXem, item => item.LuotXem + 1), cancellationToken);
        return updated == 0 ? null : await db.SanPhams.Where(item => item.Id == id).Select(item => item.LuotXem).FirstAsync(cancellationToken);
    }

    // Hàng 2ND: chỉ tăng lượt xem, không đổi ngày cập nhật.
    public async Task<int?> AddSecondHandViewAsync(long id, CancellationToken cancellationToken)
    {
        var updated = await db.SanPham2nds.Where(item => item.Id == id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.LuotXem, item => item.LuotXem + 1), cancellationToken);
        return updated == 0 ? null : await db.SanPham2nds.Where(item => item.Id == id).Select(item => item.LuotXem).FirstAsync(cancellationToken);
    }

    // Cộng một đánh giá vào điểm tổng của sản phẩm (Shared/ReviewStats.cs). OldStars có giá trị: khách sửa số sao.
    // Ghi có điều kiện "điểm và số lượt chưa đổi kể từ lúc đọc"; 2 đánh giá cùng lúc thì lần sau đọc lại và tính lại.
    public async Task<bool> ApplyReviewAsync(long id, ReviewRatingRequest request, CancellationToken cancellationToken)
    {
        if (request.NewStars is < 1 or > 5 || request.OldStars is < 1 or > 5) return false;
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var current = await db.SanPhams.AsNoTracking().Where(item => item.Id == id)
                .Select(item => new { item.DiemDanhGia, item.SoLuongDanhGia }).FirstOrDefaultAsync(cancellationToken);
            if (current == null) return false;
            var (average, count) = request.OldStars is { } oldStars
                ? ReviewStats.Replace(current.DiemDanhGia, current.SoLuongDanhGia, oldStars, request.NewStars)
                : ReviewStats.Add(current.DiemDanhGia, current.SoLuongDanhGia, request.NewStars);
            var updated = await db.SanPhams
                .Where(item => item.Id == id && item.DiemDanhGia == current.DiemDanhGia && item.SoLuongDanhGia == current.SoLuongDanhGia)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(item => item.DiemDanhGia, average)
                    .SetProperty(item => item.SoLuongDanhGia, count), cancellationToken);
            if (updated == 1) return true;
        }
        return false;
    }
}

public sealed record StorefrontHomeDto(List<SanPham> SaleProducts, List<SanPham> FeaturedProducts, List<SanPham> TopSellers, List<DanhMuc> Categories);
public sealed record SitemapEntryDto(string Slug, DateTime? Modified);
public sealed record StorefrontSitemapDto(List<SitemapEntryDto> Products, List<SitemapEntryDto> SecondHand);
public sealed record StorefrontStatsDto(int Products, int SecondHand, int Categories, int Brands);
public sealed record ReviewRatingRequest(int NewStars, int? OldStars);
