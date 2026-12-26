// Trang admin: Duyệt/Từ chối hoàn trả cùng lúc, nhập kho lúc CatalogService mất kết nối. Gọi thẳng controller, API giả, SQLite tạm.
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using YukiGamingStore.Controllers;
using YukiGamingStore.Integrations.Admin;
using YukiGamingStore.Integrations.Catalog;
using YukiGamingStore.Models;

namespace YukiGamingStore.Tests;

public sealed class AdminRaceTests
{
    private sealed class FakeHttp(Func<HttpRequestMessage, object> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(reply(request)) });
    }
    private static HttpClient Http(Func<HttpRequestMessage, object> reply) => new(new FakeHttp(reply)) { BaseAddress = new Uri("http://test/") };

    private sealed class MemoryTempData : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }
    private static T Ready<T>(T controller) where T : Controller
    {
        var http = new DefaultHttpContext();
        controller.ControllerContext = new ControllerContext { HttpContext = http };
        controller.TempData = new TempDataDictionary(http, new MemoryTempData());
        return controller;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TuChoiHoanTra_LucNguoiKhacVuaDuyet_KhongGhiDe(bool approvedMeanwhile)
    {
        using var database = TestDatabase.InMemory();
        using (var db = database.CreateContext())
        {
            db.DonHangs.Add(new DonHang { MaDonHang = "D1", TenNguoiNhan = "Khách", SdtNguoiNhan = "0900000000", DiaChiGiaoHang = "1 Kim Mã", TrangThaiDonHang = "da_giao" });
            db.SaveChanges();
            db.YeuCauHoanTras.Add(new YeuCauHoanTra { DonHangId = db.DonHangs.Single().Id, TaiKhoanId = 7, LyDo = "Lỗi", CreatedAt = DateTime.Now });
            db.SaveChanges();
        }
        // Lúc trang Từ chối đang hỏi OrderService thì admin khác duyệt xong.
        var orders = new AdminOrderApiClient(Http(_ =>
        {
            using var other = database.CreateContext();
            if (approvedMeanwhile) other.YeuCauHoanTras.ExecuteUpdate(s => s.SetProperty(x => x.TrangThai, "da_duyet"));
            return new DonHang { Id = 1, MaDonHang = "D1", TaiKhoanId = 7, TrangThaiDonHang = "da_giao" };
        }));
        await using var mine = database.CreateContext();
        var controller = Ready(new AdminController(mine, null!, null!, NullLogger<AdminController>.Instance, null!, null!, null!, null!, orders));
        await controller.TuChoiHoanTra(mine.YeuCauHoanTras.AsNoTracking().Single().Id, "Không đủ điều kiện");

        using var check = database.CreateContext();
        Assert.Equal(approvedMeanwhile ? "da_duyet" : "tu_choi", check.YeuCauHoanTras.Single().TrangThai);
        Assert.Equal(approvedMeanwhile ? 0 : 1, check.ThongBaos.Count());
        Assert.Equal(approvedMeanwhile, controller.TempData.ContainsKey("AdminError"));
    }

    private sealed class FakeStock(bool receiveFails, bool undoFails) : IStockApiClient
    {
        public List<string> Received { get; } = [];
        public List<(string Code, bool RequireReceived)> Undone { get; } = [];
        public Task<StockApiResult> ReceiveAsync(string receiptCode, IReadOnlyList<StockApiLine> items, CancellationToken cancellationToken = default)
        {
            Received.Add(receiptCode);
            return receiveFails ? throw new TaskCanceledException("hết thời gian chờ (test)") : Task.FromResult(new StockApiResult(true, null));
        }
        public Task<StockApiResult> UnreceiveAsync(string receiptCode, IReadOnlyList<StockApiLine> items, CancellationToken cancellationToken = default, bool requireReceived = false)
        {
            Undone.Add((receiptCode, requireReceived));
            return undoFails ? throw new HttpRequestException("mất kết nối (test)") : Task.FromResult(new StockApiResult(true, null));
        }
    }

    private static async Task<AdminKhoController> ReceiveAsync(TestDatabase database, FakeStock stock, YukiDbContext db)
    {
        using (var seed = database.CreateContext())
        {
            if (!seed.NhaPhanPhois.Any())
            {
                database.SeedProduct("Chuột A", 100, 5);
                seed.NhaPhanPhois.Add(new NhaPhanPhoi { Ten = "NPP" });
                seed.SaveChanges();
            }
        }
        var catalog = new AdminCatalogApiClient(Http(_ => new[] { new SanPham { Id = 1, Ten = "Chuột A", GiaBan = 100, SoLuongTon = 5 } }));
        var controller = Ready(new AdminKhoController(db, null!, stock, catalog, NullLogger<AdminKhoController>.Instance));
        await controller.StoreNhapHang(db.NhaPhanPhois.AsNoTracking().Single().Id, null, [new() { SanPhamId = 1, SoLuong = 3, DonGia = 50 }], default);
        return controller;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NhapKho_HetThoiGianCho_TruLaiKho_KhongLuuPhieu(bool undoFails)
    {
        using var database = TestDatabase.InMemory();
        var stock = new FakeStock(receiveFails: true, undoFails);
        await using var db = database.CreateContext();
        var controller = await ReceiveAsync(database, stock, db);

        Assert.Equal((stock.Received.Single(), true), stock.Undone.Single());
        Assert.Equal(0, await db.PhieuNhaps.CountAsync());
        Assert.Equal(undoFails, ((string)controller.ViewBag.Error).Contains("kiểm tra tồn kho"));
    }

    [Fact]
    public async Task NhapKho_NhieuPhieuLienTiep_MaKhongTrung()
    {
        using var database = TestDatabase.InMemory();
        var stock = new FakeStock(false, false);
        for (var i = 0; i < 5; i++)
        {
            await using var db = database.CreateContext();
            await ReceiveAsync(database, stock, db);
        }
        using var check = database.CreateContext();
        Assert.Equal(5, check.PhieuNhaps.Select(x => x.MaPhieu).Distinct().Count());
        Assert.All(check.PhieuNhaps, x => Assert.Matches("^PN[0-9]{15}[0-9A-F]{4}$", x.MaPhieu));
        Assert.Empty(stock.Undone);
    }
}
