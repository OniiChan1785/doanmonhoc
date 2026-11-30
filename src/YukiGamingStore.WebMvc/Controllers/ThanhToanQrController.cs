using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.Helpers;
using YukiGamingStore.Integrations.Payments;
using YukiGamingStore.Models;

namespace YukiGamingStore.Controllers;

// Trang MÔ PHỎNG thanh toán QR cho đồ án, dùng chung cho "Chuyển khoản QR" (qr) và "Ví MoMo" (momo):
// không nối cổng thanh toán thật, không gọi API ngoài, không có tiền thật.
// Đặt hàng xong -> /thanh-toan/qr/{ma} (trạng thái "Chờ thanh toán") -> khách bấm "Tôi đã thanh toán" để giả lập
// callback thành công. Đây là đường DUY NHẤT ghi nhận đơn QR/MoMo đã thanh toán: mở/tải lại trang hay admin
// đổi trạng thái đơn đều không ghi "success" (admin không giao được đơn chưa trả, xem OrderStock.AwaitingOnlinePayment).
// Kết quả ghi qua PaymentService (PUT api/payments/{id}/status qua ApiGateway), PaymentService kiểm tra chuyển trạng
// thái và không cho ghi "success" cho đơn đã hủy. Gateway không phản hồi thì ghi thẳng DB cùng luật.
[Authorize]
public class ThanhToanQrController : Controller
{
    private readonly YukiDbContext _db;
    private readonly IPaymentApiClient _paymentApi;
    private readonly ILogger<ThanhToanQrController> _logger;

    public ThanhToanQrController(YukiDbContext db, IPaymentApiClient paymentApi, ILogger<ThanhToanQrController> logger)
    {
        _db = db;
        _paymentApi = paymentApi;
        _logger = logger;
    }

    // GET /thanh-toan/qr/{ma}
    [HttpGet("/thanh-toan/qr/{ma}")]
    public async Task<IActionResult> Index(string ma, CancellationToken cancellationToken)
    {
        var (order, redirect) = await LoadPayableOrderAsync(ma, cancellationToken);
        if (redirect != null) return redirect;
        return View("~/Views/Checkout/QrPayment.cshtml", order);
    }

    // POST /thanh-toan/qr/{ma}/xac-nhan — nút "Tôi đã thanh toán" (giả lập callback thành công của cổng thanh toán)
    [HttpPost("/thanh-toan/qr/{ma}/xac-nhan")]
    public async Task<IActionResult> Confirm(string ma, CancellationToken cancellationToken)
    {
        var (order, redirect) = await LoadPayableOrderAsync(ma, cancellationToken);
        if (redirect != null) return redirect;

        var payment = await _db.ThanhToans.AsNoTracking().FirstOrDefaultAsync(t => t.DonHangId == order!.Id, cancellationToken);
        if (payment == null)
        {
            TempData["QrError"] = "Không tìm thấy giao dịch thanh toán của đơn này. Vui lòng liên hệ cửa hàng.";
            return Redirect("/thanh-toan/qr/" + ma);
        }

        var transactionCode = "QRSIM" + DateTime.Now.ToString("yyMMddHHmmssfff");
        var callback = JsonSerializer.Serialize(new { mo_phong = true, phuong_thuc = order!.PhuongThucThanhToan, ket_qua = "success", thoi_gian = DateTime.Now });

        string? error;
        try
        {
            var result = await _paymentApi.UpdateStatusAsync(payment.Id, "success", transactionCode, callback, cancellationToken);
            Response.Headers["X-Payment-Source"] = "ApiGateway";
            error = result.Success ? null : result.Message ?? "Không cập nhật được thanh toán.";
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException
            || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            _logger.LogWarning(exception, "Payment API through Gateway is unavailable. QR payment simulation is using the database fallback.");
            Response.Headers["X-Payment-Source"] = "DatabaseFallback";
            error = await MarkPaidInDatabaseAsync(payment, transactionCode, callback, cancellationToken);
        }

        if (error != null)
        {
            TempData["QrError"] = error;
            return Redirect("/thanh-toan/qr/" + ma);
        }

        var now = DateTime.Now;
        var method = ViewHelpers.PaymentMethodText(order.PhuongThucThanhToan);
        _db.ThongBaos.Add(new ThongBao
        {
            TaiKhoanId = order.TaiKhoanId, DoiTuong = "customer", Loai = "thanh_toan",
            TieuDe = "Thanh toán thành công " + order.MaDonHang,
            NoiDung = $"Đơn {order.MaDonHang} đã được thanh toán {ViewHelpers.Vnd(order.TongTien)} qua {method} (mô phỏng).",
            Link = "/don-hang/" + order.MaDonHang, DaDoc = false, CreatedAt = now,
        });
        _db.ThongBaos.Add(new ThongBao
        {
            DoiTuong = "admin", Loai = "thanh_toan",
            TieuDe = "Đơn " + order.MaDonHang + " đã thanh toán",
            NoiDung = $"Khách {order.TenNguoiNhan} đã thanh toán {ViewHelpers.Vnd(order.TongTien)} qua {method} (mô phỏng) cho đơn {order.MaDonHang}.",
            Link = $"/admin/don-hang/{order.Id}", DaDoc = false, CreatedAt = now,
        });
        await _db.SaveChangesAsync(cancellationToken);
        return Redirect("/don-hang/thanh-cong/" + ma);
    }

