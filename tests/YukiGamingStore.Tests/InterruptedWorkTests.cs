// Việc làm dở khi một service tắt giữa chừng: đặt hàng, ghi thanh toán, giỏ hàng chờ CatalogService, đổi tên màu, mã OTP.
// SQLite tạm, không đụng SQL Server.
extern alias order;
extern alias cart;
extern alias catalog;
extern alias user;

using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using cart::YukiGamingStore.CartService.Data;
using cart::YukiGamingStore.CartService.DTOs;
using cart::YukiGamingStore.CartService.Integrations;
using cart::YukiGamingStore.CartService.Services;
using catalog::YukiGamingStore.CatalogService.Data;
using catalog::YukiGamingStore.CatalogService.DTOs;
using catalog::YukiGamingStore.CatalogService.Services;
using order::YukiGamingStore.OrderService.Data;
using order::YukiGamingStore.OrderService.DTOs;
using order::YukiGamingStore.OrderService.Integrations;
using order::YukiGamingStore.OrderService.Models;
using order::YukiGamingStore.OrderService.Services;
using user::YukiGamingStore.UserService.Data;
using user::YukiGamingStore.UserService.DTOs;
using CartRules = cart::YukiGamingStore.CartService.Services.CartService;
using ICartCatalog = cart::YukiGamingStore.CartService.Integrations.ICatalogClient;
using CouponClaimResult = order::YukiGamingStore.OrderService.Integrations.CouponClaimResult;
using IOrderCatalog = order::YukiGamingStore.OrderService.Integrations.ICatalogClient;
using OrderStockResult = order::YukiGamingStore.OrderService.Integrations.StockResult;
using OrderSvc = order::YukiGamingStore.OrderService.Services.OrderService;
using ProductRow = catalog::YukiGamingStore.CatalogService.Models.SanPham;
using CategoryRow = catalog::YukiGamingStore.CatalogService.Models.DanhMuc;
using UserMail = user::YukiGamingStore.UserService.Services.IEmailSender;
using UserRow = user::YukiGamingStore.UserService.Models.TaiKhoan;
using UserSvc = user::YukiGamingStore.UserService.Services.UserService;

namespace YukiGamingStore.Tests;

