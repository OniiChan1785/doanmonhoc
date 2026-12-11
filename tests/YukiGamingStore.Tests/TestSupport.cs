using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.Integrations.Cart;
using YukiGamingStore.Integrations.Storefront;
using YukiGamingStore.Models;

namespace YukiGamingStore.Tests;

// Session giả lập trong bộ nhớ, thay cho session thật của ASP.NET Core (giỏ hàng của WebMvc lưu ở đây).
public sealed class TestSession : ISession
{
    private readonly Dictionary<string, byte[]> _store = new();

    public bool IsAvailable => true;
    public string Id { get; } = Guid.NewGuid().ToString();
    public IEnumerable<string> Keys => _store.Keys;

    public void Clear() => _store.Clear();
    public Task CommitAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task LoadAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public void Remove(string key) => _store.Remove(key);
    public void Set(string key, byte[] value) => _store[key] = value;
    public bool TryGetValue(string key, [NotNullWhen(true)] out byte[]? value) => _store.TryGetValue(key, out value);
}

// CartService "không phản hồi": mọi lời gọi ném HttpRequestException giống khi Gateway/CartService bị tắt,
// để WebMvc đi vào nhánh dự phòng (bản sao trong session, giá/tồn kho hỏi CatalogService: CartSync.RefreshFromCatalogAsync).
public sealed class UnavailableCartApiClient : ICartApiClient
{
    private static Task<CartApiResult> Fail() => throw new HttpRequestException("CartService unavailable (test)");

    public Task<CartApiResult> GetAsync(string cartKey, CancellationToken cancellationToken) => Fail();
    public Task<CartApiResult> AddItemAsync(string cartKey, long productId, int quantity, string? color,
        CancellationToken cancellationToken) => Fail();
    public Task<CartApiResult> UpdateItemAsync(string cartKey, int itemId, int quantity, CancellationToken cancellationToken) => Fail();
    public Task<CartApiResult> RemoveItemAsync(string cartKey, int itemId, CancellationToken cancellationToken) => Fail();
    public Task<CartApiResult> ApplyCouponAsync(string cartKey, string? code, CancellationToken cancellationToken) => Fail();
    public Task<CartApiResult> RefreshAsync(string cartKey, CancellationToken cancellationToken) => Fail();
    public Task<CartApiResult> ReplaceAsync(string cartKey, IReadOnlyList<CartItem> items, string? couponCode,
        decimal couponDiscount, bool merge, CancellationToken cancellationToken) => Fail();
    public Task<CartApiResult> ClearAsync(string cartKey, CancellationToken cancellationToken) => Fail();
    public Task<CartApiResult> MergeAsync(string cartKey, string fromKey, CancellationToken cancellationToken) => Fail();
}

// Database SQLite tạm cho test, tạo từ chính YukiDbContext của WebMvc, cộng thêm bảng sản phẩm/đơn hàng để giả lập
// database của CatalogService/OrderService (TestYukiDbContext). KHÔNG kết nối SQL Server thật.
public sealed class TestDatabase : IDisposable
{
    private readonly SqliteConnection? _keepAlive;
    private readonly string? _filePath;
    private readonly string _connectionString;

    private TestDatabase(string connectionString, SqliteConnection? keepAlive, string? filePath)
    {
        _connectionString = connectionString;
        _keepAlive = keepAlive;
        _filePath = filePath;
        using var db = CreateContext();
        db.Database.EnsureCreated();
    }

    // Database trong RAM, sống tới khi Dispose (dùng cho test tuần tự).
    public static TestDatabase InMemory()
    {
        var connectionString = $"Data Source=file:yuki_{Guid.NewGuid():N}?mode=memory&cache=shared";
        var keepAlive = new SqliteConnection(connectionString);
        keepAlive.Open();
        return new TestDatabase(connectionString, keepAlive, null);
    }

