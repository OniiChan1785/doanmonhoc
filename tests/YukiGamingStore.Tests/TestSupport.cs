using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.Integrations.Cart;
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
// để WebMvc đi vào nhánh dự phòng đọc thẳng database (CartSync.RefreshFromDatabaseAsync).
public sealed class UnavailableCartApiClient : ICartApiClient
{
    private static Task<CartApiResult> Fail() => throw new HttpRequestException("CartService unavailable (test)");

    public Task<CartApiResult> AddItemAsync(IReadOnlyList<CartItem> items, long productId, int quantity, string? color,
        string? couponCode, decimal couponDiscount, CancellationToken cancellationToken) => Fail();
    public Task<CartApiResult> UpdateItemAsync(IReadOnlyList<CartItem> items, int itemId, int quantity,
        string? couponCode, decimal couponDiscount, CancellationToken cancellationToken) => Fail();
    public Task<CartApiResult> RemoveItemAsync(IReadOnlyList<CartItem> items, int itemId,
        string? couponCode, decimal couponDiscount, CancellationToken cancellationToken) => Fail();
    public Task<CartApiResult> CalculateAsync(IReadOnlyList<CartItem> items,
        string? couponCode, decimal couponDiscount, CancellationToken cancellationToken) => Fail();
    public Task<CartApiResult> RefreshAsync(IReadOnlyList<CartItem> items,
        string? couponCode, decimal couponDiscount, CancellationToken cancellationToken) => Fail();
    public Task<CartApiResult> ApplyCouponAsync(IReadOnlyList<CartItem> items, string? code,
        string? couponCode, decimal couponDiscount, CancellationToken cancellationToken) => Fail();
}

// Database SQLite tạm cho test, tạo từ chính YukiDbContext của WebMvc.
// KHÔNG kết nối SQL Server thật, không đụng tới database YukiGamingStore.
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

    public YukiDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<YukiDbContext>().UseSqlite(_connectionString).Options);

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
