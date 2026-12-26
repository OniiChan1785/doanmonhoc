// Hủy đơn lúc service khác đang tắt, và admin lưu form sản phẩm khi khách vừa mua. SQLite tạm, không đụng SQL Server.
extern alias order;
extern alias catalog;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using catalog::YukiGamingStore.CatalogService.Data;
using catalog::YukiGamingStore.CatalogService.DTOs;
using catalog::YukiGamingStore.CatalogService.Services;
using order::YukiGamingStore.OrderService.Data;
using order::YukiGamingStore.OrderService.Integrations;
using order::YukiGamingStore.OrderService.Services;
using CatalogProductRow = catalog::YukiGamingStore.CatalogService.Models.SanPham;
using CategoryRow = catalog::YukiGamingStore.CatalogService.Models.DanhMuc;
using OrderLineRow = order::YukiGamingStore.OrderService.Models.ChiTietDonHang;
using OrderRow = order::YukiGamingStore.OrderService.Models.DonHang;
using StockResult = order::YukiGamingStore.OrderService.Integrations.StockResult;
using OrderSvc = order::YukiGamingStore.OrderService.Services.OrderService;

namespace YukiGamingStore.Tests;

public sealed class CancelAndStockTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"cancel_{Guid.NewGuid():N}.db");
    private DbContextOptions<T> Options<T>() where T : DbContext =>
        new DbContextOptionsBuilder<T>().UseSqlite($"Data Source={_file};Pooling=False;Default Timeout=60").Options;
    private OrderDbContext Orders() => new(Options<OrderDbContext>());
    private CatalogDbContext Catalog() => new(Options<CatalogDbContext>());

    // 3 service giả: Down = true thì ném lỗi như khi service tắt; Released = đơn đã được trả kho (sổ kho chống trả 2 lần).
    private sealed class FakeServices : ICatalogClient, ICouponClient, IPaymentClient, INotificationClient
    {
        public bool CatalogDown, PaymentDown;
        public HashSet<string> Released { get; } = [];
        public int ReleaseCalls, CouponCalls;

        public Task<StockResult> ReleaseAsync(string orderCode, IReadOnlyList<StockLine> items, bool requireReserved, CancellationToken cancellationToken)
        {
            ReleaseCalls++;
            if (CatalogDown) throw new HttpRequestException("CatalogService tắt (test)");
            Released.Add(orderCode);
            return Task.FromResult(new StockResult(true, null));
        }
        public Task<bool> ReleaseAsync(string orderCode, CancellationToken cancellationToken) { CouponCalls++; return Task.FromResult(true); }
        public Task CancelForOrderAsync(long orderId, CancellationToken cancellationToken) =>
            Pay("cancel");
        public Task MarkCollectedAsync(long orderId, CancellationToken cancellationToken) => Pay("collected");
        public Task RefundForOrderAsync(long orderId, CancellationToken cancellationToken) => Pay("refund");
        public List<string> Payments { get; } = [];
        public Action? OnPayment;
        private Task Pay(string action)
        {
            if (PaymentDown) throw new HttpRequestException("PaymentService tắt (test)");
            Payments.Add(action);
            OnPayment?.Invoke();
            return Task.CompletedTask;
        }
        public Task SendAsync(IReadOnlyList<OrderNotification> items, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<IReadOnlyList<CatalogProduct>> GetProductsAsync(IReadOnlyList<long> ids, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<StockResult> ReserveAsync(string orderCode, IReadOnlyList<StockLine> items, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<CouponClaimResult> ClaimAsync(string code, decimal subtotal, string orderCode, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<PaymentCreateResult> CreateAsync(long orderId, string gateway, decimal amount, CancellationToken cancellationToken) =>
            PaymentDown ? throw new HttpRequestException("PaymentService tắt (test)") : Task.FromResult(new PaymentCreateResult { Success = true });
    }

    private static OrderSvc Service(OrderDbContext db, FakeServices fake) =>
        new(db, fake, fake, fake, fake, NullLogger<OrderSvc>.Instance);

    private void SeedOrder(string code, string payment = "cod", int ageMinutes = 0)
    {
        using var db = Orders();
        db.Database.EnsureCreated();
        var created = DateTime.Now.AddMinutes(-ageMinutes);
        var row = new OrderRow { MaDonHang = code, TaiKhoanId = 7, TongTien = 100, TamTinh = 100, PhuongThucThanhToan = payment, MaGiamGiaId = 1, CreatedAt = created, UpdatedAt = created };
        row.ChiTiets.Add(new OrderLineRow { SanPhamId = 3, TenSanPham = "Chuột", SoLuong = 1, DonGia = 100, ThanhTien = 100 });
        db.DonHangs.Add(row);
        db.SaveChanges();
    }

    private bool Pending(string code) { using var db = Orders(); return db.DonHangs.Single(x => x.MaDonHang == code).ChoHoanTatHuy; }
    private async Task<int> RetryAsync(FakeServices fake) { await using var db = Orders(); return await Service(db, fake).RetryCancelCleanupAsync(TimeSpan.Zero, default); }

    [Fact]
    public async Task HuyDon_ServiceDuSong_KhongConViecCho()
    {
        SeedOrder("D1");
        var fake = new FakeServices();
        await using (var db = Orders()) Assert.True((await Service(db, fake).CancelAsync("D1", 7, default)).Success);
        Assert.False(Pending("D1"));
        Assert.Contains("D1", fake.Released);
        Assert.Equal(0, await RetryAsync(fake));
    }

    [Fact]
    public async Task HuyDon_LucCatalogTat_HangDuocTraKhiCatalogSongLai()
    {
        SeedOrder("D2");
        var fake = new FakeServices { CatalogDown = true };
        await using (var db = Orders()) Assert.True((await Service(db, fake).CancelAsync("D2", 7, default)).Success);
        Assert.True(Pending("D2"));

        Assert.Equal(0, await RetryAsync(fake)); // vẫn tắt: giữ cờ, không mất
        Assert.True(Pending("D2"));

        fake.CatalogDown = false;
        Assert.Equal(1, await RetryAsync(fake));
        Assert.Contains("D2", fake.Released);
        Assert.False(Pending("D2"));
        Assert.Equal(0, await RetryAsync(fake)); // xong rồi thì không gọi nữa
    }

    [Fact]
    public async Task DonQrQuaHan_LucPaymentTat_CungDuocGoiLai()
    {
        SeedOrder("D3", payment: "qr", ageMinutes: 60);
        var fake = new FakeServices { PaymentDown = true };
        await using (var db = Orders()) Assert.Equal(1, await Service(db, fake).ExpireUnpaidOnlineOrdersAsync(TimeSpan.FromMinutes(15), default));
        Assert.True(Pending("D3"));
        fake.PaymentDown = false;
        Assert.Equal(1, await RetryAsync(fake));
        Assert.False(Pending("D3"));
    }

    [Theory]
    [InlineData("da_huy", true)]
    [InlineData("da_giao", true)]
    [InlineData("da_hoan_tien", true)]
    [InlineData("dang_chuan_bi", false)]
    public async Task AdminDoiTrangThai_ChiDonDaKetThucMoiCanDonDep(string status, bool pending)
    {
        SeedOrder("D4");
        await using (var db = Orders())
            Assert.True((await new AdminOrderService(db).ChangeStatusAsync(db.DonHangs.Single().Id, "cho_xac_nhan", status, default)).Success);
        Assert.Equal(pending, Pending("D4"));
    }

    private void SetOrder(string code, string status, string payment)
    {
        using var db = Orders();
        db.DonHangs.Where(x => x.MaDonHang == code).ExecuteUpdate(s => s.SetProperty(x => x.TrangThaiDonHang, status).SetProperty(x => x.TrangThaiThanhToan, payment));
    }

    // SQLite không có gợi ý khóa của SQL Server: bỏ phần đó đi, câu lệnh còn lại giữ nguyên.
    private sealed class NoLockHints : Microsoft.EntityFrameworkCore.Diagnostics.DbCommandInterceptor
    {
        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<System.Data.Common.DbDataReader>> ReaderExecutingAsync(
            System.Data.Common.DbCommand command, Microsoft.EntityFrameworkCore.Diagnostics.CommandEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<System.Data.Common.DbDataReader> result, CancellationToken cancellationToken = default)
        {
            command.CommandText = command.CommandText.Replace(" WITH (UPDLOCK, HOLDLOCK)", "");
            return ValueTask.FromResult(result);
        }
    }

    private async Task<AdminRefundResult> ApproveAsync()
    {
        await using var db = new OrderDbContext(new DbContextOptionsBuilder<OrderDbContext>(Options<OrderDbContext>()).AddInterceptors(new NoLockHints()).Options);
        return await new AdminOrderService(db).ApproveRefundAsync(db.DonHangs.Single().Id, default);
    }

    // WebMvc mất kết nối ngay sau khi OrderService ghi "đã hoàn tiền": admin duyệt lại, hệ thống vẫn phải trả kho và ghi hoàn tiền.
    [Fact]
    public async Task DuyetHoanTra_BiNgatGiuaChung_DuyetLaiVanTraKhoVaHoanTien()
    {
        SeedOrder("R1");
        SetOrder("R1", "da_giao", "da_thanh_toan");
        Assert.True((await ApproveAsync()).Success);
        var again = await ApproveAsync();
        Assert.Equal("da_hoan_tien", again.PreviousStatus);
        Assert.False(again.PaymentRefunded);
        Assert.True(Pending("R1"));

        var fake = new FakeServices { PaymentDown = true };
        Assert.Equal(0, await RetryAsync(fake));
        Assert.True(Pending("R1"));
        fake.PaymentDown = false;
        Assert.Equal(1, await RetryAsync(fake));
        Assert.Contains("R1", fake.Released);
        Assert.Equal(["refund"], fake.Payments);
        Assert.Equal(0, fake.CouponCalls); // hoàn tiền không trả lượt mã, như trước
        Assert.False(Pending("R1"));
    }

    [Fact]
    public async Task DonDaGiao_LucPaymentTat_DuocGhiThuTienSau_KhongDungToiKho()
    {
        SeedOrder("G1");
        await using (var db = Orders())
            Assert.True((await new AdminOrderService(db).ChangeStatusAsync(db.DonHangs.Single().Id, "cho_xac_nhan", "da_giao", default)).Success);
        var fake = new FakeServices { PaymentDown = true };
        Assert.Equal(0, await RetryAsync(fake));
        fake.PaymentDown = false;
        Assert.Equal(1, await RetryAsync(fake));
        Assert.Equal(["collected"], fake.Payments);
        Assert.Equal(0, fake.ReleaseCalls);
        Assert.False(Pending("G1"));
    }

    // Đang ghi "đã thu tiền" thì admin duyệt hoàn tiền: không được tắt nhầm cờ của bước hoàn tiền.
    [Fact]
    public async Task TrangThaiDoiTiepLucDangDonDep_KhongMatCo()
    {
        SeedOrder("G2");
        await using (var db = Orders()) await new AdminOrderService(db).ChangeStatusAsync(db.DonHangs.Single().Id, "cho_xac_nhan", "da_giao", default);
        var fake = new FakeServices { OnPayment = () => SetOrder("G2", "da_hoan_tien", "da_hoan_tien") };
        await RetryAsync(fake);
        Assert.True(Pending("G2"));
        fake.OnPayment = null;
        Assert.Equal(1, await RetryAsync(fake));
        Assert.Equal(["collected", "refund"], fake.Payments);
        Assert.False(Pending("G2"));
    }

    [Fact]
    public async Task DoanhThuNam_KhongTinhDonDaXoa()
    {
        SeedOrder("Y1");
        SetOrder("Y1", "da_giao", "da_thanh_toan");
        await using var db = Orders();
        Assert.Single(await new AdminOrderService(db).DeliveredInYearAsync(DateTime.Now.Year, default));
        db.DonHangs.ExecuteUpdate(s => s.SetProperty(x => x.DeletedAt, DateTime.Now));
        Assert.Empty(await new AdminOrderService(db).DeliveredInYearAsync(DateTime.Now.Year, default));
    }

    // ---------- Kho ----------
    private static StockService Stock(CatalogDbContext db) => new(db, NullLogger<StockService>.Instance);
    private int StockOf() { using var db = Catalog(); return db.SanPhams.Single().SoLuongTon; }
    private int ColorOf(string color) { using var db = Catalog(); return db.BienTheSanPhams.Single(x => x.TenBienThe == color).SoLuongTon; }
    private void SeedColors()
    {
        SeedProduct(10);
        using var db = Catalog();
        foreach (var (color, stock, active) in new[] { ("Đen", 6, true), ("Trắng", 4, true), ("Hồng", 0, false) })
            db.BienTheSanPhams.Add(new() { SanPhamId = 1, TenBienThe = color, SoLuongTon = stock, IsActive = active });
        db.SaveChanges();
    }
    private static List<StockLineDto> Lines(int quantity, string? color = null) => [new(1, color, quantity)];

    [Fact]
    public async Task TraHangMauDangAn_TonTongVanBangTongCacMauDangBan()
    {
        SeedColors();
        await using (var db = Catalog()) Assert.True((await Stock(db).ReleaseAsync(new ReleaseStockRequest("H1", Lines(2, "Hồng"), false), default)).Success);
        Assert.Equal(10, StockOf());
        Assert.Equal(2, ColorOf("Hồng"));
        await using (var db = Catalog()) Assert.True((await Stock(db).ReleaseAsync(new ReleaseStockRequest("H2", Lines(3, "Đen"), false), default)).Success);
        Assert.Equal(13, StockOf());
        Assert.Equal(9, ColorOf("Đen"));
    }

    [Fact]
    public async Task HuyNhapMauDaAn_ChiTruOMauDo()
    {
        SeedColors();
        await using (var db = Catalog()) Assert.True((await Stock(db).ReceiveAsync(new ReceiptStockRequest("PN1", Lines(5, "Trắng")), default)).Success);
        Assert.Equal(15, StockOf());
        // Admin thêm màu Hồng vào bán rồi ẩn màu Trắng: tổng còn Đen + Hồng.
        using (var db = Catalog())
        {
            db.BienTheSanPhams.Where(x => x.TenBienThe == "Hồng").ExecuteUpdate(s => s.SetProperty(x => x.IsActive, true));
            db.BienTheSanPhams.Where(x => x.TenBienThe == "Trắng").ExecuteUpdate(s => s.SetProperty(x => x.IsActive, false));
            db.SanPhams.ExecuteUpdate(s => s.SetProperty(x => x.SoLuongTon, 6));
        }
        await using (var db = Catalog()) Assert.True((await Stock(db).UnreceiveAsync(new ReceiptStockRequest("PN1", Lines(5, "Trắng")), default)).Success);
        Assert.Equal(6, StockOf());
        Assert.Equal(4, ColorOf("Trắng"));
    }

    [Fact]
    public async Task BuTruPhieuChuaTungNhap_KhongTruKho_VaChanLanNhapDenMuon()
    {
        SeedProduct(10);
        await using (var db = Catalog()) Assert.True((await Stock(db).UnreceiveAsync(new ReceiptStockRequest("PN2", Lines(4), true), default)).Success);
        Assert.Equal(10, StockOf());
        await using (var db = Catalog()) Assert.False((await Stock(db).ReceiveAsync(new ReceiptStockRequest("PN2", Lines(4)), default)).Success);
        Assert.Equal(10, StockOf());
    }

    [Fact]
    public async Task BuTruPhieuDaNhap_TruLaiDungSoDaCong()
    {
        SeedProduct(10);
        await using (var db = Catalog()) Assert.True((await Stock(db).ReceiveAsync(new ReceiptStockRequest("PN3", Lines(4)), default)).Success);
        Assert.Equal(14, StockOf());
        await using (var db = Catalog()) Assert.True((await Stock(db).UnreceiveAsync(new ReceiptStockRequest("PN3", Lines(4), true), default)).Success);
        Assert.Equal(10, StockOf());
    }

    [Fact]
    public async Task SanPhamDaXoa_KhongNhapKho_KhongBatLaiDuoc()
    {
        SeedProduct(10);
        using (var db = Catalog()) db.SanPhams.ExecuteUpdate(s => s.SetProperty(x => x.DeletedAt, DateTime.Now).SetProperty(x => x.IsActive, false));
        await using (var db = Catalog()) Assert.False((await Stock(db).ReceiveAsync(new ReceiptStockRequest("PN4", Lines(4)), default)).Success);
        await using (var db = Catalog()) Assert.False(await new AdminCatalogService(db).ToggleProductAsync(1, default));
        Assert.Equal(10, StockOf());
    }

    private long SeedProduct(int stock)
    {
        using var db = Catalog();
        db.Database.EnsureCreated();
        db.DanhMucs.Add(new CategoryRow { Id = 1, Ten = "Chuột", Slug = "chuot" });
        db.SanPhams.Add(new CatalogProductRow { Id = 1, DanhMucId = 1, Ten = "Chuột A", Slug = "a", GiaBan = 100, SoLuongTon = stock });
        db.SaveChanges();
        return 1;
    }

    private static AdminProductSaveRequest Form(int stock, int? opened) => new()
    {
        Product = new CatalogProductRow { DanhMucId = 1, Ten = "Chuột A (sửa mô tả)", Slug = "a", GiaBan = 100, SoLuongTon = stock },
        ExpectedStock = opened,
    };

    [Fact]
    public async Task AdminLuuForm_KhachVuaMua_KhongGhiDeTonCu()
    {
        var id = SeedProduct(10);                       // admin mở form: tồn 10
        using (var db = Catalog()) db.SanPhams.ExecuteUpdate(s => s.SetProperty(x => x.SoLuongTon, 8)); // khách mua 2
        await using (var db = Catalog())
        {
            var result = await new AdminCatalogService(db).SaveProductAsync(id, Form(10, opened: 10), default);
            Assert.False(result.Success);
            Assert.Contains("từ 10 thành 8", result.Message);
        }
        using var check = Catalog();
        Assert.Equal(8, check.SanPhams.Single().SoLuongTon);
        Assert.Equal("Chuột A", check.SanPhams.Single().Ten);
    }

    [Fact]
    public async Task AdminLuuForm_TonKhongDoi_LuuBinhThuong()
    {
        var id = SeedProduct(10);
        await using (var db = Catalog())
            Assert.True((await new AdminCatalogService(db).SaveProductAsync(id, Form(25, opened: 10), default)).Success);
        using var check = Catalog();
        Assert.Equal(25, check.SanPhams.Single().SoLuongTon);
        Assert.Equal("Chuột A (sửa mô tả)", check.SanPhams.Single().Ten);
    }

    public void Dispose()
    {
        try { File.Delete(_file); } catch (IOException) { }
    }
}
