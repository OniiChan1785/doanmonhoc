using Microsoft.EntityFrameworkCore;
using YukiGamingStore.CatalogService.Data;
using YukiGamingStore.CatalogService.Models;
using YukiGamingStore.Shared;

namespace YukiGamingStore.CatalogService.Services;

// Nghiệp vụ quản trị dữ liệu sản phẩm (trang admin của WebMvc gọi qua api/catalog/admin/...).
// Trước đây WebMvc ghi thẳng các bảng này; nay chỉ CatalogService đọc/ghi database của nó.
// WebMvc vẫn kiểm tra dữ liệu nhập trên form (độ dài, giá...), ở đây kiểm tra những gì cần dữ liệu:
// danh mục/thương hiệu có tồn tại, slug không trùng, đồng bộ màu và tồn kho.
public sealed class AdminCatalogService(CatalogDbContext db)
{
    // ===== Sản phẩm =====

    public async Task<List<SanPham>> ListProductsAsync(string? query, int? take, int? lowStock, CancellationToken cancellationToken)
    {
        var products = db.SanPhams.AsNoTracking()
            .Include(item => item.DanhMuc).Include(item => item.ThuongHieu)
            .Include(item => item.HinhAnhs).Include(item => item.BienThes)
            .Where(item => item.DeletedAt == null);
        if (!string.IsNullOrWhiteSpace(query))
        {
            var text = query.Trim();
            products = products.Where(item => item.Ten.Contains(text) || item.Slug.Contains(text));
        }
        if (lowStock is { } threshold)
            products = products.Where(item => item.IsActive && item.SoLuongTon <= threshold).OrderBy(item => item.SoLuongTon);
        else
            products = products.OrderByDescending(item => item.NgayTao);
        if (take is > 0)
            products = products.Take(take.Value);
        return await products.AsSplitQuery().ToListAsync(cancellationToken);
    }

    public async Task<object> ProductStatsAsync(int lowStock, CancellationToken cancellationToken) => new
    {
        productCount = await db.SanPhams.CountAsync(item => item.DeletedAt == null, cancellationToken),
        lowStock = await db.SanPhams.CountAsync(item => item.DeletedAt == null && item.IsActive && item.SoLuongTon <= lowStock, cancellationToken)
    };

    public Task<SanPham?> GetProductAsync(long id, CancellationToken cancellationToken) =>
        db.SanPhams.AsNoTracking()
            .Include(item => item.DanhMuc).Include(item => item.ThuongHieu)
            .Include(item => item.HinhAnhs).Include(item => item.BienThes).Include(item => item.ThongSos)
            .AsSplitQuery()
            .FirstOrDefaultAsync(item => item.Id == id && item.DeletedAt == null, cancellationToken);

    // Kể cả sản phẩm đã xóa (phiếu nhập cũ vẫn hiện tên/tồn của sản phẩm đó).
    public Task<List<SanPham>> ProductsByIdsAsync(IReadOnlyCollection<long> ids, CancellationToken cancellationToken)
    {
        var wanted = ids.Distinct().Take(500).ToList();
        return db.SanPhams.AsNoTracking().Where(item => wanted.Contains(item.Id)).ToListAsync(cancellationToken);
    }