    // Database file tạm, để nhiều kết nối song song cùng ghi (test tranh chấp đồng thời).
    public static TestDatabase TempFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"yuki_test_{Guid.NewGuid():N}.db");
        return new TestDatabase($"Data Source={path};Default Timeout=30;Pooling=False", null, path);
    }

    public TestYukiDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<TestYukiDbContext>().UseSqlite(_connectionString).Options);

    // CatalogService/OrderService "đang chạy": client API giả đọc/ghi bảng sản phẩm/đơn hàng của database test này.
    public TestStorefrontApiClient Storefront() => new(this);

    // Thêm 1 danh mục + 1 sản phẩm với tồn kho cho trước; trả về id sản phẩm.
    public long SeedProduct(string name, decimal price, int stock, params (string Color, decimal Extra)[] variants)
    {
        using var db = CreateContext();
        var category = db.DanhMucs.FirstOrDefault();
        if (category == null)
        {
            category = new DanhMuc { Ten = "Chuột", Slug = "chuot" };
            db.DanhMucs.Add(category);
            db.SaveChanges();
        }
        var product = new SanPham
        {
            DanhMucId = category.Id,
            Ten = name,
            Slug = name.ToLowerInvariant().Replace(' ', '-') + "-" + Guid.NewGuid().ToString("N")[..6],
            GiaBan = price,
            SoLuongTon = stock,
            IsActive = true,
        };
        // Mặc định mỗi màu có tồn bằng tồn sản phẩm (không giới hạn thêm); test tồn theo màu đặt lại bằng SetColorStock.
        foreach (var (color, extra) in variants)
            product.BienThes.Add(new BienTheSanPham { TenBienThe = color, GiaChenhLech = extra, SoLuongTon = stock, IsActive = true });
        db.SanPhams.Add(product);
        db.SaveChanges();
        return product.Id;
    }

    public void SetColorStock(long productId, string color, int stock)
    {
        using var db = CreateContext();
        db.BienTheSanPhams.Single(v => v.SanPhamId == productId && v.TenBienThe == color).SoLuongTon = stock;
        db.SaveChanges();
    }

    public int ColorStockOf(long productId, string color)
    {
        using var db = CreateContext();
        return db.BienTheSanPhams.Single(v => v.SanPhamId == productId && v.TenBienThe == color).SoLuongTon;
    }

    public void Dispose()
    {
        _keepAlive?.Dispose();
        if (_filePath != null)
        {
            SqliteConnection.ClearAllPools();
            foreach (var file in new[] { _filePath, _filePath + "-wal", _filePath + "-shm" })
                try { File.Delete(file); } catch (IOException) { }
        }
    }
}

// YukiDbContext của WebMvc KHÔNG có bảng sản phẩm/đơn hàng (Database per Service). Lớp con này chỉ có trong test:
// thêm các bảng đó vào cùng database SQLite để giả lập database của CatalogService/OrderService.
public sealed class TestYukiDbContext(DbContextOptions<TestYukiDbContext> options) : YukiDbContext(options)
{
    protected override bool MapServiceTables => true;

    public DbSet<DanhMuc> DanhMucs => Set<DanhMuc>();
    public DbSet<ThuongHieu> ThuongHieus => Set<ThuongHieu>();
    public DbSet<SanPham> SanPhams => Set<SanPham>();
    public DbSet<SanPham2nd> SanPham2nds => Set<SanPham2nd>();
    public DbSet<HinhAnhSanPham> HinhAnhSanPhams => Set<HinhAnhSanPham>();
    public DbSet<BienTheSanPham> BienTheSanPhams => Set<BienTheSanPham>();
    public DbSet<DonHang> DonHangs => Set<DonHang>();
    public DbSet<ChiTietDonHang> ChiTietDonHangs => Set<ChiTietDonHang>();
}

// API trang khách của CatalogService/OrderService giả lập trên database test (cùng luật với
// StorefrontCatalogService / StorefrontOrderService của 2 service).
public sealed class TestStorefrontApiClient(TestDatabase database) : IStorefrontApiClient
{
    public Task<StorefrontHome> HomeAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<StorefrontSitemap> SitemapAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<StorefrontStats> StatsAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

    public async Task<List<SanPham>> ProductsByIdsAsync(IEnumerable<long> ids, CancellationToken cancellationToken)
    {
        var wanted = ids.Distinct().ToList();
        await using var db = database.CreateContext();
        return await db.SanPhams.AsNoTracking()
            .Include(p => p.HinhAnhs).Include(p => p.BienThes).Include(p => p.ThuongHieu).Include(p => p.DanhMuc)
            .Where(p => wanted.Contains(p.Id)).ToListAsync(cancellationToken);
    }

    public async Task<int?> AddViewAsync(long productId, CancellationToken cancellationToken)
    {
        await using var db = database.CreateContext();
        var product = await db.SanPhams.FirstOrDefaultAsync(p => p.Id == productId, cancellationToken);
        if (product == null) return null;
        product.LuotXem += 1;
        await db.SaveChangesAsync(cancellationToken);
        return product.LuotXem;
    }

    public Task<int?> AddSecondHandViewAsync(long productId, CancellationToken cancellationToken) => Task.FromResult<int?>(null);

