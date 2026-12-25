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