    public async Task<AdminSaveResult> SaveProductAsync(long? id, AdminProductSaveRequest request, CancellationToken cancellationToken)
    {
        var input = request.Product;
        if (!await db.DanhMucs.AnyAsync(item => item.Id == input.DanhMucId, cancellationToken))
            return AdminSaveResult.Fail("Vui lòng chọn danh mục.");
        if (input.ThuongHieuId is { } brandId && !await db.ThuongHieus.AnyAsync(item => item.Id == brandId, cancellationToken))
            return AdminSaveResult.Fail("Thương hiệu không hợp lệ.");
        var colorNames = request.Variants.Where(variant => !string.IsNullOrWhiteSpace(variant.TenBienThe))
            .Select(variant => variant.TenBienThe!.Trim()).ToList();
        if (colorNames.Any(name => name.Length > 100))
            return AdminSaveResult.Fail("Tên màu tối đa 100 ký tự.");
        if (colorNames.Distinct(StringComparer.OrdinalIgnoreCase).Count() != colorNames.Count)
            return AdminSaveResult.Fail("Mỗi màu của sản phẩm cần một tên riêng.");

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        SanPham? item;
        var now = DateTime.Now;
        if (id is null)
        {
            item = new SanPham { NgayTao = now };
            db.SanPhams.Add(item);
        }
        else
        {
            // Form gửi lại tồn kho lúc mở trang. Khách đặt hàng trong lúc admin đang sửa thì số đó đã cũ, ghi đè sẽ làm
            // hàng vừa bán "sống lại". UPDATE có điều kiện vừa so tồn vừa khóa dòng sản phẩm tới hết transaction.
            if (request.ExpectedStock is { } expected && await db.SanPhams
                    .Where(product => product.Id == id && product.DeletedAt == null && product.SoLuongTon == expected)
                    .ExecuteUpdateAsync(setters => setters.SetProperty(product => product.NgayCapNhat, now), cancellationToken) == 0)
            {
                var current = await db.SanPhams.AsNoTracking().Where(product => product.Id == id && product.DeletedAt == null)
                    .Select(product => (int?)product.SoLuongTon).FirstOrDefaultAsync(cancellationToken);
                return current is null
                    ? AdminSaveResult.Fail("Không tìm thấy sản phẩm.", notFound: true)
                    : AdminSaveResult.Fail($"Chưa lưu: tồn kho vừa đổi từ {expected} thành {current} trong lúc bạn đang sửa. "
                        + "Trang đã tải lại số mới, vui lòng sửa và lưu lại.");
            }
            item = await db.SanPhams.Include(product => product.HinhAnhs).Include(product => product.BienThes)
                .FirstOrDefaultAsync(product => product.Id == id && product.DeletedAt == null, cancellationToken);
            if (item is null)
                return AdminSaveResult.Fail("Không tìm thấy sản phẩm.", notFound: true);
        }

        item.DanhMucId = input.DanhMucId;
        item.ThuongHieuId = input.ThuongHieuId;
        item.Ten = input.Ten;
        item.Slug = await UniqueSlugAsync(input.Slug,
            slug => db.SanPhams.AnyAsync(product => product.Slug == slug && product.Id != (id ?? 0), cancellationToken));
        item.MoTaNgan = input.MoTaNgan;
        item.MoTaDayDu = input.MoTaDayDu;
        item.GiaBan = input.GiaBan;
        item.GiaGoc = input.GiaGoc;
        item.SoLuongTon = input.SoLuongTon;
        item.DiemDanhGia = input.DiemDanhGia;
        item.SoLuongDanhGia = input.SoLuongDanhGia;
        item.IsHot = input.IsHot;
        item.IsSale = input.IsSale;
        item.Tag = input.Tag;
        item.IsActive = input.IsActive;
        item.NgayCapNhat = now;
        var slug = item.Slug;
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Sản phẩm khác vừa lưu cùng slug sau bước UniqueSlugAsync: chỉ mục duy nhất (db/31) chặn lại.
            await transaction.RollbackAsync(cancellationToken);
            db.ChangeTracker.Clear();
            if (await db.SanPhams.AnyAsync(product => product.Slug == slug && product.Id != (id ?? 0), cancellationToken))
                return AdminSaveResult.Fail($"Đường dẫn \"{slug}\" vừa được sản phẩm khác dùng, vui lòng bấm Lưu lại.");
            throw;
        }

