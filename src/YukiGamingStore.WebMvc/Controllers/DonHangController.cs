using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.Helpers;
using YukiGamingStore.Integrations.Orders;
using YukiGamingStore.Models;

namespace YukiGamingStore.Controllers;

// Đơn hàng thuộc OrderService (Database per Service): mọi trang ở đây đọc/hủy đơn qua API.
// OrderService không phản hồi thì báo "Dịch vụ tạm thời gián đoạn" (503), không đọc/ghi thẳng bảng đơn.
// Yêu cầu hoàn tiền, thông báo, popup là dữ liệu của WebMvc.
public class DonHangController : Controller
{
    private readonly YukiDbContext _db;
    private readonly IOrderApiClient _orderApi;
    private readonly ILogger<DonHangController> _logger;

    public DonHangController(
        YukiDbContext db,
        IOrderApiClient orderApi,
        ILogger<DonHangController> logger)
    {
        _db = db;
        _orderApi = orderApi;
        _logger = logger;
    }

    // GET /don-hang/thanh-cong/{ma} — trang đặt hàng thành công, chỉ chủ đơn xem được.
    // Mã đơn ghép từ thời điểm đặt (SKT + ngày giờ) nên đoán được; nếu để công khai thì ai dò trúng mã
    // cũng xem được tên, số điện thoại, địa chỉ của khách.
    [HttpGet("/don-hang/thanh-cong/{ma}")]
    [Authorize]
    public async Task<IActionResult> Success(string ma, CancellationToken cancellationToken)
    {
        var uid = long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        ViewBag.PopupDatHang = await _db.PopupContents.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Ma == PopupContent.DatHang, cancellationToken);
        try
        {
            var apiOrder = await _orderApi.GetOrderAsync(ma, uid, cancellationToken);
            Response.Headers["X-Order-Source"] = "ApiGateway";
            if (apiOrder is null)
                return NotFound();
            return View(apiOrder.ToModel());
        }
        catch (Exception exception) when (IsOrderUnavailable(exception, cancellationToken))
        {
            return OrderUnavailable(exception, "Orders/Success");
        }
    }

    // GET /don-hang — lịch sử đơn hàng của tôi
    [HttpGet("/don-hang")]
    [Authorize]
    public async Task<IActionResult> Index(string? status, CancellationToken cancellationToken)
    {
        var uid = long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        try
        {
            var apiOrders = await _orderApi.GetUserOrdersAsync(uid, status, cancellationToken);
            ViewBag.Status = status ?? "";
            Response.Headers["X-Order-Source"] = "ApiGateway";
            return View(apiOrders.Select(order => order.ToModel()).ToList());
        }
        catch (Exception exception) when (IsOrderUnavailable(exception, cancellationToken))
        {
            return OrderUnavailable(exception, "Orders/Index");
        }
    }

    // GET /don-hang/{ma} — chi tiết đơn
    [HttpGet("/don-hang/{ma}")]
    [Authorize]
    public async Task<IActionResult> Show(string ma, CancellationToken cancellationToken)
    {
        var uid = long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        try
        {
            var apiOrder = await _orderApi.GetOrderAsync(ma, uid, cancellationToken);
            Response.Headers["X-Order-Source"] = "ApiGateway";
            if (apiOrder is null)
                return NotFound();
            var model = apiOrder.ToModel();
            ViewBag.HoanTra = await _db.YeuCauHoanTras.AsNoTracking()
                .FirstOrDefaultAsync(x => x.DonHangId == model.Id, cancellationToken);
            return View(model);
        }
        catch (Exception exception) when (IsOrderUnavailable(exception, cancellationToken))
        {
            return OrderUnavailable(exception, "Orders/Show");
        }
    }

    // GET /don-hang/{ma}/hoa-don — khách tải hóa đơn PDF của đơn mình (Helpers/InvoicePdf.cs).
    // Đọc đơn qua OrderService như trang chi tiết. Chỉ chủ đơn tải được.
    [HttpGet("/don-hang/{ma}/hoa-don")]
    [Authorize]
    public async Task<IActionResult> Invoice(string ma, [FromServices] IWebHostEnvironment env, CancellationToken cancellationToken)
    {
        var uid = long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        DonHang order;
        try
        {
            var apiOrder = await _orderApi.GetOrderAsync(ma, uid, cancellationToken);
            if (apiOrder is null) return NotFound();
            order = apiOrder.ToModel();
        }
        catch (Exception exception) when (IsOrderUnavailable(exception, cancellationToken))
        {
            return OrderUnavailable(exception, "Orders/Invoice");
        }
        return File(InvoicePdf.Build(order, Path.Combine(env.WebRootPath, "assets", "images", "logo-yuki-icon.png")),
            "application/pdf", InvoicePdf.FileName(order));
    }

    // POST /don-hang/{ma}/hoan-tra — khách gửi yêu cầu hoàn tiền/hoàn hàng cho đơn đã giao
    [HttpPost("/don-hang/{ma}/hoan-tra")]
    [Authorize]
    public async Task<IActionResult> RequestRefund(string ma, string lyDo, CancellationToken cancellationToken)
    {
        var uid = long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        DonHang don;
        try
        {
            var apiOrder = await _orderApi.GetOrderAsync(ma, uid, cancellationToken);
            if (apiOrder is null) return NotFound();
            don = apiOrder.ToModel();
        }
        catch (Exception exception) when (IsOrderUnavailable(exception, cancellationToken))
        {
            _logger.LogWarning(exception, "Order API through Gateway is unavailable. Orders/RequestRefund was not saved.");
            TempData["OrderErr"] = UnavailableMessage;
            return Redirect("/don-hang/" + ma);
        }

        if (string.IsNullOrWhiteSpace(lyDo))
        {
            TempData["OrderErr"] = "Vui lòng nhập lý do hoàn tiền/hoàn hàng.";
            return Redirect("/don-hang/" + ma);
        }
        if (lyDo.Trim().Length > 500)
        {
            TempData["OrderErr"] = "Lý do tối đa 500 ký tự.";
            return Redirect("/don-hang/" + ma);
        }
        if (don.TrangThaiDonHang != "da_giao")
        {
            TempData["OrderErr"] = "Chỉ có thể gửi yêu cầu hoàn tiền/hoàn hàng cho đơn đã giao.";
            return Redirect("/don-hang/" + ma);
        }
        if (!don.UpdatedAt.HasValue || don.UpdatedAt.Value < DateTime.Now.AddDays(-7))
        {
            TempData["OrderErr"] = "Đã quá 7 ngày kể từ khi nhận hàng nên không thể gửi yêu cầu.";
            return Redirect("/don-hang/" + ma);
        }
        if (await _db.YeuCauHoanTras.AnyAsync(x => x.DonHangId == don.Id, cancellationToken))
        {
            TempData["OrderErr"] = "Đơn hàng này đã có yêu cầu hoàn tiền/hoàn hàng trước đó.";
            return Redirect("/don-hang/" + ma);
        }

        _db.YeuCauHoanTras.Add(new YeuCauHoanTra
        {
            DonHangId = don.Id,
            TaiKhoanId = uid,
            LyDo = lyDo.Trim(),
            SoTienHoan = don.TongTien,
            TrangThai = "cho_duyet",
            CreatedAt = DateTime.Now,
        });

        _db.ThongBaos.Add(new ThongBao
        {
            DoiTuong = "admin", Loai = "hoan_tra",
            TieuDe = "Yêu cầu hoàn tiền/hoàn hàng — " + don.MaDonHang,
            NoiDung = $"Khách {don.TenNguoiNhan} vừa gửi yêu cầu hoàn tiền/hoàn hàng cho đơn {don.MaDonHang}.",
            Link = "/admin/hoan-tra",
            DaDoc = false, CreatedAt = DateTime.Now,
        });

        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Bấm gửi 2 lần liền: mỗi đơn chỉ 1 yêu cầu (db/31).
            _db.ChangeTracker.Clear();
            if (!await _db.YeuCauHoanTras.AnyAsync(x => x.DonHangId == don.Id, cancellationToken)) throw;
            TempData["OrderErr"] = "Đơn hàng này đã có yêu cầu hoàn tiền/hoàn hàng trước đó.";
            return Redirect("/don-hang/" + ma);
        }
        TempData["OrderMsg"] = "Đã gửi yêu cầu hoàn tiền/hoàn hàng. Shop sẽ xem xét và phản hồi sớm.";
        return Redirect("/don-hang/" + ma);
    }

    // POST /don-hang/{ma}/huy — hủy đơn
    [HttpPost("/don-hang/{ma}/huy")]
    [Authorize]
    public async Task<IActionResult> Cancel(string ma, CancellationToken cancellationToken)
    {
        var uid = long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        try
        {
            var result = await _orderApi.CancelAsync(ma, uid, cancellationToken);
            Response.Headers["X-Order-Source"] = "ApiGateway";
            if (result.Success)
                TempData["OrderMsg"] = result.Message ?? "Đã hủy đơn hàng.";
            else
                TempData["OrderErr"] = result.Message ?? "Đơn hàng không thể hủy.";
            return Redirect("/don-hang/" + ma);
        }
        catch (Exception exception) when (IsOrderUnavailable(exception, cancellationToken))
        {
            // Chỉ OrderService được hủy đơn (đổi trạng thái, trả kho, trả lượt mã, hủy thanh toán): không tự làm ở đây.
            _logger.LogWarning(exception, "Order API through Gateway is unavailable. Orders/Cancel did not cancel the order.");
            Response.Headers["X-Order-Source"] = "Unavailable";
            TempData["OrderErr"] = UnavailableMessage;
            return Redirect("/don-hang/" + ma);
        }
    }

    private const string UnavailableMessage = "Hệ thống đơn hàng tạm thời không phản hồi, vui lòng thử lại sau ít phút.";

    private IActionResult OrderUnavailable(Exception exception, string action)
    {
        _logger.LogWarning(exception, "Order API through Gateway is unavailable ({Action}).", action);
        Response.Headers["X-Order-Source"] = "Unavailable";
        return StatusCode(StatusCodes.Status503ServiceUnavailable);
    }

    private static bool IsOrderUnavailable(Exception exception, CancellationToken cancellationToken) =>
        exception is HttpRequestException
        || exception is JsonException
        || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested);
}
