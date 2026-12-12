using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using YukiGamingStore.Helpers;
using YukiGamingStore.Integrations.Orders;
using YukiGamingStore.Integrations.Storefront;
using YukiGamingStore.Models;
using YukiGamingStore.Shared;

namespace YukiGamingStore.Controllers;

// Thanh toán qua cổng VNPAY (Sandbox), phương thức "vnpay".
// Đặt hàng xong -> /thanh-toan/vnpay/{ma} -> chuyển sang trang VNPAY (thẻ ATM test NCB + OTP)
// -> VNPAY đưa khách về /thanh-toan/vnpay/return và gọi ngầm /thanh-toan/vnpay/ipn (chỉ gọi được khi web có địa chỉ công khai).
// Cả hai đường kiểm tra chữ ký HMAC-SHA512 rồi ghi nhận qua QrPaymentProcessor (cùng luật với VietQR): OrderService
// ghi "đã thanh toán", PaymentService ghi giao dịch "success", WebMvc báo khách/admin. Gọi lại nhiều lần không ghi trùng.
// Đơn hàng đọc qua OrderService (Database per Service).
[Authorize]
public class ThanhToanVnpayController(
    IOrderApiClient orders,
    IStorefrontApiClient storefront,
    QrPaymentProcessor processor,
    IOptionsSnapshot<VnPayOptions> vnPay,
    ILogger<ThanhToanVnpayController> logger) : Controller
{
    public const string NotConfiguredMessage = "Cổng VNPAY Sandbox chưa được cấu hình (thiếu TmnCode/HashSecret).";
    private const string UnavailableMessage = "Hệ thống đơn hàng tạm thời không phản hồi, vui lòng thử lại sau ít phút.";
    private const string RetryHint = " Đơn vẫn chờ thanh toán: bạn có thể bấm \"Thanh toán lại qua VNPAY\" trước khi đơn tự hủy sau "
        + "30 phút kể từ lúc đặt.";

    // GET /thanh-toan/vnpay/{ma} — tạo URL thanh toán và chuyển khách sang VNPAY.
    [HttpGet("/thanh-toan/vnpay/{ma}")]
    public async Task<IActionResult> Pay(string ma, CancellationToken cancellationToken)
    {
        var (order, unavailable) = await FindOwnOrderAsync(ma, cancellationToken);
        if (unavailable) return StatusCode(StatusCodes.Status503ServiceUnavailable);
        if (order == null) return NotFound();
        if (order.PhuongThucThanhToan != PaymentMethods.Vnpay) return Redirect("/don-hang/" + order.MaDonHang);
        if (order.TrangThaiThanhToan == "da_thanh_toan") return Redirect("/don-hang/thanh-cong/" + order.MaDonHang);

        var now = DateTimeOffset.Now;
        // Hạn thanh toán trên VNPAY: 15 phút, nhưng không quá lúc OrderService tự hủy đơn chưa thanh toán.
        var cancelAt = new DateTimeOffset(order.CreatedAt ?? now.LocalDateTime).AddMinutes(PaymentMethods.UnpaidOnlineOrderTimeoutMinutes);
        var expiresAt = now.AddMinutes(PaymentMethods.QrValidMinutes);
        if (cancelAt < expiresAt) expiresAt = cancelAt;
        if (!IsPayable(order) || expiresAt <= now.AddMinutes(1))
        {
            TempData["OrderErr"] = "Đơn hàng này không còn chờ thanh toán.";
            return Redirect("/don-hang/" + order.MaDonHang);
        }

        var options = vnPay.Value;
        if (!options.HasCredentials)
        {
            logger.LogWarning("VNPAY payment for order {OrderCode} skipped: VnPay:TmnCode/HashSecret are not configured.", order.MaDonHang);
            TempData["OrderErr"] = NotConfiguredMessage;
            return Redirect("/don-hang/" + order.MaDonHang);
        }

        var txnRef = VnPayLibrary.CreateTxnRef(order.MaDonHang, now);
        var url = VnPayLibrary.BuildPaymentUrl(options, new VnPayPaymentRequest(
            txnRef, order.TongTien, VnPayLibrary.OrderInfo(order.MaDonHang),
            $"{Request.Scheme}://{Request.Host}{options.ReturnPath}",
            VnPayLibrary.IpAddressOf(HttpContext.Connection.RemoteIpAddress), now, expiresAt));
        logger.LogInformation("Redirecting order {OrderCode} to VNPAY, TxnRef {TxnRef}, amount {Amount}.", order.MaDonHang, txnRef, order.TongTien);
        return Redirect(url);
    }

    // GET /thanh-toan/vnpay/return — VNPAY đưa khách về sau khi thanh toán hoặc hủy.
    [AllowAnonymous]
    [HttpGet("/thanh-toan/vnpay/return")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Return(CancellationToken cancellationToken)
    {
        var options = vnPay.Value;
        if (!options.HasCredentials)
        {
            TempData["OrderErr"] = NotConfiguredMessage;
            return Redirect("/don-hang");
        }
        if (!IsTrusted(options))
        {
            logger.LogWarning("VNPAY return rejected: invalid signature or TmnCode. TxnRef {TxnRef}.", Request.Query["vnp_TxnRef"].ToString());
            TempData["OrderErr"] = "Kết quả thanh toán không hợp lệ (sai chữ ký VNPAY). Đơn hàng chưa được ghi nhận thanh toán.";
            return Redirect("/don-hang");
        }

        var callback = VnPayLibrary.ReadCallback(Request.Query);
        DonHang? order;
        try
        {
            order = callback.CompactOrderCode == null ? null : await storefront.FindOrderForPaymentAsync(callback.CompactOrderCode, cancellationToken);
        }
        catch (Exception exception) when (ServiceErrors.IsUnavailable(exception, cancellationToken))
        {
            // Tải lại trang này (cùng tham số VNPAY) sẽ xử lý lại khi OrderService chạy lại.
            logger.LogWarning(exception, "OrderService is unavailable while handling VNPAY return {TxnRef}.", callback.TxnRef);
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
        if (order == null || order.PhuongThucThanhToan != PaymentMethods.Vnpay)
        {
            logger.LogWarning("VNPAY return {TxnRef}: no VNPAY order matches.", callback.TxnRef);
            TempData["OrderErr"] = "Không tìm thấy đơn hàng VNPAY khớp với giao dịch.";
            return Redirect("/don-hang");
        }

        if (!callback.IsSuccess)
        {
            logger.LogInformation("VNPAY payment for order {OrderCode} not completed: response {ResponseCode}, status {Status}, TxnRef {TxnRef}.",
                order.MaDonHang, callback.ResponseCode, callback.TransactionStatus, callback.TxnRef);
            if (order.TrangThaiThanhToan == "da_thanh_toan") return Redirect("/don-hang/thanh-cong/" + order.MaDonHang);
            TempData["OrderErr"] = "Thanh toán VNPAY chưa thành công: " + VnPayLibrary.Describe(callback.ResponseCode) + RetryHint;
            return Redirect("/don-hang/" + order.MaDonHang);
        }

        var result = await ConfirmAsync(callback, cancellationToken);
        switch (result.Outcome)
        {
            case QrPaymentOutcome.Paid or QrPaymentOutcome.AlreadyPaid:
                return Redirect("/don-hang/thanh-cong/" + order.MaDonHang);
            case QrPaymentOutcome.Unavailable:
                return StatusCode(StatusCodes.Status503ServiceUnavailable);
            case QrPaymentOutcome.AmountMismatch:
                TempData["OrderErr"] = "Số tiền thanh toán VNPAY không khớp với đơn hàng nên chưa được ghi nhận. Cửa hàng sẽ kiểm tra và liên hệ bạn.";
                return Redirect("/don-hang/" + order.MaDonHang);
            default:
                TempData["OrderErr"] = "Không ghi nhận được thanh toán VNPAY: " + result.Message;
                return Redirect("/don-hang/" + order.MaDonHang);
        }
    }

    // GET /thanh-toan/vnpay/ipn — VNPAY gọi ngầm (server tới server) để báo kết quả, kể cả khi khách đóng trình duyệt.
    // Trả lời theo chuẩn VNPAY: 00 đã nhận, 01 không thấy đơn, 02 đơn đã xác nhận trước đó, 04 sai số tiền,
    // 97 sai chữ ký, 99 lỗi khác (VNPAY sẽ gọi lại).
    [AllowAnonymous]
    [IgnoreAntiforgeryToken]
    [HttpGet("/thanh-toan/vnpay/ipn")]
    public async Task<IActionResult> Ipn(CancellationToken cancellationToken)
    {
        var options = vnPay.Value;
        if (!options.HasCredentials) return IpnResult("99", "Merchant not configured");
        if (!IsTrusted(options))
        {
            logger.LogWarning("VNPAY IPN rejected: invalid signature or TmnCode. TxnRef {TxnRef}.", Request.Query["vnp_TxnRef"].ToString());
            return IpnResult("97", "Invalid signature");
        }

        var callback = VnPayLibrary.ReadCallback(Request.Query);
        DonHang? order;
        try
        {
            order = callback.CompactOrderCode == null ? null : await storefront.FindOrderForPaymentAsync(callback.CompactOrderCode, cancellationToken);
        }
        catch (Exception exception) when (ServiceErrors.IsUnavailable(exception, cancellationToken))
        {
            logger.LogWarning(exception, "OrderService is unavailable while handling VNPAY IPN {TxnRef}.", callback.TxnRef);
            return IpnResult("99", "Unknown error");
        }
        if (order == null || order.PhuongThucThanhToan != PaymentMethods.Vnpay) return IpnResult("01", "Order not found");
        if (callback.Amount != order.TongTien) return IpnResult("04", "Invalid amount");
        if (order.TrangThaiThanhToan == "da_thanh_toan") return IpnResult("02", "Order already confirmed");

        if (!callback.IsSuccess)
        {
            // Giao dịch thất bại/khách hủy: đơn vẫn chờ thanh toán, chỉ ghi log và báo VNPAY đã nhận.
            logger.LogInformation("VNPAY IPN for order {OrderCode}: payment failed, response {ResponseCode}, status {Status}.",
                order.MaDonHang, callback.ResponseCode, callback.TransactionStatus);
            return IpnResult("00", "Confirm Success");
        }

        var result = await ConfirmAsync(callback, cancellationToken);
        return result.Outcome switch
        {
            QrPaymentOutcome.Paid => IpnResult("00", "Confirm Success"),
            QrPaymentOutcome.AlreadyPaid => IpnResult("02", "Order already confirmed"),
            QrPaymentOutcome.OrderNotFound => IpnResult("01", "Order not found"),
            QrPaymentOutcome.AmountMismatch => IpnResult("04", "Invalid amount"),
            QrPaymentOutcome.Unavailable => IpnResult("99", "Unknown error"),
            // Đơn đã hủy / mã giao dịch trùng: không ghi nhận được, admin đã được cảnh báo để hoàn tiền; VNPAY không cần gọi lại.
            _ => IpnResult("02", "Order already confirmed"),
        };
    }

    private Task<QrPaymentResult> ConfirmAsync(VnPayCallback callback, CancellationToken cancellationToken) =>
        processor.ConfirmAsync(
            callback.CompactOrderCode!, callback.Amount ?? 0, "VNP" + callback.TransactionNo, Request.QueryString.Value ?? "",
            simulated: false, cancellationToken, PaymentChannel.VnPay);

    // Chữ ký đúng và đúng mã website (TmnCode) của cửa hàng.
    private bool IsTrusted(VnPayOptions options) =>
        VnPayLibrary.VerifySignature(Request.Query, options.HashSecret)
        && string.Equals(Request.Query["vnp_TmnCode"].ToString(), options.TmnCode.Trim(), StringComparison.Ordinal);

    // VNPAY đọc đúng tên "RspCode"/"Message": giữ nguyên chữ hoa (Json() mặc định đổi thành "rspCode").
    private static readonly JsonSerializerOptions IpnJson = new();

    private static JsonResult IpnResult(string code, string message) => new(new { RspCode = code, Message = message }, IpnJson);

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
            logger.LogWarning(exception, "OrderService is unavailable while loading VNPAY order {OrderCode}.", ma);
            return (null, true);
        }
    }

    // Đơn VNPAY còn chờ xác nhận/chuẩn bị và chưa thanh toán.
    public static bool IsPayable(DonHang order) =>
        order.PhuongThucThanhToan == PaymentMethods.Vnpay
        && order.TrangThaiThanhToan is not ("da_thanh_toan" or "da_hoan_tien")
        && order.TrangThaiDonHang is ("cho_xac_nhan" or "dang_chuan_bi");
}