        // Cùng thứ tự với code cũ của WebMvc: xóa ảnh -> ảnh chính theo đường dẫn -> ảnh mới tải lên -> chọn ảnh chính -> màu.
        var removed = new List<string>();
        foreach (var image in item.HinhAnhs.Where(image => request.RemoveImageIds.Contains(image.Id)).ToList())
        {
            removed.Add(image.DuongDan);
            db.HinhAnhSanPhams.Remove(image);
        }
        await db.SaveChangesAsync(cancellationToken);
        await UpsertMainImageAsync(item.Id, request.MainImagePath, cancellationToken);
        await AddImagesAsync(item.Id, request.NewImages, cancellationToken);
        await SetMainImageAsync(item.Id, request.MainImageId, cancellationToken);
        try
        {
            await SaveVariantsAsync(item, request.Variants, cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Hai admin cùng thêm một màu cho sản phẩm này: chỉ mục duy nhất (db/31) chỉ nhận một bên.
            var productId = item.Id;
            await transaction.RollbackAsync(cancellationToken);
            db.ChangeTracker.Clear();
            var saved = await db.BienTheSanPhams.AsNoTracking().Where(variant => variant.SanPhamId == productId)
                .ToListAsync(cancellationToken);
            var submittedIds = request.Variants.Select(variant => variant.Id).ToHashSet();
            if (saved.Any(variant => !submittedIds.Contains(variant.Id) && colorNames.Contains(variant.TenBienThe, StringComparer.OrdinalIgnoreCase)))
                return AdminSaveResult.Fail("Màu của sản phẩm vừa được người khác thay đổi. Vui lòng tải lại trang rồi lưu lại.");
            throw;
        }

        await transaction.CommitAsync(cancellationToken);
        return new AdminSaveResult(true, null, item.Id, removed);
    }

