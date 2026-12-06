using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.Helpers;
using YukiGamingStore.Integrations.Orders;
using YukiGamingStore.Models;

namespace YukiGamingStore.Controllers;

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
            _logger.LogWarning(exception,
                "Order API through Gateway is unavailable. Orders/Success is using the database fallback.");
            Response.Headers["X-Order-Source"] = "DatabaseFallback";
        }

        var don = await _db.DonHangs.FirstOrDefaultAsync(d => d.MaDonHang == ma && d.TaiKhoanId == uid);
        if (don == null) return NotFound();
        return View(don);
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
            _logger.LogWarning(exception,
                "Order API through Gateway is unavailable. Orders/Index is using the database fallback.");
            Response.Headers["X-Order-Source"] = "DatabaseFallback";
        }

        var q = _db.DonHangs.Include(d => d.ChiTiets)
            .Where(d => d.TaiKhoanId == uid && d.DeletedAt == null);
        if (!string.IsNullOrEmpty(status)) q = q.Where(d => d.TrangThaiDonHang == status);
        var list = await q.OrderByDescending(d => d.Id).ToListAsync();
        ViewBag.Status = status ?? "";
        return View(list);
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
            _logger.LogWarning(exception,
                "Order API through Gateway is unavailable. Orders/Show is using the database fallback.");
            Response.Headers["X-Order-Source"] = "DatabaseFallback";
        }

        var don = await _db.DonHangs.Include(d => d.ChiTiets)
            .FirstOrDefaultAsync(d => d.MaDonHang == ma && d.TaiKhoanId == uid);
        if (don == null) return NotFound();
        ViewBag.HoanTra = await _db.YeuCauHoanTras.AsNoTracking()
            .FirstOrDefaultAsync(x => x.DonHangId == don.Id, cancellationToken);
        return View(don);
    }

    // GET /don-hang/{ma}/hoa-don — khách tải hóa đơn PDF của đơn mình (Helpers/InvoicePdf.cs).
    // Đọc đơn qua OrderService như trang chi tiết; Gateway không phản hồi thì đọc thẳng database. Chỉ chủ đơn tải được.
    [HttpGet("/don-hang/{ma}/hoa-don")]
    [Authorize]
    public async Task<IActionResult> Invoice(string ma, [FromServices] IWebHostEnvironment env, CancellationToken cancellationToken)
    {
        var uid = long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        DonHang? order = null;
        try
        {
            var apiOrder = await _orderApi.GetOrderAsync(ma, uid, cancellationToken);
            if (apiOrder is null) return NotFound();
            order = apiOrder.ToModel();
        }
        catch (Exception exception) when (IsOrderUnavailable(exception, cancellationToken))
        {
            _logger.LogWarning(exception, "Order API through Gateway is unavailable. Orders/Invoice is using the database fallback.");
            order = await _db.DonHangs.AsNoTracking().Include(d => d.ChiTiets)
                .FirstOrDefaultAsync(d => d.MaDonHang == ma && d.TaiKhoanId == uid && d.DeletedAt == null, cancellationToken);
        }
        if (order == null) return NotFound();
        return File(InvoicePdf.Build(order, Path.Combine(env.WebRootPath, "assets", "images", "logo-yuki-icon.png")),
            "application/pdf", InvoicePdf.FileName(order));
    }

    // POST /don-hang/{ma}/hoan-tra — khách gửi yêu cầu hoàn tiền/hoàn hàng cho đơn đã giao
    [HttpPost("/don-hang/{ma}/hoan-tra")]
    [Authorize]
    public async Task<IActionResult> RequestRefund(string ma, string lyDo, CancellationToken cancellationToken)
    {
        var uid = long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var don = await _db.DonHangs.FirstOrDefaultAsync(d => d.MaDonHang == ma && d.TaiKhoanId == uid, cancellationToken);
        if (don == null) return NotFound();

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

        await _db.SaveChangesAsync(cancellationToken);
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
            _logger.LogWarning(exception,
                "Order API through Gateway is unavailable. Orders/Cancel is using the database fallback.");
            Response.Headers["X-Order-Source"] = "DatabaseFallback";
        }

        var don = await _db.DonHangs.AsNoTracking().Include(d => d.ChiTiets)
            .FirstOrDefaultAsync(d => d.MaDonHang == ma && d.TaiKhoanId == uid, cancellationToken);
        if (don == null) return NotFound();

        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
        // Đổi trạng thái có điều kiện: bấm hủy 2 lần liên tiếp thì chỉ lần đầu được hoàn kho.
        var now = DateTime.Now;
        var cancelled = await _db.DonHangs
            .Where(d => d.Id == don.Id && (d.TrangThaiDonHang == "cho_xac_nhan" || d.TrangThaiDonHang == "dang_chuan_bi"))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(d => d.TrangThaiDonHang, "da_huy")
                .SetProperty(d => d.UpdatedAt, now), cancellationToken);
        if (cancelled == 0)
        {
            TempData["OrderErr"] = "Đơn hàng không thể hủy ở trạng thái hiện tại.";
            return Redirect("/don-hang/" + ma);
        }

        await OrderStock.ReleaseAsync(_db, don.ChiTiets, cancellationToken);

        // Giống OrderService.CancelAsync: trả lượt mã giảm giá và vô hiệu thanh toán còn "pending".
        await OrderStock.ReleaseCouponAndPaymentAsync(_db, don, cancellationToken);

        // Giống OrderService.CancelAsync: báo admin biết khách tự hủy.
        _db.ThongBaos.Add(new ThongBao
        {
            DoiTuong = "admin",
            Loai = "trang_thai_don",
            TieuDe = "Khách hủy đơn " + don.MaDonHang,
            NoiDung = $"Khách {don.TenNguoiNhan} đã tự hủy đơn {don.MaDonHang}. Tồn kho và lượt mã giảm giá đã được hoàn lại.",
            Link = $"/admin/don-hang/{don.Id}",
            DaDoc = false,
            CreatedAt = now,
        });
        await _db.SaveChangesAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        TempData["OrderMsg"] = "Đã hủy đơn hàng.";
        return Redirect("/don-hang/" + ma);
    }

    private static bool IsOrderUnavailable(Exception exception, CancellationToken cancellationToken) =>
        exception is HttpRequestException
        || exception is JsonException
        || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested);
}
