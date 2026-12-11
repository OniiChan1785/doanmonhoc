using Microsoft.EntityFrameworkCore;
using YukiGamingStore.Models;

namespace YukiGamingStore.Tests;

// Kiểm thử quy tắc trừ tồn kho có điều kiện (compare-and-set) chống bán vượt tồn kho.
// TryReserveAsync dùng cùng kiểu câu lệnh giữ kho của CatalogService (StockService.ReserveAsync):
//   UPDATE san_phams SET so_luong_ton = so_luong_ton - @sl, luot_ban = luot_ban + @sl
//   WHERE id = @id AND so_luong_ton >= @sl
// Điều kiện "còn đủ hàng" nằm trong WHERE nên kiểm tra và trừ là MỘT lệnh, không có khe hở giữa "đọc" và "ghi".
// Chạy trên SQLite tạm (không đụng SQL Server thật); SQL Server còn khóa dòng nên kết quả tương đương.
public class ConcurrencyTests
{
    private static Task<int> TryReserveAsync(TestYukiDbContext db, long productId, int quantity) =>
        db.SanPhams
            .Where(sp => sp.Id == productId && sp.SoLuongTon >= quantity)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(sp => sp.SoLuongTon, sp => sp.SoLuongTon - quantity)
                .SetProperty(sp => sp.LuotBan, sp => sp.LuotBan + quantity));

    private static (int Stock, int Sold) ReadStock(TestDatabase database, long productId)
    {
        using var db = database.CreateContext();
        var product = db.SanPhams.AsNoTracking().Single(sp => sp.Id == productId);
        return (product.SoLuongTon, product.LuotBan);
    }

    [Fact]
    public async Task DuHang_TruKho_VaTangLuotBan()
    {
        using var database = TestDatabase.InMemory();
        var id = database.SeedProduct("Chuot", 500_000m, stock: 10);

        await using (var db = database.CreateContext())
            Assert.Equal(1, await TryReserveAsync(db, id, 3));

        Assert.Equal((7, 3), ReadStock(database, id));
    }

    [Fact]
    public async Task MuaDungBangTonKho_DuocPhep_TonVeKhong()
    {
        using var database = TestDatabase.InMemory();
        var id = database.SeedProduct("Ban Phim", 900_000m, stock: 4);

        await using (var db = database.CreateContext())
            Assert.Equal(1, await TryReserveAsync(db, id, 4));

        Assert.Equal((0, 4), ReadStock(database, id));
    }

    [Fact]
    public async Task KhongDuHang_KhongCapNhatDong_TonKhoGiuNguyen()
    {
        using var database = TestDatabase.InMemory();
        var id = database.SeedProduct("Tai Nghe", 700_000m, stock: 2);

        await using (var db = database.CreateContext())
            Assert.Equal(0, await TryReserveAsync(db, id, 3)); // 0 dòng = từ chối, controller sẽ rollback

        Assert.Equal((2, 0), ReadStock(database, id));
    }

    [Fact]
    public async Task HaiNguoiMuaMonCuoi_ChiMotNguoiThanhCong()
    {
        using var database = TestDatabase.InMemory();
        var id = database.SeedProduct("Ghe", 3_000_000m, stock: 1);

        await using var buyerA = database.CreateContext();
        await using var buyerB = database.CreateContext();
        var a = await TryReserveAsync(buyerA, id, 1);
        var b = await TryReserveAsync(buyerB, id, 1);

        Assert.Equal(1, a + b);
        Assert.Equal((0, 1), ReadStock(database, id));
    }

    [Fact]
    public async Task NhieuNguoiMuaSongSong_KhongBanVuotTonKho()
    {
        // 20 khách bấm "Đặt hàng" cùng lúc, mỗi người 1 cái, kho chỉ có 5.
        // Mỗi khách một kết nối riêng (giống nhiều request web chạy song song).
        const int stock = 5;
        const int buyers = 20;
        using var database = TestDatabase.TempFile();
        var id = database.SeedProduct("Man Hinh", 4_000_000m, stock);

        using var start = new ManualResetEventSlim(false);
        var tasks = Enumerable.Range(0, buyers).Select(_ => Task.Run(async () =>
        {
            start.Wait();
            await using var db = database.CreateContext();
            return await TryReserveAsync(db, id, 1);
        })).ToArray();
        start.Set();
        var results = await Task.WhenAll(tasks);

        Assert.Equal(stock, results.Count(r => r == 1));          // đúng 5 người mua được
        Assert.Equal(buyers - stock, results.Count(r => r == 0)); // 15 người bị từ chối
        var (left, sold) = ReadStock(database, id);
        Assert.Equal(0, left);                                     // tồn kho không âm
        Assert.Equal(stock, sold);                                 // lượt bán khớp số người mua được
    }

    [Fact]
    public async Task MuaSongSongNhieuSoLuong_TongDaTruKhongVuotTon()
    {
        // Kho 10; 8 khách cùng lúc, mỗi người mua 3 -> tối đa 3 người thành công (9 cái), còn 1.
        using var database = TestDatabase.TempFile();
        var id = database.SeedProduct("Loa", 1_000_000m, stock: 10);

        using var start = new ManualResetEventSlim(false);
        var tasks = Enumerable.Range(0, 8).Select(_ => Task.Run(async () =>
        {
            start.Wait();
            await using var db = database.CreateContext();
            return await TryReserveAsync(db, id, 3);
        })).ToArray();
        start.Set();
        var results = await Task.WhenAll(tasks);

        var success = results.Count(r => r == 1);
        Assert.Equal(3, success);
        var (left, sold) = ReadStock(database, id);
        Assert.Equal(1, left);
        Assert.Equal(9, sold);
        Assert.True(left >= 0);
    }
}