    public async Task<bool> DeleteProductAsync(long id, CancellationToken cancellationToken)
    {
        var now = DateTime.Now;
        return await db.SanPhams.Where(item => item.Id == id)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(item => item.DeletedAt, now)
                .SetProperty(item => item.IsActive, false)
                .SetProperty(item => item.NgayCapNhat, now), cancellationToken) > 0;
    }

    public async Task<bool> ToggleProductAsync(long id, CancellationToken cancellationToken) =>
        await db.SanPhams.Where(item => item.Id == id && item.DeletedAt == null)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(item => item.IsActive, item => !item.IsActive)
                .SetProperty(item => item.NgayCapNhat, DateTime.Now), cancellationToken) > 0;

    private async Task UpsertMainImageAsync(long productId, string? imagePath, CancellationToken cancellationToken)
    {
        imagePath = imagePath?.Trim().TrimStart('/');
        if (string.IsNullOrWhiteSpace(imagePath)) return;
        var image = await db.HinhAnhSanPhams.OrderByDescending(item => item.IsMain).ThenBy(item => item.ThuTu)
            .FirstOrDefaultAsync(item => item.SanPhamId == productId, cancellationToken);
        if (image is null)
            db.HinhAnhSanPhams.Add(new HinhAnhSanPham { SanPhamId = productId, DuongDan = imagePath, IsMain = true, ThuTu = 1 });
        else
        {
            image.DuongDan = imagePath;
            image.IsMain = true;
        }
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task AddImagesAsync(long productId, List<string> paths, CancellationToken cancellationToken)
    {
        if (paths.Count == 0) return;
        var hasMain = await db.HinhAnhSanPhams.AnyAsync(item => item.SanPhamId == productId && item.IsMain, cancellationToken);
        var nextOrder = await db.HinhAnhSanPhams.Where(item => item.SanPhamId == productId)
            .Select(item => (int?)item.ThuTu).MaxAsync(cancellationToken) ?? 0;
        foreach (var path in paths.Where(path => !string.IsNullOrWhiteSpace(path)))
        {
            db.HinhAnhSanPhams.Add(new HinhAnhSanPham { SanPhamId = productId, DuongDan = path.Trim(), IsMain = !hasMain, ThuTu = ++nextOrder });
            hasMain = true;
        }
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task SetMainImageAsync(long productId, long? mainImageId, CancellationToken cancellationToken)
    {
        if (mainImageId is null) return;
        var images = await db.HinhAnhSanPhams.Where(item => item.SanPhamId == productId).ToListAsync(cancellationToken);
        if (!images.Any(item => item.Id == mainImageId.Value)) return;
        foreach (var image in images) image.IsMain = image.Id == mainImageId.Value;
        await db.SaveChangesAsync(cancellationToken);
    }

    // Tồn theo màu (Shared/ColorStockRules.cs): từ 2 màu đang bán thì tồn của sản phẩm = tổng tồn các màu đang bán;
    // 0-1 màu thì màu (nếu có) lấy đúng tồn của sản phẩm.
    private async Task SaveVariantsAsync(SanPham product, List<AdminVariantInput> variants, CancellationToken cancellationToken)
    {
        var existing = await db.BienTheSanPhams.Where(item => item.SanPhamId == product.Id).ToListAsync(cancellationToken);
        var submitted = variants.Where(item => !string.IsNullOrWhiteSpace(item.TenBienThe)).ToList();
        var submittedIds = submitted.Where(item => item.Id.HasValue).Select(item => item.Id!.Value).ToHashSet();
        foreach (var variant in existing.Where(item => !submittedIds.Contains(item.Id)).ToList())
            db.BienTheSanPhams.Remove(variant);
        // Đổi tên màu này thành tên màu kia đang mang (vd. đổi chỗ Đen và Trắng): đặt tên tạm và xóa màu bỏ trước,
        // không thì vướng chỉ mục duy nhất theo tên giữa chừng. Tất cả vẫn trong 1 transaction.
        foreach (var variant in existing.Where(item => submittedIds.Contains(item.Id)))
        {
            var newName = submitted.First(input => input.Id == variant.Id).TenBienThe!.Trim();
            if (existing.Any(other => other.Id != variant.Id && ColorStockRules.SameColor(other.TenBienThe, newName)))
                variant.TenBienThe = $"~{variant.Id}";
        }
        await db.SaveChangesAsync(cancellationToken);

        // Chỉ nhận ảnh đang thuộc đúng sản phẩm này (ảnh vừa xóa trong form này thì bỏ liên kết).
        var imageIds = await db.HinhAnhSanPhams.Where(image => image.SanPhamId == product.Id).Select(image => image.Id).ToListAsync(cancellationToken);
        foreach (var input in submitted)
        {
            var item = input.Id.HasValue ? existing.FirstOrDefault(variant => variant.Id == input.Id.Value) : null;
            if (item is null)
            {
                item = new BienTheSanPham { SanPhamId = product.Id };
                db.BienTheSanPhams.Add(item);
            }
            item.TenBienThe = input.TenBienThe!.Trim();
            item.MaHex = string.IsNullOrWhiteSpace(input.MaHex) ? "#1a1a1a" : input.MaHex;
            item.HinhAnhId = input.HinhAnhId is { } imageId && imageIds.Contains(imageId) ? imageId : null;
            item.GiaChenhLech = input.GiaChenhLech;
            item.SoLuongTon = Math.Max(input.SoLuongTon, 0);
            item.IsActive = input.IsActive;
        }

        var active = db.ChangeTracker.Entries<BienTheSanPham>()
            .Where(entry => entry.Entity.SanPhamId == product.Id && entry.State != EntityState.Deleted && entry.Entity.IsActive)
            .Select(entry => entry.Entity).ToList();
        if (ColorStockRules.IsTracked(active.Count))
            product.SoLuongTon = active.Sum(variant => variant.SoLuongTon);
        else
            foreach (var variant in active) variant.SoLuongTon = product.SoLuongTon;
        await db.SaveChangesAsync(cancellationToken);
    }

    // ===== Danh mục, thương hiệu =====

    public Task<List<DanhMuc>> ListCategoriesAsync(bool activeOnly, CancellationToken cancellationToken) =>
        db.DanhMucs.AsNoTracking().Where(item => !activeOnly || item.IsActive)
            .OrderBy(item => item.ThuTu).ThenBy(item => item.Ten).ToListAsync(cancellationToken);

    // Số sản phẩm của từng danh mục (kể cả sản phẩm đã ẩn/xóa, như trang Danh mục trước đây).
    public Task<Dictionary<long, int>> CategoryProductCountsAsync(CancellationToken cancellationToken) =>
        db.SanPhams.AsNoTracking().GroupBy(item => item.DanhMucId)
            .Select(group => new { group.Key, Count = group.Count() })
            .ToDictionaryAsync(group => group.Key, group => group.Count, cancellationToken);

    public Task<DanhMuc?> GetCategoryAsync(long id, CancellationToken cancellationToken) =>
        db.DanhMucs.AsNoTracking().FirstOrDefaultAsync(item => item.Id == id, cancellationToken);

    public async Task<AdminSaveResult> SaveCategoryAsync(long? id, AdminCategorySaveRequest request, CancellationToken cancellationToken)
    {
        var slug = request.Slug.Trim();
        if (await db.DanhMucs.AnyAsync(item => item.Slug == slug && item.Id != (id ?? 0), cancellationToken))
            return AdminSaveResult.Fail($"Slug \"{slug}\" đã được danh mục khác sử dụng.");
        DanhMuc? item;
        if (id is null)
        {
            item = new DanhMuc { MoTa = request.MoTa, IsActive = true, NgayTao = DateTime.Now };
            db.DanhMucs.Add(item);
        }
        else
        {
            item = await db.DanhMucs.FirstOrDefaultAsync(category => category.Id == id, cancellationToken);
            if (item is null) return AdminSaveResult.Fail("Không tìm thấy danh mục.", notFound: true);
        }
        item.Ten = request.Ten.Trim();
        item.Slug = slug;
        item.ThuTu = request.ThuTu;
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            if (await db.DanhMucs.AnyAsync(category => category.Slug == slug && category.Id != (id ?? 0), cancellationToken))
                return AdminSaveResult.Fail($"Slug \"{slug}\" đã được danh mục khác sử dụng.");
            throw;
        }
        return new AdminSaveResult(true, null, item.Id, new List<string>());
    }

    public async Task<bool> ToggleCategoryAsync(long id, CancellationToken cancellationToken) =>
        await db.DanhMucs.Where(item => item.Id == id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.IsActive, item => !item.IsActive), cancellationToken) > 0;

    public Task<List<ThuongHieu>> ListBrandsAsync(bool activeOnly, CancellationToken cancellationToken) =>
        db.ThuongHieus.AsNoTracking().Where(item => !activeOnly || item.IsActive)
            .OrderBy(item => item.Ten).ToListAsync(cancellationToken);

    // ===== Sản phẩm 2ND =====

    public Task<List<SanPham2nd>> ListSecondHandAsync(string? query, CancellationToken cancellationToken)
    {
        var items = db.SanPham2nds.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query))
        {
            var text = query.Trim();
            items = items.Where(item => item.Ten.Contains(text) || item.Slug.Contains(text));
        }
        return items.OrderByDescending(item => item.NgayTao).ToListAsync(cancellationToken);
    }

    public Task<SanPham2nd?> GetSecondHandAsync(long id, CancellationToken cancellationToken) =>
        db.SanPham2nds.AsNoTracking().FirstOrDefaultAsync(item => item.Id == id, cancellationToken);

    public async Task<AdminSaveResult> SaveSecondHandAsync(long? id, SanPham2nd input, CancellationToken cancellationToken)
    {
        SanPham2nd? item;
        var now = DateTime.Now;
        if (id is null)
        {
            item = new SanPham2nd { NgayTao = now };
            db.SanPham2nds.Add(item);
        }
        else
        {
            item = await db.SanPham2nds.FirstOrDefaultAsync(product => product.Id == id, cancellationToken);
            if (item is null) return AdminSaveResult.Fail("Không tìm thấy sản phẩm 2ND.", notFound: true);
        }
        item.Ten = input.Ten;
        item.Slug = await UniqueSlugAsync(input.Slug,
            slug => db.SanPham2nds.AnyAsync(product => product.Slug == slug && product.Id != (id ?? 0), cancellationToken));
        item.DanhMucSlug = input.DanhMucSlug;
        item.DanhMucTen = input.DanhMucTen;
        item.ThuongHieu = input.ThuongHieu;
        item.MoTaNgan = input.MoTaNgan;
        item.MoTaDayDu = input.MoTaDayDu;
        item.GiaBan = input.GiaBan;
        item.GiaGoc = input.GiaGoc;
        item.SoLuongTon = input.SoLuongTon;
        item.TinhTrang = input.TinhTrang;
        item.KichThuoc = input.KichThuoc;
        item.MauSac = input.MauSac;
        item.Tag = input.Tag;
        item.AnhChinh = input.AnhChinh;
        item.AnhPhu = input.AnhPhu;
        item.IsActive = input.IsActive;
        item.NgayCapNhat = now;
        var slug = item.Slug;
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Sản phẩm khác vừa lưu cùng slug sau bước UniqueSlugAsync: chỉ mục duy nhất chặn lại.
            db.ChangeTracker.Clear();
            if (await db.SanPham2nds.AnyAsync(product => product.Slug == slug && product.Id != (id ?? 0), cancellationToken))
                return AdminSaveResult.Fail($"Đường dẫn \"{slug}\" vừa được sản phẩm khác dùng, vui lòng bấm Lưu lại.");
            throw;
        }
        return new AdminSaveResult(true, null, item.Id, new List<string>());
    }

    public async Task<bool> ToggleSecondHandAsync(long id, CancellationToken cancellationToken) =>
        await db.SanPham2nds.Where(item => item.Id == id)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(item => item.IsActive, item => !item.IsActive)
                .SetProperty(item => item.NgayCapNhat, DateTime.Now), cancellationToken) > 0;

    // Slug đã được WebMvc chuẩn hóa (a-z, 0-9, "-"); trùng thì thêm -2, -3...
    private static async Task<string> UniqueSlugAsync(string? baseSlug, Func<string, Task<bool>> isTaken)
    {
        baseSlug = string.IsNullOrWhiteSpace(baseSlug) ? "san-pham" : baseSlug.Trim();
        if (baseSlug.Length > 240) baseSlug = baseSlug[..240].TrimEnd('-'); // cột slug tối đa 255 ký tự, chừa chỗ cho -2, -3...
        var slug = baseSlug;
        for (var n = 2; await isTaken(slug); n++) slug = $"{baseSlug}-{n}";
        return slug;
    }
}

