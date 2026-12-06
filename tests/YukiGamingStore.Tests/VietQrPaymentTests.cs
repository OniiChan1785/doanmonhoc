using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using YukiGamingStore.Helpers;
using YukiGamingStore.Integrations.Payments;
using YukiGamingStore.Models;
using YukiGamingStore.Shared;

namespace YukiGamingStore.Tests;

// Thanh toán VietQR: chuỗi QR, chữ ký webhook, đọc payload và ghi nhận thanh toán.
public class VietQrPaymentTests
{
    private const string Code = "SKT261130101112345678";

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    // ---------- Chuỗi QR ----------

    [Fact]
    public void Crc16_KhopGiaTriChuan() => Assert.Equal("29B1", VietQr.Crc16("123456789"));

    [Fact]
    public void BuildPayload_DungChuanVietQr()
    {
        var options = new VietQrOptions { BankBin = "970403", AccountNumber = "0011012345678" };
        var payload = VietQr.BuildPayload(options, 1250000.00m, VietQr.TransferContent(Code));

        Assert.StartsWith("00020101021238570010A00000072701270006970403011300110123456780208QRIBFTTA", payload);
        Assert.Contains("530370454071250000" + "5802VN", payload);
        Assert.Contains("62270823DH" + Code, payload);
        Assert.Equal(VietQr.Crc16(payload[..^4]), payload[^4..]);
    }

    [Fact]
    public void BuildPayload_ChuaCauHinhTaiKhoan_BiTuChoi() =>
        Assert.Throws<InvalidOperationException>(() => VietQr.BuildPayload(new VietQrOptions(), 1000, "DH1"));

    [Theory]
    [InlineData("DHSKT261130101112345678", Code)]
    [InlineData("MBVCB.6543.dhskt261130101112345678-CT tu 0011 toi 0022", Code)]
    [InlineData("DHSKTDEMO0007", "SKTDEMO0007")]
    [InlineData("chuyen tien an trua", null)]
    [InlineData(null, null)]
    public void FindOrderCode_DocDuocMaDon(string? content, string? expected) =>
        Assert.Equal(expected, VietQr.FindOrderCode(content));

    [Fact]
    public void NoiDungChuyenKhoan_KhongQua25KyTu() =>
        Assert.True(VietQr.TransferContent(OrderCode.New(DateTime.Now)).Length <= 25);

    // ---------- Chữ ký và chế độ giả lập ----------

    [Fact]
    public void Webhook_ChiNhanChuKyHoacKhoaDung()
    {
        var options = new VietQrOptions { WebhookSecret = "bi-mat-test", SepayApiKey = "khoa-test" };
        var body = Bytes("{\"amount\":1}");
        var signature = VietQr.Sign(body, "bi-mat-test");

        Assert.True(VietQr.IsAuthorized(options, body, signature, null));
        Assert.True(VietQr.IsAuthorized(options, body, null, "Apikey khoa-test"));
        Assert.False(VietQr.IsAuthorized(options, Bytes("{\"amount\":2}"), signature, null)); // body bị sửa
        Assert.False(VietQr.IsAuthorized(options, body, "sai", "Apikey sai"));
        Assert.False(VietQr.IsAuthorized(options, body, null, null));
        // Chưa cấu hình khóa thì không ai gọi được, kể cả ký bằng khóa rỗng.
        Assert.False(VietQr.IsAuthorized(new VietQrOptions(), body, VietQr.Sign(body, ""), "Apikey "));
    }

    [Theory]
    [InlineData(true, "", "", true)]
    [InlineData(false, "", "", true)]               // web demo chưa nối gì: vẫn giả lập được
    [InlineData(false, "970403", "", false)]        // đã có tài khoản thật
    [InlineData(false, "", "khoa", false)]          // đã có webhook thật
    [InlineData(true, "970403", "khoa", true)]
    public void GiaLap_TuTat_KhiNoiThatNgoaiDevelopment(bool development, string bin, string key, bool expected)
    {
        var options = new VietQrOptions { BankBin = bin, AccountNumber = bin == "" ? "" : "0011012345678", SepayApiKey = key };
        Assert.Equal(expected, options.AllowsSimulation(development));
    }

