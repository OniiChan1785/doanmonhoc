using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using YukiGamingStore.Controllers;
using YukiGamingStore.Helpers;
using YukiGamingStore.Integrations.Orders;
using YukiGamingStore.Models;
using static YukiGamingStore.Tests.VietQrPaymentTests;

namespace YukiGamingStore.Tests;

// Cổng VNPAY Sandbox: chữ ký HMAC-SHA512, tạo URL thanh toán, xử lý ReturnUrl và IPN.
public class VnPayPaymentTests
{
    private const string Code = "SKT261212101112345678";
    private const string Secret = "BIMATTEST";
    private const string TmnCode = "DEMO1234";
    private static readonly VnPayOptions Configured = new() { TmnCode = TmnCode, HashSecret = Secret };

    // ---------- Chữ ký ----------

    // Chữ ký mẫu tính độc lập bằng Node.js (crypto.createHmac("sha512", ...)) trên đúng chuỗi dữ liệu VNPAY.
    [Fact]
    public void Sign_KhopChuKyTinhDocLap() => Assert.Equal(
        "605b6dc36dfe322744bd3a6fb10266a283d2abb4ffb81f47b61854edef8c13eedc41f1132de15fa86ce289510b2361c049f7f0f95ddccfb9aca78022a1b39da7",
        VnPayLibrary.Sign(
            "vnp_Amount=15000000&vnp_Command=pay&vnp_OrderInfo=Thanh+toan+don+hang+SKT1&vnp_TmnCode=DEMO1234&vnp_TxnRef=SKT1X101010&vnp_Version=2.1.0",
            Secret));

    [Fact]
    public void BuildPaymentUrl_DungThamSoVaChuKyHopLe()
    {
        var created = new DateTimeOffset(2026, 12, 12, 3, 4, 5, TimeSpan.Zero); // 10:04:05 giờ Việt Nam
        var url = VnPayLibrary.BuildPaymentUrl(Configured, new VnPayPaymentRequest(
            VnPayLibrary.CreateTxnRef(Code, created), 150000, VnPayLibrary.OrderInfo(Code),
            "https://localhost:7268/thanh-toan/vnpay/return", "127.0.0.1", created, created.AddMinutes(15)));

        Assert.StartsWith(Configured.PaymentUrl + "?", url);
        var query = QueryHelpers.ParseQuery(new Uri(url).Query);
        Assert.Equal("2.1.0", query["vnp_Version"]);
        Assert.Equal("pay", query["vnp_Command"]);
        Assert.Equal(TmnCode, query["vnp_TmnCode"]);
        Assert.Equal("15000000", query["vnp_Amount"]);
        Assert.Equal("VND", query["vnp_CurrCode"]);
        Assert.Equal(Code + "X100405", query["vnp_TxnRef"]);
        Assert.Equal("Thanh toan don hang " + Code, query["vnp_OrderInfo"]);
        Assert.Equal("other", query["vnp_OrderType"]);
        Assert.Equal("vn", query["vnp_Locale"]);
        Assert.Equal("https://localhost:7268/thanh-toan/vnpay/return", query["vnp_ReturnUrl"]);
        Assert.Equal("20261212100405", query["vnp_CreateDate"]);
        Assert.Equal("20261212101905", query["vnp_ExpireDate"]);
        Assert.True(VnPayLibrary.VerifySignature(Pairs(query), Secret));
    }

    [Theory]
    [InlineData("vnp_Amount", "1500000")]          // sửa số tiền
    [InlineData("vnp_TxnRef", "SKT999X101010")]     // sửa mã đơn
    [InlineData("vnp_ResponseCode", "24")]          // sửa kết quả
    public void VerifySignature_DuLieuBiSua_BiTuChoi(string key, string value)
    {
        var query = SuccessQuery();
        Assert.True(VnPayLibrary.VerifySignature(Pairs(query), Secret));
        query[key] = value;
        Assert.False(VnPayLibrary.VerifySignature(Pairs(query), Secret));
    }