    // Đơn của chính khách, thanh toán QR/MoMo, còn chờ xác nhận/chuẩn bị và chưa thanh toán; trường hợp khác trả về trang phù hợp.
    private async Task<(DonHang? Order, IActionResult? Redirect)> LoadPayableOrderAsync(string ma, CancellationToken cancellationToken)
    {
        var uid = long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var order = await _db.DonHangs.AsNoTracking()
            .FirstOrDefaultAsync(d => d.MaDonHang == ma && d.TaiKhoanId == uid && d.DeletedAt == null, cancellationToken);
        if (order == null) return (null, NotFound());
        if (!ViewHelpers.UsesQrPayment(order.PhuongThucThanhToan)) return (null, Redirect("/don-hang/" + ma));
        if (order.TrangThaiThanhToan == "da_thanh_toan") return (null, Redirect("/don-hang/thanh-cong/" + ma));
        if (order.TrangThaiDonHang is not ("cho_xac_nhan" or "dang_chuan_bi"))
        {
            TempData["OrderErr"] = "Đơn hàng này không còn chờ thanh toán.";
            return (null, Redirect("/don-hang/" + ma));
        }
        return (order, null);
    }

    // Dự phòng khi PaymentService/Gateway không phản hồi: cùng luật với PaymentService.UpdateStatusAsync
    // (pending/failed -> success; không ghi "đã thanh toán" cho đơn đã hủy). Trả về câu lỗi hoặc null.
    private async Task<string?> MarkPaidInDatabaseAsync(
        ThanhToan payment, string transactionCode, string callback, CancellationToken cancellationToken)
    {
        if (payment.TrangThai == "success") return null;
        if (payment.TrangThai is not ("pending" or "failed"))
            return $"Không thể chuyển thanh toán từ \"{payment.TrangThai}\" sang \"success\".";

        var now = DateTime.Now;
        var fromStatus = payment.TrangThai;
        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
        var orderRows = await _db.DonHangs
            .Where(d => d.Id == payment.DonHangId && d.TrangThaiDonHang != "da_huy" && d.TrangThaiDonHang != "da_hoan_tien")
            .ExecuteUpdateAsync(setters => setters.SetProperty(d => d.TrangThaiThanhToan, "da_thanh_toan"), cancellationToken);
        if (orderRows == 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            return "Đơn hàng đã hủy nên không thể ghi nhận thanh toán.";
        }
        var paymentRows = await _db.ThanhToans
            .Where(t => t.Id == payment.Id && t.TrangThai == fromStatus)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(t => t.TrangThai, "success")
                .SetProperty(t => t.MaGiaoDich, transactionCode)
                .SetProperty(t => t.DuLieuCallback, callback)
                .SetProperty(t => t.ThoiGianThanhToan, now)
                .SetProperty(t => t.UpdatedAt, now), cancellationToken);
        if (paymentRows == 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            return "Trạng thái thanh toán vừa thay đổi ở nơi khác, vui lòng tải lại trang.";
        }
        await transaction.CommitAsync(cancellationToken);
        return null;
    }
}
