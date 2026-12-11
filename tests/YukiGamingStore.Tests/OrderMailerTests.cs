using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using YukiGamingStore.Helpers;
using YukiGamingStore.Models;

namespace YukiGamingStore.Tests;

// Email báo đơn hàng: gửi đúng người, đúng nội dung, không gửi 2 lần, bỏ qua địa chỉ thử nghiệm (.test).
public class OrderMailerTests
{
    private sealed class FakeSender : IEmailSender
    {
        public readonly List<(string To, string Subject, string Body)> Sent = [];
        public Task<EmailSendResult> SendAsync(string toEmail, string subject, string htmlBody, CancellationToken cancellationToken)
        {
            lock (Sent) Sent.Add((toEmail, subject, htmlBody));
            return Task.FromResult(EmailSendResult.Delivered);
        }
    }

    // OrderMailer lấy đơn qua API quản trị của OrderService (database riêng). Test giả lập API đó:
    // GET api/orders/admin/by-code/{ma} trả đơn (kèm dòng hàng) đọc từ database thử.
    private sealed class FakeOrderApi(TestDatabase database) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var code = Uri.UnescapeDataString(request.RequestUri!.AbsolutePath.Split('/').Last());
            await using var db = database.CreateContext();
            var order = await db.DonHangs.AsNoTracking().Include(d => d.ChiTiets).FirstOrDefaultAsync(d => d.MaDonHang == code, cancellationToken);
            if (order == null) return new HttpResponseMessage(System.Net.HttpStatusCode.NotFound);
            var options = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)
            {
                ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles
            };
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = System.Net.Http.Json.JsonContent.Create(order, options: options)
            };
        }
    }

    private static (OrderMailer Mailer, FakeSender Sender) Create(TestDatabase database)
    {
        var services = new ServiceCollection();
        services.AddScoped(_ => database.CreateContext());
        services.AddScoped(_ => new YukiGamingStore.Integrations.Admin.AdminOrderApiClient(
            new HttpClient(new FakeOrderApi(database)) { BaseAddress = new Uri("http://order.test/") }));
        var provider = services.BuildServiceProvider();
        var sender = new FakeSender();
        var mailer = new OrderMailer(provider.GetRequiredService<IServiceScopeFactory>(), sender,
            new MemoryCache(new MemoryCacheOptions()), new HttpContextAccessor(), NullLogger<OrderMailer>.Instance);
        return (mailer, sender);
    }

    private static void Seed(TestDatabase database, string code, string? email)
    {
        using var db = database.CreateContext();
        var order = new DonHang
        {
            MaDonHang = code, TenNguoiNhan = "Khách <b>A</b>", SdtNguoiNhan = "0900000000", EmailNguoiNhan = email,
            DiaChiGiaoHang = "1 Lê Lợi", PhuongXa = "Phường Sài Gòn", TinhThanh = "Thành phố Hồ Chí Minh",
            TamTinh = 186000, PhiShip = 30000, TongTien = 216000, PhuongThucThanhToan = "cod", CreatedAt = DateTime.Now,
        };
        order.ChiTiets.Add(new ChiTietDonHang { TenSanPham = "Feet chuột", SoLuong = 1, DonGia = 186000, ThanhTien = 186000 });
        db.DonHangs.Add(order);
        db.SaveChanges();
    }

    private static async Task WaitFor(FakeSender sender, int count)
    {
        for (var i = 0; i < 50 && sender.Sent.Count < count; i++) await Task.Delay(50);
        await Task.Delay(150); // cho chắc không có thư thừa gửi trễ
    }

    [Fact]
    public async Task DatHang_GuiMotThu_DungNguoiNhan_VaMaHoaHtml()
    {
        using var database = TestDatabase.TempFile();
        Seed(database, "SKT1", "khach@gmail.com");
        var (mailer, sender) = Create(database);

        mailer.Queue("SKT1", OrderMailKind.Placed);
        mailer.Queue("SKT1", OrderMailKind.Placed); // bấm đặt 2 lần
        await WaitFor(sender, 1);

        var mail = Assert.Single(sender.Sent);
        var text = System.Net.WebUtility.HtmlDecode(mail.Body); // chữ có dấu được mã hóa dạng &#224; trong HTML
        Assert.Equal("khach@gmail.com", mail.To);
        Assert.Contains("SKT1", mail.Subject);
        Assert.Contains("Feet chuột", text);
        Assert.Contains("Phường Sài Gòn", text);
        Assert.DoesNotContain("<b>A</b>", mail.Body);
    }

    [Fact]
    public async Task DoiTrangThai_MoiTrangThaiMotThu()
    {
        using var database = TestDatabase.TempFile();
        Seed(database, "SKT2", "khach@gmail.com");
        var (mailer, sender) = Create(database);

        mailer.Queue("SKT2", OrderMailKind.StatusChanged, "dang_giao");
        mailer.Queue("SKT2", OrderMailKind.StatusChanged, "da_giao");
        mailer.Queue("SKT2", OrderMailKind.StatusChanged, "da_giao");
        await WaitFor(sender, 2);

        Assert.Equal(2, sender.Sent.Count);
        Assert.Contains(sender.Sent, m => m.Subject.Contains("Đang giao"));
        Assert.Contains(sender.Sent, m => m.Subject.Contains("Đã giao"));
    }

    [Theory]
    [InlineData("khach@skt.test")]
    [InlineData("ai@example.com")]
    [InlineData(null)]
    public async Task EmailThuNghiemHoacTrong_KhongGui(string? email)
    {
        using var database = TestDatabase.TempFile();
        Seed(database, "SKT3", email);
        var (mailer, sender) = Create(database);

        mailer.Queue("SKT3", OrderMailKind.Placed);
        await WaitFor(sender, 1);

        Assert.Empty(sender.Sent);
    }
}