    [Fact]
    public void VerifySignature_SaiKhoa_ThieuChuKy_HoacChuaCauHinh_BiTuChoi()
    {
        var query = SuccessQuery();
        Assert.False(VnPayLibrary.VerifySignature(Pairs(query), "KHOA-KHAC"));
        Assert.False(VnPayLibrary.VerifySignature(Pairs(query), ""));
        query.Remove("vnp_SecureHash");
        Assert.False(VnPayLibrary.VerifySignature(Pairs(query), Secret));
    }

    [Fact]
    public void VerifySignature_ChuKyChuHoa_VanHopLe()
    {
        var query = SuccessQuery();
        query["vnp_SecureHash"] = query["vnp_SecureHash"].ToUpperInvariant();
        Assert.True(VnPayLibrary.VerifySignature(Pairs(query), Secret));
    }

    [Theory]
    [InlineData("SKT261212101112345678X101010", "SKT261212101112345678")]
    [InlineData("SKTDEMO0007X235959", "SKTDEMO0007")]
    [InlineData("SKT261212101112345678", null)]   // thiếu phần lần thử
    [InlineData("SKT1X12345", null)]
    [InlineData("skt1x101010", null)]
    [InlineData("", null)]
    public void OrderCodeOf_DocLaiMaDon(string txnRef, string? expected) => Assert.Equal(expected, VnPayLibrary.OrderCodeOf(txnRef));