public sealed class InterruptedWorkTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"interrupt_{Guid.NewGuid():N}.db");

    // SQLite không có gợi ý khóa của SQL Server: bỏ phần đó đi, câu lệnh còn lại giữ nguyên.
    private sealed class NoLockHints : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            command.CommandText = command.CommandText.Replace(" WITH (UPDLOCK, HOLDLOCK)", "");
            return ValueTask.FromResult(result);
        }
    }
    private DbContextOptions<T> Options<T>() where T : DbContext => new DbContextOptionsBuilder<T>()
        .UseSqlite($"Data Source={_file};Pooling=False;Default Timeout=60").AddInterceptors(new NoLockHints()).Options;
    private OrderDbContext Orders() => new(Options<OrderDbContext>());
    private CartDbContext Carts() => new(Options<CartDbContext>());
    private CatalogDbContext Catalog() => new(Options<CatalogDbContext>());
    private UserDbContext Users() => new(Options<UserDbContext>());

    // ---------- Đặt hàng ----------
    // Giữ sổ như service thật: kho đang giữ theo mã đơn, mã đã trả thì không giữ lại được nữa.
    private sealed class FakeServices : IOrderCatalog, ICouponClient, IPaymentClient, INotificationClient
    {
        public bool PaymentDown, ReserveTimesOut, ReleaseDown, CouponDown;
        public Func<Task>? DuringReserve;
        public HashSet<string> Held { get; } = [];
        public HashSet<string> Released { get; } = [];
        public HashSet<string> Coupons { get; } = [];
        public HashSet<long> Payments { get; } = [];
        private readonly Lock _gate = new();

        public Task<IReadOnlyList<CatalogProduct>> GetProductsAsync(IReadOnlyList<long> ids, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<CatalogProduct>>(ids.Select(id => new CatalogProduct(id, "Chuột", "chuot", null, 100, 50, null, [])).ToList());
        public async Task<OrderStockResult> ReserveAsync(string orderCode, IReadOnlyList<StockLine> items, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                if (Released.Contains(orderCode)) return new OrderStockResult(false, "đã trả");
                Held.Add(orderCode);
            }
            if (DuringReserve is not null) await DuringReserve();
            if (ReserveTimesOut) throw new TaskCanceledException("CatalogService trả lời chậm (test)");
            return new OrderStockResult(true, null);
        }
        public Task<OrderStockResult> ReleaseAsync(string orderCode, IReadOnlyList<StockLine> items, bool requireReserved, CancellationToken cancellationToken)
        {
            if (ReleaseDown) throw new HttpRequestException("CatalogService tắt (test)");
            Assert.NotEmpty(items);
            lock (_gate) { Released.Add(orderCode); Held.Remove(orderCode); }
            return Task.FromResult(new OrderStockResult(true, null));
        }
        public Task<CouponClaimResult> ClaimAsync(string code, decimal subtotal, string orderCode, CancellationToken cancellationToken)
        {
            lock (_gate) Coupons.Add(orderCode);
            return Task.FromResult(new CouponClaimResult { Success = true, Discount = 10, CouponId = 1 });
        }
        public Task<bool> ReleaseAsync(string orderCode, CancellationToken cancellationToken)
        {
            if (CouponDown) throw new HttpRequestException("CartService tắt (test)");
            lock (_gate) return Task.FromResult(Coupons.Remove(orderCode));
        }
        public Task<PaymentCreateResult> CreateAsync(long orderId, string gateway, decimal amount, CancellationToken cancellationToken)
        {
            if (PaymentDown) throw new HttpRequestException("PaymentService tắt (test)");
            lock (_gate) Payments.Add(orderId);
            return Task.FromResult(new PaymentCreateResult { Success = true });
        }
        public Task CancelForOrderAsync(long orderId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task MarkCollectedAsync(long orderId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task RefundForOrderAsync(long orderId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task SendAsync(IReadOnlyList<OrderNotification> items, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private static OrderSvc Service(OrderDbContext db, FakeServices fake) => new(db, fake, fake, fake, fake, NullLogger<OrderSvc>.Instance);
    private async Task<OrderOperationResult> PlaceAsync(FakeServices fake, string code = "D1", long userId = 7)
    {
        await using var db = Orders();
        return await Service(db, fake).CreateAsync(new CreateOrderRequest
        {
            OrderCode = code, UserId = userId, RecipientName = "An", RecipientPhone = "0900000000", DeliveryAddress = "1 Kim Mã", CouponCode = "NOEL",
            Items = [new() { ProductId = 3, ProductName = "Chuột", Quantity = 2, UnitPrice = 100 }]
        }, default);
    }
    private async Task<int> ReleaseAsync(FakeServices fake, int minutes = 0)
    {
        await using var db = Orders();
        return await Service(db, fake).ReleaseAbandonedAsync(TimeSpan.FromMinutes(minutes), default);
    }
    private void CreateOrders() { using var db = Orders(); db.Database.EnsureCreated(); }
    private T Read<T>(Func<OrderDbContext, T> query) { using var db = Orders(); return query(db); }

    [Fact]
    public async Task DatHangThanhCong_KhongConDongDoDang_KhongConCo()
    {
        CreateOrders();
        var fake = new FakeServices();
        Assert.True((await PlaceAsync(fake)).Success);
        Assert.Equal(0, Read(db => db.DonHangDangTaos.Count()));
        Assert.False(Read(db => db.DonHangs.Single().ChoHoanTatHuy));
        Assert.Single(fake.Payments);
        Assert.Equal(0, await ReleaseAsync(fake));
        Assert.Contains("D1", fake.Held);
        Assert.Contains("D1", fake.Coupons);
    }

    [Fact]
    public async Task OrderServiceTatGiuaChung_HangVaMaDuocTraLai()
    {
        CreateOrders();
        var fake = new FakeServices();
        fake.Held.Add("D1");
        fake.Coupons.Add("D1");
        using (var db = Orders())
        {
            db.DonHangDangTaos.Add(new DonHangDangTao { MaDonHang = "D1", HangDaGiu = """[{"ProductId":3,"Color":"Đen","Quantity":2}]""", CreatedAt = DateTime.Now.AddMinutes(-5) });
            db.DonHangDangTaos.Add(new DonHangDangTao { MaDonHang = "MOI", HangDaGiu = "[]", CreatedAt = DateTime.Now });
            db.SaveChanges();
        }
        Assert.Equal(1, await ReleaseAsync(fake, minutes: 2));
        Assert.Empty(fake.Held);
        Assert.Empty(fake.Coupons);
        Assert.Equal("MOI", Read(db => db.DonHangDangTaos.Single().MaDonHang)); // lần đặt đang chạy thì không đụng tới
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task DatHangThatBai_LucTraLaiServiceTat_DuocTraSau(bool catalogDown, bool cartDown)
    {
        CreateOrders();
        var fake = new FakeServices { ReserveTimesOut = true, ReleaseDown = catalogDown, CouponDown = cartDown };
        Assert.False((await PlaceAsync(fake)).Success);
        Assert.Equal(DonHangDangTao.CanTra, Read(db => db.DonHangDangTaos.Single().TrangThai));
        Assert.Equal(0, await ReleaseAsync(fake)); // vẫn tắt: giữ dòng sổ

        fake.ReleaseDown = fake.CouponDown = false;
        Assert.Equal(1, await ReleaseAsync(fake));
        Assert.Empty(fake.Held);
        Assert.Empty(fake.Coupons);
        Assert.Equal(0, Read(db => db.DonHangDangTaos.Count()));
    }

    [Fact]
    public async Task DongDoDangCuaDonDaCo_KhongTraHangCuaDonDo()
    {
        CreateOrders();
        var fake = new FakeServices();
        Assert.True((await PlaceAsync(fake)).Success);
        using (var db = Orders())
        {
            db.DonHangDangTaos.Add(new DonHangDangTao { MaDonHang = "D1", HangDaGiu = "[]", CreatedAt = DateTime.Now.AddHours(-1) });
            db.SaveChanges();
        }
        Assert.Equal(1, await ReleaseAsync(fake));
        Assert.Contains("D1", fake.Held);
        Assert.Contains("D1", fake.Coupons);
    }

    [Fact]
    public async Task TacVuNenDaTraHang_ThiKhongDuocTaoDonNua()
    {
        CreateOrders();
        var fake = new FakeServices();
        fake.DuringReserve = async () => Assert.Equal(1, await ReleaseAsync(fake, minutes: -1));
        Assert.False((await PlaceAsync(fake)).Success);
        Assert.Equal(0, Read(db => db.DonHangs.Count()));
        Assert.Equal(0, Read(db => db.ChiTietDonHangs.Count()));
        Assert.Empty(fake.Held);
        Assert.Empty(fake.Coupons);
    }

    [Fact]
    public async Task BamDat2LanCungMaDon_ChiRa1Don_HangKhongBiTra()
    {
        CreateOrders();
        var fake = new FakeServices { DuringReserve = () => Task.Delay(300) };
        var results = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => Task.Run(() => PlaceAsync(fake))));
        Assert.All(results, result => Assert.True(result.Success, result.Message));
        Assert.Single(results.Select(result => result.Order!.Id).Distinct());
        Assert.Equal(1, Read(db => db.DonHangs.Count()));
        Assert.Contains("D1", fake.Held);
        Assert.Equal(0, Read(db => db.DonHangDangTaos.Count()));
        Assert.False((await PlaceAsync(fake, userId: 8)).Success); // khách khác không được nhận đơn này
    }

    // ---------- Bản ghi thanh toán ----------
    [Fact]
    public async Task DatHangLucPaymentTat_BanGhiThanhToanDuocTaoLai_KeCaKhiAdminDaXacNhanDon()
    {
        CreateOrders();
        var fake = new FakeServices { PaymentDown = true };
        Assert.True((await PlaceAsync(fake)).Success);
        var id = Read(db => db.DonHangs.Single().Id);
        await using (var db = Orders())
            Assert.True((await new AdminOrderService(db).ChangeStatusAsync(id, "cho_xac_nhan", "dang_chuan_bi", default)).Success);
        Assert.True(Read(db => db.DonHangs.Single().ChoHoanTatHuy));

        fake.PaymentDown = false;
        await using (var db = Orders()) Assert.Equal(1, await Service(db, fake).RetryCancelCleanupAsync(TimeSpan.Zero, default));
        Assert.Contains(id, fake.Payments);
        Assert.False(Read(db => db.DonHangs.Single().ChoHoanTatHuy));
        Assert.Contains("D1", fake.Held); // đơn còn sống: không trả kho, không trả lượt mã
        Assert.Contains("D1", fake.Coupons);
    }

    [Fact]
    public async Task AdminHuyDon_GoiFinish_CoTatNgay()
    {
        CreateOrders();
        var fake = new FakeServices();
        Assert.True((await PlaceAsync(fake)).Success);
        var id = Read(db => db.DonHangs.Single().Id);
        await using (var db = Orders()) await new AdminOrderService(db).ChangeStatusAsync(id, "cho_xac_nhan", "da_huy", default);
        Assert.True(Read(db => db.DonHangs.Single().ChoHoanTatHuy));
        await using (var db = Orders()) Assert.True(await Service(db, fake).FinishPendingAsync(id, default));
        Assert.False(Read(db => db.DonHangs.Single().ChoHoanTatHuy));
        Assert.Empty(fake.Held);
        Assert.Empty(fake.Coupons);
    }

    // ---------- Giỏ hàng ----------
    private sealed class FakeCatalog : ICartCatalog
    {
        public Func<long, Task>? OnCall;
        public List<long> Calls { get; } = [];
        public async Task<CatalogProductDto?> GetCartProductAsync(long productId, CancellationToken cancellationToken)
        {
            Calls.Add(productId);
            if (OnCall is not null) await OnCall(productId);
            return new CatalogProductDto { Id = productId, Name = "SP" + productId, Slug = "sp" + productId, Price = 100, Stock = 10 };
        }
    }
    private static CartStoreService Store(CartDbContext db, ICartCatalog catalogClient) => new(db, new CartRules(catalogClient, db), catalogClient);

    [Fact]
    public async Task ChoCatalogTraLoi_KhongGiuKhoaGio_YeuCauKhacVanChay()
    {
        using (var db = Carts()) db.Database.EnsureCreated();
        await using var slow = Carts();
        var fake = new FakeCatalog();
        fake.OnCall = async id =>
        {
            Assert.Null(slow.Database.CurrentTransaction);
            if (id != 1) return;
            await using var other = Carts(); // cùng khách, bấm thêm sản phẩm khác trong lúc đang chờ
            Assert.True((await Store(other, fake).AddItemAsync("u-5", new StoredAddItemRequest(2), default)).Success);
        };
        var result = await Store(slow, fake).AddItemAsync("u-5", new StoredAddItemRequest(1), default);
        Assert.True(result.Success, result.Message);
        Assert.Equal(new long[] { 1, 2 }, result.Data!.Items.Select(item => item.ProductId).Order());
    }

    [Fact]
    public async Task DangLamMoiGio_YeuCauKhacThemSanPham_LayThemRoiLamLai_KhongMatHang()
    {
        using (var db = Carts()) db.Database.EnsureCreated();
        var plain = new FakeCatalog();
        await using (var db = Carts()) await Store(db, plain).AddItemAsync("u-5", new StoredAddItemRequest(1, 3), default);
        var added = false;
        var fake = new FakeCatalog
        {
            OnCall = async _ =>
            {
                if (added) return;
                added = true;
                await using var other = Carts();
                await Store(other, plain).AddItemAsync("u-5", new StoredAddItemRequest(2), default);
            }
        };
        await using (var db = Carts()) Assert.True((await Store(db, fake).RefreshAsync("u-5", default)).Success);
        Assert.Equal(new long[] { 1, 2 }, fake.Calls);
        await using var check = Carts();
        Assert.Equal([(1L, 3), (2L, 1)], check.GioHangItems.OrderBy(x => x.SanPhamId).AsEnumerable().Select(x => (x.SanPhamId, x.SoLuong)));
    }

    // ---------- Màu sản phẩm ----------
    private long[] SeedColors(params string[] names)
    {
        using var db = Catalog();
        db.Database.EnsureCreated();
        db.DanhMucs.Add(new CategoryRow { Id = 1, Ten = "Chuột", Slug = "chuot" });
        db.SanPhams.Add(new ProductRow { Id = 1, DanhMucId = 1, Ten = "Chuột A", Slug = "a", GiaBan = 100, SoLuongTon = 10 });
        foreach (var name in names) db.BienTheSanPhams.Add(new() { SanPhamId = 1, TenBienThe = name, SoLuongTon = 5 });
        db.SaveChanges();
        return db.BienTheSanPhams.OrderBy(x => x.Id).Select(x => x.Id).ToArray();
    }
    private async Task<AdminSaveResult> SaveColorsAsync(params (long? Id, string Name, int Stock)[] colors)
    {
        await using var db = Catalog();
        return await new AdminCatalogService(db).SaveProductAsync(1, new AdminProductSaveRequest
        {
            Product = new ProductRow { DanhMucId = 1, Ten = "Chuột A", Slug = "a", GiaBan = 100, SoLuongTon = 10 },
            Variants = colors.Select(color => new AdminVariantInput { Id = color.Id, TenBienThe = color.Name, SoLuongTon = color.Stock, IsActive = true }).ToList()
        }, default);
    }
    private string Colors() { using var db = Catalog(); return string.Join(",", db.BienTheSanPhams.OrderBy(x => x.Id).AsEnumerable().Select(x => $"{x.TenBienThe}:{x.SoLuongTon}")); }

    [Fact]
    public async Task DoiChoTen2Mau_VaXoaRoiThemLaiCungTen_VanLuuDuoc()
    {
        var ids = SeedColors("Đen", "Trắng", "Hồng");
        Assert.True((await SaveColorsAsync((ids[0], "Trắng", 1), (ids[1], "Đen", 2), (null, "Hồng", 3))).Success);
        Assert.Equal("Trắng:1,Đen:2,Hồng:3", Colors());
        Assert.True((await SaveColorsAsync((ids[0], "TRẮNG", 1), (ids[1], "Đen", 2))).Success); // chỉ đổi chữ hoa
        Assert.Equal("TRẮNG:1,Đen:2", Colors());
    }

    [Fact]
    public async Task MauTrungTen_BiTuChoi_DatabaseCungChan()
    {
        var ids = SeedColors("Đen");
        Assert.False((await SaveColorsAsync((ids[0], "Đen", 1), (null, "đen ", 2))).Success);
        Assert.Equal("Đen:5", Colors());
        await using var db = Catalog();
        db.BienTheSanPhams.Add(new() { SanPhamId = 1, TenBienThe = "Đen" });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task HaiAdminLanLuotThemMotMau_KhongRa2Dong()
    {
        var ids = SeedColors("Đen");
        Assert.True((await SaveColorsAsync((ids[0], "Đen", 1), (null, "Trắng", 2))).Success);
        // Người thứ hai mở trang trước đó nên form không biết có "Trắng". Màu này bị xóa rồi thêm lại, không sinh ra 2 dòng.
        Assert.True((await SaveColorsAsync((ids[0], "Đen", 1), (null, "Trắng", 7))).Success);
        Assert.Equal("Đen:1,Trắng:7", Colors());
    }

    // ---------- Mã OTP ----------
    private sealed class Mailbox : UserMail
    {
        public string Otp = "";
        public Task SendAsync(string toEmail, string subject, string htmlBody, CancellationToken cancellationToken)
        {
            Otp = System.Text.RegularExpressions.Regex.Match(htmlBody, @">(\d{6})<").Groups[1].Value;
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task MaOtp_KhongLuuDangDocDuoc_VanDatLaiMatKhauDuoc()
    {
        using (var db = Users())
        {
            db.Database.EnsureCreated();
            db.TaiKhoans.Add(new UserRow { HoTen = "An", Email = "an@gmail.com", MatKhau = "x", IsActive = true });
            db.SaveChanges();
        }
        var mail = new Mailbox();
        async Task<UserOperationResult> Reset(string otp)
        {
            await using var db = Users();
            return await new UserSvc(db, mail, null!, NullLogger<UserSvc>.Instance).ResetPasswordAsync(
                new ResetPasswordRequest { Email = "an@gmail.com", Otp = otp, NewPassword = "Matkhau@123" }, default);
        }
        await using (var db = Users())
            await new UserSvc(db, mail, null!, NullLogger<UserSvc>.Instance).ForgotPasswordAsync(new ForgotPasswordRequest { Email = "an@gmail.com" }, default);

        string stored;
        using (var db = Users()) stored = db.PasswordResetTokens.Single().Token;
        Assert.Equal(6, mail.Otp.Length);
        Assert.DoesNotContain(mail.Otp, stored);
        Assert.True(stored.Length <= 200);
        Assert.False((await Reset(stored)).Success); // có chuỗi trong database cũng không dùng thay mã được
        Assert.False((await Reset(mail.Otp == "123456" ? "654321" : "123456")).Success);
        using (var db = Users()) Assert.Equal(2, db.PasswordResetTokens.Single().Attempts);
        Assert.True((await Reset(mail.Otp)).Success);
        Assert.False((await Reset(mail.Otp)).Success); // mã chỉ dùng 1 lần

        // Mã chữ thường do bản code cũ lưu: coi như sai, không báo lỗi 500.
        using (var db = Users())
        {
            db.PasswordResetTokens.Add(new() { TaiKhoanId = db.TaiKhoans.Single().Id, Token = "111111", ExpiresAt = DateTime.Now.AddMinutes(5), CreatedAt = DateTime.Now });
            db.SaveChanges();
        }
        Assert.False((await Reset("111111")).Success);
    }

    public void Dispose()
    {
        try { File.Delete(_file); } catch (IOException) { }
    }
}