    // ---------- Đọc payload ----------

    [Fact]
    public void Parse_PayloadThuong()
    {
        var notice = PaymentWebhook.Parse(Bytes($"{{\"orderCode\":\"{Code}\",\"amount\":150000,\"transactionCode\":\"FT1\"}}"));
        Assert.Equal(new PaymentNotice(Code, 150000, "FT1", true), notice);
    }

    [Fact]
    public void Parse_PayloadSePay()
    {
        var notice = PaymentWebhook.Parse(Bytes($"{{\"id\":92704,\"content\":\"abc DH{Code} xyz\",\"transferType\":\"in\",\"transferAmount\":150000}}"));
        Assert.Equal(new PaymentNotice(Code, 150000, "SEPAY92704", true), notice);
    }

    [Fact]
    public void Parse_SePayTienRa_KhongPhaiThanhToan() =>
        Assert.False(PaymentWebhook.Parse(Bytes($"{{\"id\":1,\"content\":\"DH{Code}\",\"transferType\":\"out\",\"transferAmount\":5}}"))!.IsIncoming);

    [Theory]
    [InlineData("")]
    [InlineData("khong phai json")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"orderCode\":\"SKT1\",\"amount\":-5,\"transactionCode\":\"a\"}")]
    [InlineData("{\"orderCode\":\"SKT1\",\"amount\":5}")]
    [InlineData("{\"amount\":5,\"transactionCode\":\"a\"}")]
    public void Parse_DuLieuSai_TraVeNull(string body) => Assert.Null(PaymentWebhook.Parse(Bytes(body)));

    // ---------- Ghi nhận thanh toán ----------

    // PaymentService không phản hồi -> đi nhánh dự phòng ghi thẳng DB.
    private sealed class UnavailablePaymentApi : IPaymentApiClient
    {
        public Task<PaymentApiModel?> GetByOrderAsync(long orderId, CancellationToken cancellationToken) => throw new HttpRequestException("test");
        public Task<PaymentApiResult> UpdateStatusAsync(long paymentId, string status, string? transactionCode, string? callbackData,
            CancellationToken cancellationToken) => throw new HttpRequestException("test");
    }

    private static long SeedOrder(TestDatabase database, string code = Code, string method = "qr", string orderStatus = "cho_xac_nhan", string paymentStatus = "pending")
    {
        using var db = database.CreateContext();
        var order = new DonHang
        {
            MaDonHang = code, TenNguoiNhan = "Khách", SdtNguoiNhan = "0900000000", DiaChiGiaoHang = "1 Kim Mã",
            TongTien = 150000, PhuongThucThanhToan = method, TrangThaiDonHang = orderStatus, CreatedAt = DateTime.Now,
        };
        order.ThanhToan = new ThanhToan { CongThanhToan = method, SoTien = 150000, TrangThai = paymentStatus };
        db.DonHangs.Add(order);
        db.SaveChanges();
        return order.Id;
    }

    private static async Task<QrPaymentResult> Confirm(TestDatabase database, decimal amount = 150000, string transaction = "FT1",
        string code = Code, bool simulated = false)
    {
        await using var db = database.CreateContext();
        var processor = new QrPaymentProcessor(db, new UnavailablePaymentApi(), NullLogger<QrPaymentProcessor>.Instance);
        return await processor.ConfirmAsync(VietQr.Compact(code), amount, transaction, "{}", simulated, CancellationToken.None);
    }

    [Theory]
    [InlineData("qr")]
    [InlineData("momo")] // đơn cũ
    public async Task DungTien_DonSangDangChuanBi_VaBaoKhachCungAdmin(string method)
    {
        using var database = TestDatabase.InMemory();
        SeedOrder(database, method: method);

        Assert.Equal(QrPaymentOutcome.Paid, (await Confirm(database)).Outcome);

        using var db = database.CreateContext();
        var order = db.DonHangs.Include(d => d.ThanhToan).Single();
        Assert.Equal("da_thanh_toan", order.TrangThaiThanhToan);
        Assert.Equal("dang_chuan_bi", order.TrangThaiDonHang);
        Assert.Equal("success", order.ThanhToan!.TrangThai);
        Assert.Equal("FT1", order.ThanhToan.MaGiaoDich);
        Assert.Equal(1, db.ThongBaos.Count(t => t.DoiTuong == "admin"));
        Assert.Equal(1, db.ThongBaos.Count(t => t.DoiTuong == "customer"));
    }

    [Fact]
    public async Task GuiLaiWebhook_KhongGhiLanHai()
    {
        using var database = TestDatabase.InMemory();
        SeedOrder(database);
        await Confirm(database);

        Assert.Equal(QrPaymentOutcome.AlreadyPaid, (await Confirm(database)).Outcome);

        using var db = database.CreateContext();
        Assert.Equal(2, db.ThongBaos.Count());
    }

    [Fact]
    public async Task SaiSoTien_KhongGhiNhan_ChiCanhBaoAdminMotLan()
    {
        using var database = TestDatabase.InMemory();
        SeedOrder(database);

        Assert.Equal(QrPaymentOutcome.AmountMismatch, (await Confirm(database, amount: 1000)).Outcome);
        Assert.Equal(QrPaymentOutcome.AmountMismatch, (await Confirm(database, amount: 1000)).Outcome);

        using var db = database.CreateContext();
        Assert.Equal("chua_thanh_toan", db.DonHangs.Single().TrangThaiThanhToan);
        Assert.Equal("cho_xac_nhan", db.DonHangs.Single().TrangThaiDonHang);
        Assert.Equal("admin", db.ThongBaos.Single().DoiTuong);
    }

    [Fact]
    public async Task DonDaHuy_KhongGhiNhan_CanhBaoAdminHoanTien()
    {
        using var database = TestDatabase.InMemory();
        SeedOrder(database, orderStatus: "da_huy", paymentStatus: "failed");

        Assert.Equal(QrPaymentOutcome.Rejected, (await Confirm(database)).Outcome);

        using var db = database.CreateContext();
        Assert.Equal("chua_thanh_toan", db.DonHangs.Single().TrangThaiThanhToan);
        Assert.Contains("hoàn tiền", db.ThongBaos.Single().NoiDung);
    }

    [Fact]
    public async Task MaGiaoDichDaDungChoDonKhac_BiTuChoi()
    {
        using var database = TestDatabase.InMemory();
        SeedOrder(database);
        SeedOrder(database, code: "SKT999");
        await Confirm(database);

        Assert.Equal(QrPaymentOutcome.DuplicateTransaction, (await Confirm(database, code: "SKT999")).Outcome);
    }

    [Fact]
    public async Task DonCod_HoacKhongTonTai_KhongDuocGhiNhan()
    {
        using var database = TestDatabase.InMemory();
        SeedOrder(database, method: "cod");

        Assert.Equal(QrPaymentOutcome.OrderNotFound, (await Confirm(database)).Outcome);
        Assert.Equal(QrPaymentOutcome.OrderNotFound, (await Confirm(database, code: "SKT000")).Outcome);
    }

    [Fact]
    public async Task DonAdminDaChuyenBuocKhac_GiuNguyenTrangThaiDon()
    {
        using var database = TestDatabase.InMemory();
        SeedOrder(database, orderStatus: "dang_chuan_bi");

        Assert.Equal(QrPaymentOutcome.Paid, (await Confirm(database)).Outcome);

        using var db = database.CreateContext();
        Assert.Equal("dang_chuan_bi", db.DonHangs.Single().TrangThaiDonHang);
    }

    [Fact]
    public void MaMomoCu_VanHopLe_VaHienTenVietQr()
    {
        Assert.True(PaymentMethods.TryNormalize("momo", out _));
        Assert.Equal(ViewHelpers.PaymentMethodText("qr"), ViewHelpers.PaymentMethodText("momo"));
        Assert.Contains("VietQR", ViewHelpers.PaymentMethodText("momo"));
        Assert.True(ViewHelpers.UsesQrPayment("momo"));
    }
}