public sealed class AdminProductSaveRequest
{
    public SanPham Product { get; set; } = new();
    public List<AdminVariantInput> Variants { get; set; } = new();
    public string? MainImagePath { get; set; }
    public List<string> NewImages { get; set; } = new();
    public List<long> RemoveImageIds { get; set; } = new();
    public long? MainImageId { get; set; }
    // Tồn kho lúc admin mở form sửa; null = không kiểm tra (thêm mới).
    public int? ExpectedStock { get; set; }
}

public sealed class AdminVariantInput
{
    public long? Id { get; set; }
    public string? TenBienThe { get; set; }
    public string? MaHex { get; set; }
    public long? HinhAnhId { get; set; }
    public decimal GiaChenhLech { get; set; }
    public int SoLuongTon { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed record AdminCategorySaveRequest(string Ten, string Slug, string? MoTa, int ThuTu);

// RemovedImages: đường dẫn ảnh đã bỏ khỏi sản phẩm, WebMvc xóa file tương ứng (ảnh nằm trong wwwroot của WebMvc).
public sealed record AdminSaveResult(bool Success, string? Message, long Id, List<string> RemovedImages, bool NotFound = false)
{
    public static AdminSaveResult Fail(string message, bool notFound = false) => new(false, message, 0, new List<string>(), notFound);
}
