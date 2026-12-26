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
    // Bản ghi giao dịch nằm ở database riêng của PaymentService (Database per Service): test dùng PaymentService
    // giả lập trong bộ nhớ, cùng luật chuyển trạng thái và chặn mã giao dịch trùng như PaymentService thật.
    internal sealed class FakePaymentApi : IPaymentApiClient
    {
        public readonly List<PaymentApiModel> Payments = new();
        public bool Down { get; set; }

        private void ThrowIfDown() { if (Down) throw new HttpRequestException("PaymentService unavailable (test)"); }
        public PaymentApiModel? Of(long orderId) => Payments.SingleOrDefault(p => p.OrderId == orderId);

        public Task<PaymentApiModel?> GetByOrderAsync(long orderId, CancellationToken cancellationToken)
        { ThrowIfDown(); return Task.FromResult(Of(orderId)); }
        public Task<PaymentApiModel?> GetByTransactionAsync(string transactionCode, CancellationToken cancellationToken)
        { ThrowIfDown(); return Task.FromResult(Payments.FirstOrDefault(p => p.TransactionCode == transactionCode)); }
        public Task<PaymentApiResult> CreateAsync(long orderId, string gateway, decimal amount, CancellationToken cancellationToken)
        {
            ThrowIfDown();
            var payment = Of(orderId) ?? Add(orderId, gateway, amount, "pending");
            return Task.FromResult(new PaymentApiResult { Success = true, Payment = payment });
        }
        public Task<PaymentApiResult> UpdateStatusAsync(long paymentId, string status, string? transactionCode, string? callbackData,
            CancellationToken cancellationToken)
        {
            ThrowIfDown();
            var current = Payments.Single(p => p.Id == paymentId);
            if (current.Status == status) return Task.FromResult(new PaymentApiResult { Success = true, Payment = current });
            if (transactionCode != null && Payments.Any(p => p.TransactionCode == transactionCode && p.Id != paymentId))
                return Task.FromResult(new PaymentApiResult { Success = false, Message = "Mã giao dịch đã được dùng cho đơn khác." });
            var allowed = (current.Status, status) is ("pending", "success" or "failed") or ("failed", "success" or "pending") or ("success", "refunded");
            if (!allowed) return Task.FromResult(new PaymentApiResult { Success = false, Message = "Không thể chuyển trạng thái." });
            var updated = Replace(current, status, transactionCode ?? current.TransactionCode);
            return Task.FromResult(new PaymentApiResult { Success = true, Payment = updated });
        }
        // Chạy ngay trước khi giữ mã: giả lập đơn khác giữ đúng mã đó cùng lúc.
        public Action? BeforeReserve { get; set; }
        public Task<PaymentApiResult> ReserveTransactionAsync(long paymentId, string transactionCode, CancellationToken cancellationToken)
        {
            ThrowIfDown();
            BeforeReserve?.Invoke();
            if (Payments.Any(p => p.TransactionCode == transactionCode && p.Id != paymentId))
                return Task.FromResult(new PaymentApiResult { Success = false, Message = "Mã giao dịch đã được dùng cho đơn khác." });
            var current = Payments.Single(p => p.Id == paymentId);
            return Task.FromResult(new PaymentApiResult { Success = true, Payment = Replace(current, current.Status, transactionCode) });
        }

        public PaymentApiModel Add(long orderId, string gateway, decimal amount, string status)
        {
            var payment = new PaymentApiModel { Id = Payments.Count + 1, OrderId = orderId, Gateway = gateway, Amount = amount, Status = status };
            Payments.Add(payment);
            return payment;
        }
        private PaymentApiModel Replace(PaymentApiModel current, string status, string? transactionCode)
        {
            var updated = new PaymentApiModel
            {
                Id = current.Id, OrderId = current.OrderId, Gateway = current.Gateway, Amount = current.Amount,
                Status = status, TransactionCode = transactionCode, PaidAt = status == "success" ? DateTime.Now : current.PaidAt,
            };
            Payments[Payments.IndexOf(current)] = updated;
            return updated;
        }
    }

    internal static long SeedOrder(TestDatabase database, FakePaymentApi payments, string code = Code, string method = "qr",
        string orderStatus = "cho_xac_nhan", string paymentStatus = "pending", bool withPaymentRecord = true)
    {
        using var db = database.CreateContext();
        var order = new DonHang
        {
            MaDonHang = code, TenNguoiNhan = "Khách", SdtNguoiNhan = "0900000000", DiaChiGiaoHang = "1 Kim Mã",
            TongTien = 150000, PhuongThucThanhToan = method, TrangThaiDonHang = orderStatus, CreatedAt = DateTime.Now,
        };
        db.DonHangs.Add(order);
        db.SaveChanges();
        if (withPaymentRecord)
            payments.Add(order.Id, method, 150000, paymentStatus);
        return order.Id;
    }

    private static async Task<QrPaymentResult> Confirm(TestDatabase database, FakePaymentApi payments, decimal amount = 150000,
        string transaction = "FT1", string code = Code, bool simulated = false)
    {
        await using var db = database.CreateContext();
        var processor = new QrPaymentProcessor(db, payments, database.Storefront(), NullLogger<QrPaymentProcessor>.Instance);
        return await processor.ConfirmAsync(VietQr.Compact(code), amount, transaction, "{}", simulated, CancellationToken.None);
    }

    [Theory]
    [InlineData("qr")]
    [InlineData("momo")] // đơn cũ
    public async Task DungTien_DonSangDangChuanBi_VaBaoKhachCungAdmin(string method)
    {
        using var database = TestDatabase.InMemory();
        var payments = new FakePaymentApi();
        var orderId = SeedOrder(database, payments, method: method);

        Assert.Equal(QrPaymentOutcome.Paid, (await Confirm(database, payments)).Outcome);

        using var db = database.CreateContext();
        var order = db.DonHangs.Single();
        Assert.Equal("da_thanh_toan", order.TrangThaiThanhToan);
        Assert.Equal("dang_chuan_bi", order.TrangThaiDonHang);
        Assert.Equal("success", payments.Of(orderId)!.Status);
        Assert.Equal("FT1", payments.Of(orderId)!.TransactionCode);
        Assert.Equal(1, db.ThongBaos.Count(t => t.DoiTuong == "admin"));
        Assert.Equal(1, db.ThongBaos.Count(t => t.DoiTuong == "customer"));
    }

    [Fact]
    public async Task GuiLaiWebhook_KhongGhiLanHai()
    {
        using var database = TestDatabase.InMemory();
        var payments = new FakePaymentApi();
        SeedOrder(database, payments);
        await Confirm(database, payments);

        Assert.Equal(QrPaymentOutcome.AlreadyPaid, (await Confirm(database, payments)).Outcome);

        using var db = database.CreateContext();
        Assert.Equal(2, db.ThongBaos.Count());
    }

    [Fact]
    public async Task SaiSoTien_KhongGhiNhan_ChiCanhBaoAdminMotLan()
    {
        using var database = TestDatabase.InMemory();
        var payments = new FakePaymentApi();
        var orderId = SeedOrder(database, payments);

        Assert.Equal(QrPaymentOutcome.AmountMismatch, (await Confirm(database, payments, amount: 1000)).Outcome);
        Assert.Equal(QrPaymentOutcome.AmountMismatch, (await Confirm(database, payments, amount: 1000)).Outcome);

        using var db = database.CreateContext();
        Assert.Equal("chua_thanh_toan", db.DonHangs.Single().TrangThaiThanhToan);
        Assert.Equal("cho_xac_nhan", db.DonHangs.Single().TrangThaiDonHang);
        Assert.Equal("pending", payments.Of(orderId)!.Status);
        Assert.Equal("admin", db.ThongBaos.Single().DoiTuong);
    }

    [Fact]
    public async Task DonDaHuy_KhongGhiNhan_CanhBaoAdminHoanTien()
    {
        using var database = TestDatabase.InMemory();
        var payments = new FakePaymentApi();
        var orderId = SeedOrder(database, payments, orderStatus: "da_huy", paymentStatus: "failed");

        Assert.Equal(QrPaymentOutcome.Rejected, (await Confirm(database, payments)).Outcome);

        using var db = database.CreateContext();
        Assert.Equal("chua_thanh_toan", db.DonHangs.Single().TrangThaiThanhToan);
        Assert.Equal("failed", payments.Of(orderId)!.Status);
        Assert.Contains("hoàn tiền", db.ThongBaos.Single().NoiDung);
    }

    [Fact]
    public async Task MaGiaoDichDaDungChoDonKhac_BiTuChoi()
    {
        using var database = TestDatabase.InMemory();
        var payments = new FakePaymentApi();
        SeedOrder(database, payments);
        SeedOrder(database, payments, code: "SKT999");
        await Confirm(database, payments);

        Assert.Equal(QrPaymentOutcome.DuplicateTransaction, (await Confirm(database, payments, code: "SKT999")).Outcome);
    }

    // Hai thông báo cùng mã giao dịch cho 2 đơn đến cùng lúc: đơn không giữ được mã thì không được ghi "đã thanh toán".
    [Fact]
    public async Task HaiDonCungMaGiaoDichCungLuc_ChiMotDonDuocThanhToan()
    {
        using var database = TestDatabase.InMemory();
        var payments = new FakePaymentApi();
        var first = SeedOrder(database, payments);
        SeedOrder(database, payments, code: "SKT999");
        payments.BeforeReserve = () =>
        {
            payments.BeforeReserve = null;
            Assert.Equal(QrPaymentOutcome.Paid, Confirm(database, payments).GetAwaiter().GetResult().Outcome);
        };

        Assert.Equal(QrPaymentOutcome.DuplicateTransaction, (await Confirm(database, payments, code: "SKT999")).Outcome);
        using var db = database.CreateContext();
        Assert.Equal(first, db.DonHangs.Single(x => x.TrangThaiThanhToan == "da_thanh_toan").Id);
    }

    [Fact]
    public async Task DonCod_HoacKhongTonTai_KhongDuocGhiNhan()
    {
        using var database = TestDatabase.InMemory();
        var payments = new FakePaymentApi();
        SeedOrder(database, payments, method: "cod");

        Assert.Equal(QrPaymentOutcome.OrderNotFound, (await Confirm(database, payments)).Outcome);
        Assert.Equal(QrPaymentOutcome.OrderNotFound, (await Confirm(database, payments, code: "SKT000")).Outcome);
    }

    [Fact]
    public async Task DonAdminDaChuyenBuocKhac_GiuNguyenTrangThaiDon()
    {
        using var database = TestDatabase.InMemory();
        var payments = new FakePaymentApi();
        SeedOrder(database, payments, orderStatus: "dang_chuan_bi");

        Assert.Equal(QrPaymentOutcome.Paid, (await Confirm(database, payments)).Outcome);

        using var db = database.CreateContext();
        Assert.Equal("dang_chuan_bi", db.DonHangs.Single().TrangThaiDonHang);
    }

    // PaymentService tắt: không ghi nhận gì, trả Unavailable (HTTP 503) để ngân hàng gửi lại webhook sau.
    [Fact]
    public async Task PaymentServiceTat_KhongGhiNhan_DeNganHangGuiLai()
    {
        using var database = TestDatabase.InMemory();
        var payments = new FakePaymentApi();
        var orderId = SeedOrder(database, payments);
        payments.Down = true;

        Assert.Equal(QrPaymentOutcome.Unavailable, (await Confirm(database, payments)).Outcome);

        using (var db = database.CreateContext())
        {
            Assert.Equal("chua_thanh_toan", db.DonHangs.Single().TrangThaiThanhToan);
            Assert.Empty(db.ThongBaos);
        }

        // Ngân hàng gửi lại khi PaymentService đã chạy lại: ghi nhận bình thường.
        payments.Down = false;
        Assert.Equal(QrPaymentOutcome.Paid, (await Confirm(database, payments)).Outcome);
        Assert.Equal("success", payments.Of(orderId)!.Status);
    }

    // Đơn thiếu bản ghi thanh toán (PaymentService tắt lúc tạo đơn): tự tạo lại rồi ghi nhận.
    [Fact]
    public async Task ThieuBanGhiThanhToan_TuTaoLai_RoiGhiNhan()
    {
        using var database = TestDatabase.InMemory();
        var payments = new FakePaymentApi();
        var orderId = SeedOrder(database, payments, withPaymentRecord: false);

        Assert.Equal(QrPaymentOutcome.Paid, (await Confirm(database, payments)).Outcome);
        Assert.Equal("success", payments.Of(orderId)!.Status);
    }

    [Fact]
    public void MaMomoCu_VanHopLe_VaHienTenVietQr()
    {
        Assert.True(PaymentMethods.TryNormalize("momo", out _));
        Assert.Equal(ViewHelpers.PaymentMethodText("qr"), ViewHelpers.PaymentMethodText("momo"));
        Assert.Contains("VietQR", ViewHelpers.PaymentMethodText("momo"));
        Assert.True(ViewHelpers.UsesQrPayment("momo"));
    }

    // OrderService (chủ dữ liệu đơn hàng) không phản hồi: trả Unavailable (HTTP 503) để ngân hàng gửi lại webhook sau,
    // không ghi gì và không báo ai.
    [Fact]
    public async Task OrderServiceTat_TraUnavailable_DeNganHangGuiLai()
    {
        using var database = TestDatabase.InMemory();
        await using var db = database.CreateContext();
        var processor = new QrPaymentProcessor(db, new FakePaymentApi(), new UnavailableStorefrontApiClient(),
            NullLogger<QrPaymentProcessor>.Instance);

        var result = await processor.ConfirmAsync(VietQr.Compact(Code), 150000, "FT9", "{}", simulated: false, CancellationToken.None);

        Assert.Equal(QrPaymentOutcome.Unavailable, result.Outcome);
        Assert.Empty(db.ThongBaos);
    }
}