    [Fact]
    public void CreateTxnRef_BoGachMaDon_VaDocLaiDuoc()
    {
        var txnRef = VnPayLibrary.CreateTxnRef("SKT-2612-12", new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.FromHours(7)));
        Assert.Equal("SKT261212X100000", txnRef);
        Assert.Equal("SKT261212", VnPayLibrary.OrderCodeOf(txnRef));
    }

    [Fact]
    public void BuildPaymentUrl_ChuaCauHinh_BaoLoiRoRang() =>
        Assert.Throws<InvalidOperationException>(() => VnPayLibrary.BuildPaymentUrl(new VnPayOptions(), new VnPayPaymentRequest(
            "SKT1X101010", 1000, "x", "https://localhost/r", "127.0.0.1", DateTimeOffset.Now, DateTimeOffset.Now.AddMinutes(15))));

    // ---------- IPN ----------

    [Fact]
    public async Task Ipn_ThanhCong_GhiNhanDon_VaGiaoDich()
    {
        using var database = TestDatabase.InMemory();
        var payments = new FakePaymentApi();
        var orderId = SeedOrder(database, payments, code: Code, method: "vnpay");

        Assert.Equal("00", await Ipn(database, payments, SuccessQuery()));

        using var db = database.CreateContext();
        var order = db.DonHangs.Single();
        Assert.Equal("da_thanh_toan", order.TrangThaiThanhToan);
        Assert.Equal("dang_chuan_bi", order.TrangThaiDonHang);
        Assert.Equal("success", payments.Of(orderId)!.Status);
        Assert.Equal("VNP14000001", payments.Of(orderId)!.TransactionCode);
        Assert.Contains("VNPAY", db.ThongBaos.Single(t => t.DoiTuong == "customer").NoiDung);
        Assert.Equal(1, db.ThongBaos.Count(t => t.DoiTuong == "admin"));
    }

    [Fact]
    public async Task Ipn_GoiTrung_KhongGhiLanHai()
    {
        using var database = TestDatabase.InMemory();
        var payments = new FakePaymentApi();
        SeedOrder(database, payments, code: Code, method: "vnpay");

        Assert.Equal("00", await Ipn(database, payments, SuccessQuery()));
        Assert.Equal("02", await Ipn(database, payments, SuccessQuery()));

        using var db = database.CreateContext();
        Assert.Equal(2, db.ThongBaos.Count());
    }

    [Fact]
    public async Task Ipn_SaiChuKy_Tra97_KhongGhiNhan()
    {
        using var database = TestDatabase.InMemory();
        var payments = new FakePaymentApi();
        var orderId = SeedOrder(database, payments, code: Code, method: "vnpay");
        var query = SuccessQuery();
        query["vnp_SecureHash"] = VnPayLibrary.Sign("du-lieu-gia", Secret);

        Assert.Equal("97", await Ipn(database, payments, query));

        using var db = database.CreateContext();
        Assert.Equal("chua_thanh_toan", db.DonHangs.Single().TrangThaiThanhToan);
        Assert.Equal("pending", payments.Of(orderId)!.Status);
    }

    [Fact]
    public async Task Ipn_SaiTmnCode_Tra97()
    {
        using var database = TestDatabase.InMemory();
        var payments = new FakePaymentApi();
        SeedOrder(database, payments, code: Code, method: "vnpay");

        Assert.Equal("97", await Ipn(database, payments, SuccessQuery(tmnCode: "KHAC0000")));
    }

    [Fact]
    public async Task Ipn_SaiSoTien_Tra04_KhongGhiNhan()
    {
        using var database = TestDatabase.InMemory();
        var payments = new FakePaymentApi();
        SeedOrder(database, payments, code: Code, method: "vnpay");

        Assert.Equal("04", await Ipn(database, payments, SuccessQuery(amountMinor: "100000"))); // 1.000đ thay vì 150.000đ

        using var db = database.CreateContext();
        Assert.Equal("chua_thanh_toan", db.DonHangs.Single().TrangThaiThanhToan);
    }

    [Fact]
    public async Task Ipn_KhachHuy_Tra00_DonVanChoThanhToan()
    {
        using var database = TestDatabase.InMemory();
        var payments = new FakePaymentApi();
        var orderId = SeedOrder(database, payments, code: Code, method: "vnpay");

        Assert.Equal("00", await Ipn(database, payments, SuccessQuery(responseCode: "24", status: "02")));

        using var db = database.CreateContext();
        Assert.Equal("chua_thanh_toan", db.DonHangs.Single().TrangThaiThanhToan);
        Assert.Equal("cho_xac_nhan", db.DonHangs.Single().TrangThaiDonHang);
        Assert.Equal("pending", payments.Of(orderId)!.Status);
        Assert.Empty(db.ThongBaos);
    }

    [Fact]
    public async Task Ipn_KhongThayDon_HoacDonKhongPhaiVnpay_Tra01()
    {
        using var database = TestDatabase.InMemory();
        var payments = new FakePaymentApi();
        SeedOrder(database, payments, code: Code, method: "qr");

        Assert.Equal("01", await Ipn(database, payments, SuccessQuery()));                      // đơn VietQR
        Assert.Equal("01", await Ipn(database, payments, SuccessQuery(txnRef: "SKT000X101010"))); // không có đơn
    }

    [Fact]
    public async Task Ipn_ChuaCauHinh_Tra99_KhongLoi()
    {
        using var database = TestDatabase.InMemory();
        var payments = new FakePaymentApi();
        SeedOrder(database, payments, code: Code, method: "vnpay");

        Assert.Equal("99", await Ipn(database, payments, SuccessQuery(), new VnPayOptions()));
    }

    // ---------- ReturnUrl ----------

    [Fact]
    public async Task Return_ThanhCong_VeTrangThanhCong()
    {
        using var database = TestDatabase.InMemory();
        var payments = new FakePaymentApi();
        SeedOrder(database, payments, code: Code, method: "vnpay");

        var (result, _) = await Return(database, payments, SuccessQuery());

        Assert.Equal("/don-hang/thanh-cong/" + Code, Assert.IsType<RedirectResult>(result).Url);
        using var db = database.CreateContext();
        Assert.Equal("da_thanh_toan", db.DonHangs.Single().TrangThaiThanhToan);
    }

    [Fact]
    public async Task Return_SauIpn_KhongGhiLanHai()
    {
        using var database = TestDatabase.InMemory();
        var payments = new FakePaymentApi();
        SeedOrder(database, payments, code: Code, method: "vnpay");
        await Ipn(database, payments, SuccessQuery());

        var (result, _) = await Return(database, payments, SuccessQuery());

        Assert.Equal("/don-hang/thanh-cong/" + Code, Assert.IsType<RedirectResult>(result).Url);
        using var db = database.CreateContext();
        Assert.Equal(2, db.ThongBaos.Count());
    }

    [Fact]
    public async Task Return_KhachHuy_VeChiTietDon_CoThongBao()
    {
        using var database = TestDatabase.InMemory();
        var payments = new FakePaymentApi();
        SeedOrder(database, payments, code: Code, method: "vnpay");

        var (result, tempData) = await Return(database, payments, SuccessQuery(responseCode: "24", status: "02"));

        Assert.Equal("/don-hang/" + Code, Assert.IsType<RedirectResult>(result).Url);
        Assert.Contains("hủy giao dịch", (string)tempData["OrderErr"]!);
        Assert.Contains("Thanh toán lại qua VNPAY", (string)tempData["OrderErr"]!);
        using var db = database.CreateContext();
        Assert.Equal("chua_thanh_toan", db.DonHangs.Single().TrangThaiThanhToan);
    }

    [Fact]
    public async Task Return_SaiChuKy_KhongGhiNhan()
    {
        using var database = TestDatabase.InMemory();
        var payments = new FakePaymentApi();
        SeedOrder(database, payments, code: Code, method: "vnpay");
        var query = SuccessQuery();
        query["vnp_Amount"] = "1500000000"; // sửa số tiền sau khi ký

        var (result, tempData) = await Return(database, payments, query);

        Assert.Equal("/don-hang", Assert.IsType<RedirectResult>(result).Url);
        Assert.Contains("sai chữ ký", (string)tempData["OrderErr"]!);
        using var db = database.CreateContext();
        Assert.Equal("chua_thanh_toan", db.DonHangs.Single().TrangThaiThanhToan);
    }

    [Fact]
    public async Task Return_SaiSoTien_KhongGhiNhan_CanhBaoAdmin()
    {
        using var database = TestDatabase.InMemory();
        var payments = new FakePaymentApi();
        SeedOrder(database, payments, code: Code, method: "vnpay");

        var (result, tempData) = await Return(database, payments, SuccessQuery(amountMinor: "100000"));

        Assert.Equal("/don-hang/" + Code, Assert.IsType<RedirectResult>(result).Url);
        Assert.Contains("không khớp", (string)tempData["OrderErr"]!);
        using var db = database.CreateContext();
        Assert.Equal("chua_thanh_toan", db.DonHangs.Single().TrangThaiThanhToan);
        Assert.Equal("admin", db.ThongBaos.Single().DoiTuong);
    }

    [Fact]
    public async Task Return_ChuaCauHinh_KhongLoi500()
    {
        using var database = TestDatabase.InMemory();
        var payments = new FakePaymentApi();
        SeedOrder(database, payments, code: Code, method: "vnpay");

        var (result, tempData) = await Return(database, payments, SuccessQuery(), new VnPayOptions());

        Assert.Equal("/don-hang", Assert.IsType<RedirectResult>(result).Url);
        Assert.Equal(ThanhToanVnpayController.NotConfiguredMessage, tempData["OrderErr"]);
    }

    // ---------- Trang chuyển sang VNPAY ----------

    [Fact]
    public async Task Pay_ChuaCauHinh_VeChiTietDon_KhongLoi500()
    {
        var (result, tempData) = await Pay(new VnPayOptions(), Order());

        Assert.Equal("/don-hang/" + Code, Assert.IsType<RedirectResult>(result).Url);
        Assert.Equal(ThanhToanVnpayController.NotConfiguredMessage, tempData["OrderErr"]);
    }

    [Fact]
    public async Task Pay_DaCauHinh_ChuyenSangVnpay_VoiChuKyHopLe()
    {
        var (result, _) = await Pay(Configured, Order());

        var url = Assert.IsType<RedirectResult>(result).Url;
        Assert.StartsWith(Configured.PaymentUrl + "?", url);
        var query = QueryHelpers.ParseQuery(new Uri(url).Query);
        Assert.Equal("15000000", query["vnp_Amount"]);
        Assert.Equal(Code, VnPayLibrary.OrderCodeOf(query["vnp_TxnRef"]));
        Assert.Equal("https://localhost:7268/thanh-toan/vnpay/return", query["vnp_ReturnUrl"]);
        Assert.True(VnPayLibrary.VerifySignature(Pairs(query), Secret));
    }

    [Theory]
    [InlineData("vnpay", "da_thanh_toan", "cho_xac_nhan", "/don-hang/thanh-cong/" + Code)]
    [InlineData("cod", "chua_thanh_toan", "cho_xac_nhan", "/don-hang/" + Code)]
    [InlineData("vnpay", "chua_thanh_toan", "da_huy", "/don-hang/" + Code)]
    public async Task Pay_DonKhongCanThanhToan_KhongSangVnpay(string method, string paymentStatus, string orderStatus, string expected)
    {
        var (result, _) = await Pay(Configured, Order(method, paymentStatus, orderStatus));
        Assert.Equal(expected, Assert.IsType<RedirectResult>(result).Url);
    }

    [Fact]
    public async Task Pay_DonSapTuHuy_KhongSangVnpay()
    {
        var (result, tempData) = await Pay(Configured, Order(createdAt: DateTime.Now.AddMinutes(-29.5)));
        Assert.Equal("/don-hang/" + Code, Assert.IsType<RedirectResult>(result).Url);
        Assert.Equal("Đơn hàng này không còn chờ thanh toán.", tempData["OrderErr"]);
    }

    [Fact]
    public async Task Pay_DonCuaNguoiKhac_404()
    {
        var (result, _) = await Pay(Configured, Order(userId: 99));
        Assert.IsType<NotFoundResult>(result);
    }

    // ---------- Hỗ trợ ----------

    // Tham số VNPAY gửi về khi thanh toán, ký bằng Secret.
    private static Dictionary<string, string> SuccessQuery(
        string responseCode = "00", string status = "00", string amountMinor = "15000000", string tmnCode = TmnCode,
        string txnRef = Code + "X101010")
    {
        var query = new Dictionary<string, string>
        {
            ["vnp_Amount"] = amountMinor,
            ["vnp_BankCode"] = "NCB",
            ["vnp_BankTranNo"] = "VNP14000001",
            ["vnp_CardType"] = "ATM",
            ["vnp_OrderInfo"] = "Thanh toan don hang " + Code,
            ["vnp_PayDate"] = "20261212101530",
            ["vnp_ResponseCode"] = responseCode,
            ["vnp_TmnCode"] = tmnCode,
            ["vnp_TransactionNo"] = "14000001",
            ["vnp_TransactionStatus"] = status,
            ["vnp_TxnRef"] = txnRef,
        };
        var data = string.Join("&", query.OrderBy(item => item.Key, StringComparer.Ordinal)
            .Select(item => System.Net.WebUtility.UrlEncode(item.Key) + "=" + System.Net.WebUtility.UrlEncode(item.Value)));
        query["vnp_SecureHash"] = VnPayLibrary.Sign(data, Secret);
        return query;
    }

    private static IEnumerable<KeyValuePair<string, string>> Pairs(Dictionary<string, string> query) => query;

    private static IEnumerable<KeyValuePair<string, string>> Pairs(Dictionary<string, Microsoft.Extensions.Primitives.StringValues> query) =>
        query.Select(item => new KeyValuePair<string, string>(item.Key, item.Value.ToString()));

    private static async Task<string> Ipn(TestDatabase database, FakePaymentApi payments, Dictionary<string, string> query,
        VnPayOptions? options = null)
    {
        await using var db = database.CreateContext();
        var (controller, _) = Controller(database, db, payments, options ?? Configured, null, query);
        var json = Assert.IsType<JsonResult>(await controller.Ipn(CancellationToken.None));
        // Serialize đúng như ASP.NET sẽ gửi (dùng SerializerSettings của JsonResult): VNPAY cần đúng tên "RspCode".
        var jsonOptions = Assert.IsType<JsonSerializerOptions>(json.SerializerSettings);
        var body = JsonSerializer.Serialize(json.Value, jsonOptions);
        Assert.StartsWith("{\"RspCode\":", body);
        return JsonDocument.Parse(body).RootElement.GetProperty("RspCode").GetString()!;
    }

    private static async Task<(IActionResult Result, ITempDataDictionary TempData)> Return(
        TestDatabase database, FakePaymentApi payments, Dictionary<string, string> query, VnPayOptions? options = null)
    {
        await using var db = database.CreateContext();
        var (controller, tempData) = Controller(database, db, payments, options ?? Configured, null, query);
        return (await controller.Return(CancellationToken.None), tempData);
    }

    private static async Task<(IActionResult Result, ITempDataDictionary TempData)> Pay(VnPayOptions options, OrderApiModel order)
    {
        using var database = TestDatabase.InMemory();
        await using var db = database.CreateContext();
        var (controller, tempData) = Controller(database, db, new FakePaymentApi(), options, new FakeOrderApi(order), null);
        return (await controller.Pay(Code, CancellationToken.None), tempData);
    }

    private static (ThanhToanVnpayController Controller, ITempDataDictionary TempData) Controller(
        TestDatabase database, YukiDbContext db, FakePaymentApi payments, VnPayOptions options, IOrderApiClient? orders,
        Dictionary<string, string>? query)
    {
        var http = new DefaultHttpContext();
        http.Request.Scheme = "https";
        http.Request.Host = new HostString("localhost", 7268);
        if (query != null) http.Request.QueryString = QueryString.Create(query.Select(item => new KeyValuePair<string, string?>(item.Key, item.Value)));
        http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "2")], "test"));
        var tempData = new TempDataDictionary(http, new MemoryTempDataProvider());
        var processor = new QrPaymentProcessor(db, payments, database.Storefront(), NullLogger<QrPaymentProcessor>.Instance);
        var controller = new ThanhToanVnpayController(
            orders ?? new FakeOrderApi(null), database.Storefront(), processor, new Snapshot(options),
            NullLogger<ThanhToanVnpayController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = http },
            TempData = tempData,
        };
        return (controller, tempData);
    }

    private static OrderApiModel Order(string method = "vnpay", string paymentStatus = "chua_thanh_toan",
        string orderStatus = "cho_xac_nhan", DateTime? createdAt = null, long userId = 2) => new()
    {
        Id = 1, OrderCode = Code, UserId = userId, RecipientName = "Khách", RecipientPhone = "0900000000", DeliveryAddress = "1 Kim Mã",
        Total = 150000, PaymentMethod = method, PaymentStatus = paymentStatus, OrderStatus = orderStatus,
        CreatedAt = createdAt ?? DateTime.Now,
    };

    private sealed class Snapshot(VnPayOptions value) : IOptionsSnapshot<VnPayOptions>
    {
        public VnPayOptions Value => value;
        public VnPayOptions Get(string? name) => value;
    }

    private sealed class MemoryTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }

    // OrderService giả lập: chỉ trả đơn cho đúng chủ đơn (như API thật lọc theo userId).
    private sealed class FakeOrderApi(OrderApiModel? order) : IOrderApiClient
    {
        public Task<OrderApiModel?> GetOrderAsync(string orderCode, long userId, CancellationToken cancellationToken) =>
            Task.FromResult(order != null && order.OrderCode == orderCode && order.UserId == userId ? order : null);
        public Task<OrderApiResult> CreateAsync(CreateOrderApiRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<OrderApiModel?> GetPublicOrderAsync(string orderCode, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<OrderApiModel>> GetUserOrdersAsync(long userId, string? status, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<OrderApiResult> CancelAsync(string orderCode, long userId, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
