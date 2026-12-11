using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using YukiGamingStore.Helpers;
using YukiGamingStore.Integrations.Orders;
using YukiGamingStore.Models;
using YukiGamingStore.Shared;

namespace YukiGamingStore.Controllers;

// Thanh toán chuyển khoản VietQR (phương thức "qr"; đơn cũ "momo" dùng chung trang này).
// Đặt hàng xong -> /thanh-toan/qr/{ma} hiện mã QR, trang tự hỏi trạng thái mỗi 2 giây. Ngân hàng báo tiền vào qua
// POST /thanh-toan/webhook -> QrPaymentProcessor ghi nhận -> trang tự chuyển sang /don-hang/thanh-cong/{ma}.
// Chưa cấu hình tài khoản nhận tiền (mục VietQr trong appsettings) thì trang chạy ở chế độ MÔ PHỎNG:
// nút giả lập đưa cùng một payload qua đúng đường xử lý của webhook, không có tiền thật.
[Authorize]
// Đơn hàng đọc qua OrderService (Database per Service); OrderService không phản hồi thì trả 503.
public class ThanhToanQrController(
    IOrderApiClient orders,
    QrPaymentProcessor processor,
    IOptionsSnapshot<VietQrOptions> vietQr,
    IWebHostEnvironment environment,
    ILogger<ThanhToanQrController> logger) : Controller
{
    private const int MaxWebhookBytes = 32 * 1024;

    // GET /thanh-toan/qr/{ma}
    [HttpGet("/thanh-toan/qr/{ma}")]
    public async Task<IActionResult> Index(string ma, CancellationToken cancellationToken)
    {
        var (order, unavailable) = await FindOwnOrderAsync(ma, cancellationToken);
        if (unavailable) return StatusCode(StatusCodes.Status503ServiceUnavailable);
        if (order == null) return NotFound();
        if (!ViewHelpers.UsesQrPayment(order.PhuongThucThanhToan)) return Redirect("/don-hang/" + ma);
        if (order.TrangThaiThanhToan == "da_thanh_toan") return Redirect("/don-hang/thanh-cong/" + ma);
        if (!IsPayable(order))
        {
            TempData["OrderErr"] = "Đơn hàng này không còn chờ thanh toán.";
            return Redirect("/don-hang/" + ma);
        }

        // Mã QR có hiệu lực 15 phút mỗi lần mở trang, nhưng không quá lúc đơn tự hủy vì chưa thanh toán.
        var now = DateTime.Now;
        var cancelAt = (order.CreatedAt ?? now).AddMinutes(PaymentMethods.UnpaidOnlineOrderTimeoutMinutes);
        var expiresAt = now.AddMinutes(PaymentMethods.QrValidMinutes);
        if (cancelAt < expiresAt) expiresAt = cancelAt;
        ViewBag.SecondsLeft = Math.Max(0, (int)(expiresAt - now).TotalSeconds);

        var options = vietQr.Value;
        var content = VietQr.TransferContent(order.MaDonHang);
        ViewBag.TransferContent = content;
        ViewBag.VietQr = options;
        ViewBag.QrText = options.HasBankAccount
            ? VietQr.BuildPayload(options, order.TongTien, content)
            : $"MO PHONG - KHONG CHUYEN TIEN | {content} | {decimal.Truncate(order.TongTien):0} VND";
        ViewBag.AllowSimulation = options.AllowsSimulation(environment.IsDevelopment());
        return View("~/Views/Checkout/QrPayment.cshtml", order);
    }

    // GET /thanh-toan/qr/{ma}/trang-thai — trang QR gọi ngầm mỗi 2 giây.
    [HttpGet("/thanh-toan/qr/{ma}/trang-thai")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Status(string ma, CancellationToken cancellationToken)
    {
        var (order, unavailable) = await FindOwnOrderAsync(ma, cancellationToken);
        if (unavailable) return StatusCode(StatusCodes.Status503ServiceUnavailable, new { message = UnavailableMessage });
        if (order == null) return NotFound(new { message = "Không tìm thấy đơn hàng." });
        var isPaid = order.TrangThaiThanhToan == "da_thanh_toan";
        return Json(new
        {
            isPaid,
            status = order.TrangThaiThanhToan,
            orderStatus = order.TrangThaiDonHang,
            isClosed = !isPaid && !IsPayable(order),
        });
    }

    // POST /thanh-toan/qr/{ma}/gia-lap-webhook — nút "Giả lập thanh toán tự động" (chế độ mô phỏng, đơn của chính khách).
    [HttpPost("/thanh-toan/qr/{ma}/gia-lap-webhook")]
    public async Task<IActionResult> SimulateWebhook(string ma, CancellationToken cancellationToken)
    {
        if (!vietQr.Value.AllowsSimulation(environment.IsDevelopment()))
            return NotFound(new { message = "Chế độ giả lập đã tắt." });
        var (order, unavailable) = await FindOwnOrderAsync(ma, cancellationToken);
        if (unavailable) return StatusCode(StatusCodes.Status503ServiceUnavailable, new { message = UnavailableMessage });
        if (order == null) return NotFound(new { message = "Không tìm thấy đơn hàng." });

        var body = JsonSerializer.SerializeToUtf8Bytes(new
        {
            orderCode = VietQr.TransferContent(order.MaDonHang),
            amount = order.TongTien,
            transactionCode = "QRSIM" + DateTime.Now.ToString("yyMMddHHmmssfff") + order.Id,
            moPhong = true,
        });
        return await ProcessAsync(body, simulated: true, cancellationToken);
    }

    // POST /thanh-toan/webhook — ngân hàng/cổng trung gian (SePay) báo có tiền vào. Không đăng nhập, không cookie:
    // chỉ nhận request có chữ ký HMAC (X-Yuki-Signature) hoặc khóa SePay đúng, nếu không ai cũng tự báo "đã trả tiền" được.
    [AllowAnonymous]
    [IgnoreAntiforgeryToken]
    [HttpPost("/thanh-toan/webhook")]
    [RequestSizeLimit(MaxWebhookBytes)]
    public async Task<IActionResult> Webhook(CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        await Request.Body.CopyToAsync(buffer, cancellationToken);
        var body = buffer.ToArray();
        if (!VietQr.IsAuthorized(vietQr.Value, body, Request.Headers["X-Yuki-Signature"], Request.Headers.Authorization))
        {
            logger.LogWarning("Payment webhook rejected: missing or wrong signature.");
            return Unauthorized(new { success = false, message = "Thiếu hoặc sai chữ ký." });
        }
        return await ProcessAsync(body, simulated: false, cancellationToken);
    }

    private async Task<IActionResult> ProcessAsync(byte[] body, bool simulated, CancellationToken cancellationToken)
    {
        var notice = PaymentWebhook.Parse(body);
        if (notice == null)
            return BadRequest(new { success = false, message = "Dữ liệu webhook không hợp lệ." });
        // Tiền ra hoặc chuyển khoản không liên quan tới đơn nào: nhận để bên gửi không gửi lại, nhưng không làm gì.
        if (!notice.IsIncoming || notice.OrderCode == null)
        {
            logger.LogInformation("Payment webhook {Transaction} ignored: not an order payment.", notice.TransactionCode);
            return Ok(new { success = true, message = "Đã bỏ qua: không phải thanh toán đơn hàng." });
        }

        var result = await processor.ConfirmAsync(
            notice.OrderCode, notice.Amount, notice.TransactionCode, Encoding.UTF8.GetString(body), simulated, cancellationToken);
        var payload = new { success = result.Success, message = result.Message };
        return result.Outcome switch
        {
            QrPaymentOutcome.Paid or QrPaymentOutcome.AlreadyPaid => Ok(payload),
            QrPaymentOutcome.OrderNotFound => NotFound(payload),
            QrPaymentOutcome.AmountMismatch => BadRequest(payload),
            // PaymentService tạm không phản hồi: 503 để ngân hàng gửi lại webhook sau.
            QrPaymentOutcome.Unavailable => StatusCode(StatusCodes.Status503ServiceUnavailable, payload),
            _ => Conflict(payload),
        };
    }

    private const string UnavailableMessage = "Hệ thống đơn hàng tạm thời không phản hồi, vui lòng thử lại sau ít phút.";

    // Đơn của chính khách, qua OrderService. Unavailable: OrderService không phản hồi (bên gọi trả 503).
    private async Task<(DonHang? Order, bool Unavailable)> FindOwnOrderAsync(string ma, CancellationToken cancellationToken)
    {
        var uid = long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        try
        {
            return ((await orders.GetOrderAsync(ma, uid, cancellationToken))?.ToModel(), false);
        }
        catch (Exception exception) when (ServiceErrors.IsUnavailable(exception, cancellationToken))
        {
            logger.LogWarning(exception, "OrderService is unavailable while loading VietQR order {OrderCode}.", ma);
            return (null, true);
        }
    }

    // Đơn VietQR còn chờ xác nhận/chuẩn bị và chưa thanh toán.
    private static bool IsPayable(DonHang order) =>
        ViewHelpers.UsesQrPayment(order.PhuongThucThanhToan)
        && order.TrangThaiThanhToan is not ("da_thanh_toan" or "da_hoan_tien")
        && order.TrangThaiDonHang is ("cho_xac_nhan" or "dang_chuan_bi");
}