    public async Task<bool> ApplyReviewAsync(long productId, int newStars, int? oldStars, CancellationToken cancellationToken)
    {
        await using var db = database.CreateContext();
        var product = await db.SanPhams.FirstOrDefaultAsync(p => p.Id == productId, cancellationToken);
        if (product == null) return false;
        (product.DiemDanhGia, product.SoLuongDanhGia) = oldStars is { } old
            ? YukiGamingStore.Shared.ReviewStats.Replace(product.DiemDanhGia, product.SoLuongDanhGia, old, newStars)
            : YukiGamingStore.Shared.ReviewStats.Add(product.DiemDanhGia, product.SoLuongDanhGia, newStars);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<bool> HasPurchasedAsync(long userId, long productId, CancellationToken cancellationToken)
    {
        await using var db = database.CreateContext();
        return await db.DonHangs.AnyAsync(o => o.TaiKhoanId == userId && o.DeletedAt == null && o.TrangThaiDonHang == "da_giao"
            && db.ChiTietDonHangs.Any(l => l.DonHangId == o.Id && l.SanPhamId == productId), cancellationToken);
    }

    public async Task<DonHang?> FindOrderForPaymentAsync(string compactCode, CancellationToken cancellationToken)
    {
        await using var db = database.CreateContext();
        return await db.DonHangs.AsNoTracking().FirstOrDefaultAsync(
            o => o.DeletedAt == null && o.MaDonHang.Replace("-", "") == compactCode, cancellationToken);
    }

    public async Task<PaymentReceived> MarkPaidAsync(long orderId, CancellationToken cancellationToken)
    {
        await using var db = database.CreateContext();
        var now = DateTime.Now;
        var accepted = await db.DonHangs
            .Where(o => o.Id == orderId && o.TrangThaiThanhToan != "da_thanh_toan"
                && o.TrangThaiDonHang != "da_huy" && o.TrangThaiDonHang != "da_hoan_tien")
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(o => o.TrangThaiThanhToan, "da_thanh_toan")
                .SetProperty(o => o.TrangThaiDonHang, o => o.TrangThaiDonHang == "cho_xac_nhan" ? "dang_chuan_bi" : o.TrangThaiDonHang)
                .SetProperty(o => o.UpdatedAt, now), cancellationToken);
        return new PaymentReceived(accepted == 1, await db.DonHangs.AsNoTracking().FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken));
    }

    public async Task StartPreparingAsync(long orderId, CancellationToken cancellationToken)
    {
        await using var db = database.CreateContext();
        await db.DonHangs
            .Where(o => o.Id == orderId && o.TrangThaiDonHang == "cho_xac_nhan" && o.TrangThaiThanhToan == "da_thanh_toan")
            .ExecuteUpdateAsync(setters => setters.SetProperty(o => o.TrangThaiDonHang, "dang_chuan_bi"), cancellationToken);
    }
}

// CatalogService/OrderService "không phản hồi": mọi lời gọi ném HttpRequestException.
public sealed class UnavailableStorefrontApiClient : IStorefrontApiClient
{
    private static Task<T> Fail<T>() => throw new HttpRequestException("Service unavailable (test)");

    public Task<StorefrontHome> HomeAsync(CancellationToken cancellationToken) => Fail<StorefrontHome>();
    public Task<StorefrontSitemap> SitemapAsync(CancellationToken cancellationToken) => Fail<StorefrontSitemap>();
    public Task<StorefrontStats> StatsAsync(CancellationToken cancellationToken) => Fail<StorefrontStats>();
    public Task<List<SanPham>> ProductsByIdsAsync(IEnumerable<long> ids, CancellationToken cancellationToken) => Fail<List<SanPham>>();
    public Task<int?> AddViewAsync(long productId, CancellationToken cancellationToken) => Fail<int?>();
    public Task<int?> AddSecondHandViewAsync(long productId, CancellationToken cancellationToken) => Fail<int?>();
    public Task<bool> ApplyReviewAsync(long productId, int newStars, int? oldStars, CancellationToken cancellationToken) => Fail<bool>();
    public Task<bool> HasPurchasedAsync(long userId, long productId, CancellationToken cancellationToken) => Fail<bool>();
    public Task<DonHang?> FindOrderForPaymentAsync(string compactCode, CancellationToken cancellationToken) => Fail<DonHang?>();
    public Task<PaymentReceived> MarkPaidAsync(long orderId, CancellationToken cancellationToken) => Fail<PaymentReceived>();
    public Task StartPreparingAsync(long orderId, CancellationToken cancellationToken) => Fail<bool>();
}
