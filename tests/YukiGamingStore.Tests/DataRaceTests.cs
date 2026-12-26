// 2 yêu cầu chạy cùng lúc cùng vượt qua bước "đã có chưa?" rồi cùng ghi. Chạy trên SQLite tạm, không đụng SQL Server.
extern alias user;
extern alias cart;
extern alias payment;
extern alias catalog;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using cart::YukiGamingStore.CartService.Data;
using cart::YukiGamingStore.CartService.DTOs;
using cart::YukiGamingStore.CartService.Models;
using cart::YukiGamingStore.CartService.Services;
using catalog::YukiGamingStore.CatalogService.Data;
using catalog::YukiGamingStore.CatalogService.Services;
using payment::YukiGamingStore.PaymentService.Data;
using payment::YukiGamingStore.PaymentService.DTOs;
using user::YukiGamingStore.UserService.Data;
using user::YukiGamingStore.UserService.DTOs;
using PaymentRow = payment::YukiGamingStore.PaymentService.Models.ThanhToan;
using PaymentSvc = payment::YukiGamingStore.PaymentService.Services.PaymentService;
using UserRow = user::YukiGamingStore.UserService.Models.TaiKhoan;
using UserSvc = user::YukiGamingStore.UserService.Services.UserService;

namespace YukiGamingStore.Tests;

public sealed class DataRaceTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"race_{Guid.NewGuid():N}.db");

    // "Yêu cầu kia" chen vào đúng lúc: sau khi yêu cầu này đã kiểm tra xong và trước khi nó ghi.
    private sealed class BeforeSave(Action other) : SaveChangesInterceptor
    {
        private bool _done;
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData data,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (!_done) { _done = true; other(); }
            return ValueTask.FromResult(result);
        }
    }

    private DbContextOptions<T> Options<T>(Action? other = null) where T : DbContext
    {
        var builder = new DbContextOptionsBuilder<T>().UseSqlite($"Data Source={_file};Pooling=False;Default Timeout=60");
        if (other != null) builder.AddInterceptors(new BeforeSave(other));
        return builder.Options;
    }

    private UserDbContext Users(Action? other = null) => new(Options<UserDbContext>(other));
    private CartDbContext Cart(Action? other = null) => new(Options<CartDbContext>(other));
    private CatalogDbContext Catalog(Action? other = null) => new(Options<CatalogDbContext>(other));
    private static UserSvc Service(UserDbContext db) => new(db, null!, null!, NullLogger<UserSvc>.Instance);
    private void AddUser(string email, DateTime? deleted = null)
    {
        using var db = Users();
        db.TaiKhoans.Add(new UserRow { HoTen = "Khách", Email = email, MatKhau = "x", DeletedAt = deleted });
        db.SaveChanges();
    }

    private static RegisterRequest Register(string email) => new() { FullName = "Nguyễn An", Email = email, Password = "Matkhau@123" };

    [Fact]
    public async Task BamDangKy5LanCungLuc_ChiTao1TaiKhoan()
    {
        using (var db = Users()) db.Database.EnsureCreated();
        var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Task.Run(async () =>
        {
            await using var db = Users();
            return await Service(db).RegisterAsync(Register("an@gmail.com"), default);
        })));

        using var check = Users();
        Assert.Equal(1, check.TaiKhoans.Count(x => x.Email == "an@gmail.com"));
        Assert.Equal(1, results.Count(x => x.Success));
        Assert.All(results.Where(x => !x.Success), x => Assert.Equal("Email này đã được đăng ký.", x.Message));
    }

    [Fact]
    public async Task DangNhapGoogle2LanCungLuc_DungChung1TaiKhoan()
    {
        using (var db = Users()) db.Database.EnsureCreated();
        await using var second = Users(() => AddUser("gg@gmail.com"));
        var result = await Service(second).SocialLoginAsync(new SocialLoginRequest { Email = "gg@gmail.com", FullName = "GG" }, default);

        Assert.True(result.Success);
        using var check = Users();
        Assert.Equal(check.TaiKhoans.Single(x => x.Email == "gg@gmail.com").Id, result.User!.Id);
    }

    [Fact]
    public async Task DoiEmailTrungNguoiVuaDangKy_BaoLoiDeHieu()
    {
        using (var db = Users()) db.Database.EnsureCreated();
        AddUser("cu@gmail.com");
        long id;
        using (var db = Users()) id = db.TaiKhoans.Single().Id;
        await using var mine = Users(() => AddUser("moi@gmail.com"));
        var result = await Service(mine).UpdateProfileAsync(id, new UpdateProfileRequest { FullName = "Nguyễn An", Email = "moi@gmail.com" }, default);

        Assert.False(result.Success);
        Assert.Equal("email", result.Field);
        using var check = Users();
        Assert.Equal("cu@gmail.com", check.TaiKhoans.Single(x => x.Id == id).Email);
    }

    [Fact]
    public async Task EmailCuaTaiKhoanDaXoa_AdminVanTaoLaiDuoc()
    {
        using (var db = Users()) db.Database.EnsureCreated();
        AddUser("xoa@gmail.com", DateTime.Now);
        await using var admin = Users();
        var result = await Service(admin).AdminCreateAsync(new AdminCreateUserRequest
            { FullName = "Nguyễn An", Email = "xoa@gmail.com", Password = "Matkhau@123", Role = "customer" }, default);
        Assert.True(result.Success, result.Message);
    }

    [Fact]
    public async Task EmailCuaTaiKhoanDaXoa_KhachTuDangKyLaiDuoc()
    {
        using (var db = Users()) db.Database.EnsureCreated();
        AddUser("xoa@gmail.com", DateTime.Now);
        await using var guest = Users();
        Assert.False(await Service(guest).EmailExistsAsync("xoa@gmail.com", null, default)); // bước gửi OTP của WebMvc
        var result = await Service(guest).RegisterAsync(Register("xoa@gmail.com"), default);

        Assert.True(result.Success, result.Message);
        Assert.True(await Service(guest).EmailExistsAsync("xoa@gmail.com", null, default));
        using var check = Users();
        Assert.Equal(1, check.TaiKhoans.Count(x => x.Email == "xoa@gmail.com" && x.DeletedAt == null));
        Assert.Equal(1, check.TaiKhoans.Count(x => x.Email == "xoa@gmail.com" && x.DeletedAt != null)); // tài khoản cũ giữ nguyên
    }

    [Fact]
    public async Task TaoMaGiamGiaTrungCungLuc_ChiCo1Ma()
    {
        using (var db = Cart()) db.Database.EnsureCreated();
        await using var second = Cart(() =>
        {
            using var first = Cart();
            first.MaGiamGias.Add(new MaGiamGia { MaCode = "NOEL", Loai = "phan_tram", GiaTri = 10 });
            first.SaveChanges();
        });
        var result = await new CouponService(second).CreateAsync(
            new SaveCouponRequest { MaCode = "noel", Loai = "phan_tram", GiaTri = 20 }, default);

        Assert.False(result.Success);
        Assert.Equal("Mã NOEL đã tồn tại.", result.Message);
        using var check = Cart();
        Assert.Equal(1, check.MaGiamGias.Count());
    }

    private sealed class BeforeTransaction(Action other) : DbTransactionInterceptor
    {
        private bool _done;
        public override ValueTask<InterceptionResult<System.Data.Common.DbTransaction>> TransactionStartingAsync(System.Data.Common.DbConnection connection,
            TransactionStartingEventData eventData, InterceptionResult<System.Data.Common.DbTransaction> result, CancellationToken cancellationToken = default)
        {
            if (!_done) { _done = true; other(); }
            return ValueTask.FromResult(result);
        }
    }

    [Fact]
    public async Task DatLaiDonDaTraMa_2YeuCauCungLuc_ChiTinh1Luot()
    {
        using (var db = Cart())
        {
            db.Database.EnsureCreated();
            db.MaGiamGias.Add(new MaGiamGia { MaCode = "NOEL", Loai = "phan_tram", GiaTri = 10, TrangThai = true });
            db.SaveChanges();
        }
        var claim = new ClaimCouponRequest { Code = "NOEL", OrderCode = "DH1", Subtotal = 100_000 };
        await using (var db = Cart()) Assert.True((await new CouponService(db).ClaimAsync(claim, default)).Success);
        await using (var db = Cart()) await new CouponService(db).ReleaseAsync("DH1", default);

        var options = new DbContextOptionsBuilder<CartDbContext>(Options<CartDbContext>()).AddInterceptors(new BeforeTransaction(() =>
        {
            using var other = Cart();
            Assert.True(new CouponService(other).ClaimAsync(claim, default).GetAwaiter().GetResult().Success);
        })).Options;
        await using (var db = new CartDbContext(options)) Assert.True((await new CouponService(db).ClaimAsync(claim, default)).Success);

        using var check = Cart();
        Assert.Equal(1, check.MaGiamGias.Single().SoLanDaDung);
        Assert.Null(check.LuotDungMaGiamGias.Single().ReleasedAt);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AdminTatHoacXoaMaDungLucDatHang_KhongGiuDuocLuot(bool deleted)
    {
        using (var db = Cart())
        {
            db.Database.EnsureCreated();
            db.MaGiamGias.Add(new MaGiamGia { MaCode = "TAT", Loai = "phan_tram", GiaTri = 10, TrangThai = true });
            db.SaveChanges();
        }
        // Khách đã qua bước kiểm tra mã, admin mới tắt/xóa mã.
        var options = new DbContextOptionsBuilder<CartDbContext>(Options<CartDbContext>()).AddInterceptors(new BeforeTransaction(() =>
        {
            using var admin = Cart();
            if (deleted) admin.MaGiamGias.ExecuteUpdate(s => s.SetProperty(x => x.DeletedAt, DateTime.Now));
            else admin.MaGiamGias.ExecuteUpdate(s => s.SetProperty(x => x.TrangThai, false));
        })).Options;
        await using (var db = new CartDbContext(options))
        {
            var result = await new CouponService(db).ClaimAsync(new ClaimCouponRequest { Code = "TAT", OrderCode = "DH9", Subtotal = 100_000 }, default);
            Assert.False(result.Success);
            Assert.Equal("Mã giảm giá không hợp lệ.", result.Message);
        }
        using var check = Cart();
        Assert.Equal(0, check.MaGiamGias.Single().SoLanDaDung);
        Assert.Empty(check.LuotDungMaGiamGias);
    }

    // Khóa ngoại trong database (db/31), không qua code lưu sản phẩm: xóa ảnh bằng cách nào thì màu cũng không trỏ vào ảnh đã mất.
    [Fact]
    public async Task XoaAnh_MauTuBoLienKet()
    {
        await using var db = Catalog();
        db.Database.EnsureCreated();
        db.DanhMucs.Add(new() { Id = 1, Ten = "Chuột", Slug = "chuot" });
        db.SanPhams.Add(new() { DanhMucId = 1, Ten = "A", Slug = "a", GiaBan = 100, HinhAnhs = [new() { DuongDan = "a1.jpg" }] });
        db.SaveChanges();
        db.BienTheSanPhams.Add(new() { SanPhamId = db.SanPhams.Single().Id, TenBienThe = "Đen", HinhAnhId = db.HinhAnhSanPhams.Single().Id, IsActive = true });
        db.SaveChanges();
        db.ChangeTracker.Clear();
        await db.HinhAnhSanPhams.ExecuteDeleteAsync();
        Assert.Null(db.BienTheSanPhams.AsNoTracking().Single().HinhAnhId);
    }

    [Fact]
    public async Task HaiDonGiuCungMaGiaoDich_ChiMotDonGiuDuoc()
    {
        PaymentDbContext New() => new(Options<PaymentDbContext>());
        using (var db = New())
        {
            db.Database.EnsureCreated();
            for (var order = 1; order <= 8; order++)
                db.ThanhToans.Add(new PaymentRow { DonHangId = order, SoTien = 100, CongThanhToan = "qr" });
            db.SaveChanges();
        }
        var results = await Task.WhenAll(Enumerable.Range(1, 8).Select(id => Task.Run(async () =>
        {
            await using var db = New();
            return await new PaymentSvc(db).ReserveTransactionAsync(id, "FT001", default);
        })));
        Assert.Equal(1, results.Count(x => x.Success));
        using var check = New();
        Assert.Equal("pending", check.ThanhToans.Single(x => x.MaGiaoDich == "FT001").TrangThai); // chỉ giữ mã, chưa ghi thành công
    }

    [Fact]
    public async Task TaoDanhMucTrungSlugCungLuc_ChiCo1DanhMuc()
    {
        using (var db = Catalog()) db.Database.EnsureCreated();
        await using var second = Catalog(() =>
        {
            using var first = Catalog();
            first.DanhMucs.Add(new() { Ten = "Chuột", Slug = "chuot" });
            first.SaveChanges();
        });
        var result = await new AdminCatalogService(second).SaveCategoryAsync(null, new AdminCategorySaveRequest("Chuột 2", "chuot", null, 1), default);

        Assert.False(result.Success);
        using var check = Catalog();
        Assert.Equal(1, check.DanhMucs.Count(x => x.Slug == "chuot"));
    }

    [Fact]
    public async Task TaoHang2ndTrungSlugCungLuc_BaoLoiDeHieu()
    {
        using (var db = Catalog()) db.Database.EnsureCreated();
        await using var second = Catalog(() =>
        {
            using var first = Catalog();
            first.SanPham2nds.Add(new() { Ten = "Chuột cũ", Slug = "chuot-cu", GiaBan = 100 });
            first.SaveChanges();
        });
        var result = await new AdminCatalogService(second).SaveSecondHandAsync(null,
            new() { Ten = "Chuột cũ 2", Slug = "chuot-cu", GiaBan = 200 }, default);

        Assert.False(result.Success);
        Assert.Contains("chuot-cu", result.Message);
        using var check = Catalog();
        Assert.Equal("Chuột cũ", check.SanPham2nds.Single().Ten);
    }

    [Fact]
    public async Task LuuMau_AnhDaXoaHoacCuaSanPhamKhac_ThiBoLienKetAnh()
    {
        long id, removed, kept, foreign;
        using (var db = Catalog())
        {
            db.Database.EnsureCreated();
            db.DanhMucs.Add(new() { Id = 1, Ten = "Chuột", Slug = "chuot" });
            db.SanPhams.Add(new() { DanhMucId = 1, Ten = "A", Slug = "a", GiaBan = 100, SoLuongTon = 5,
                HinhAnhs = [new() { DuongDan = "a1.jpg", IsMain = true, ThuTu = 1 }, new() { DuongDan = "a2.jpg", ThuTu = 2 }] });
            db.SanPhams.Add(new() { DanhMucId = 1, Ten = "B", Slug = "b", GiaBan = 100, HinhAnhs = [new() { DuongDan = "b1.jpg" }] });
            db.SaveChanges();
            id = db.SanPhams.Single(x => x.Slug == "a").Id;
            removed = db.HinhAnhSanPhams.Single(x => x.DuongDan == "a1.jpg").Id;
            kept = db.HinhAnhSanPhams.Single(x => x.DuongDan == "a2.jpg").Id;
            foreign = db.HinhAnhSanPhams.Single(x => x.DuongDan == "b1.jpg").Id;
        }
        await using (var db = Catalog())
        {
            var result = await new AdminCatalogService(db).SaveProductAsync(id, new AdminProductSaveRequest
            {
                Product = new() { DanhMucId = 1, Ten = "A", Slug = "a", GiaBan = 100, SoLuongTon = 5 },
                RemoveImageIds = [removed],
                Variants =
                [
                    new() { TenBienThe = "Đen", HinhAnhId = removed, SoLuongTon = 1 },
                    new() { TenBienThe = "Trắng", HinhAnhId = foreign, SoLuongTon = 2 },
                    new() { TenBienThe = "Hồng", HinhAnhId = kept, SoLuongTon = 2 }
                ]
            }, default);
            Assert.True(result.Success, result.Message);
        }
        using var check = Catalog();
        Assert.Null(check.BienTheSanPhams.Single(x => x.TenBienThe == "Đen").HinhAnhId);
        Assert.Null(check.BienTheSanPhams.Single(x => x.TenBienThe == "Trắng").HinhAnhId);
        Assert.Equal(kept, check.BienTheSanPhams.Single(x => x.TenBienThe == "Hồng").HinhAnhId);
    }

    [Fact]
    public async Task MotMaGiaoDich_KhongGhiDuocCho2Don()
    {
        PaymentDbContext New() => new(Options<PaymentDbContext>());
        using (var db = New())
        {
            db.Database.EnsureCreated();
            for (var order = 1; order <= 8; order++)
                db.ThanhToans.Add(new PaymentRow { DonHangId = order, SoTien = 100, CongThanhToan = "qr" });
            db.SaveChanges();
        }
        var results = await Task.WhenAll(Enumerable.Range(1, 8).Select(id => Task.Run(async () =>
        {
            await using var db = New();
            return await new PaymentSvc(db).UpdateStatusAsync(id, new UpdatePaymentStatusRequest { Status = "success", TransactionCode = "FT001" }, default);
        })));

        Assert.Equal(1, results.Count(x => x.Success));
        using var check = New();
        Assert.Equal(1, check.ThanhToans.Count(x => x.MaGiaoDich == "FT001"));
    }

    public void Dispose()
    {
        try { File.Delete(_file); } catch (IOException) { }
    }
}
