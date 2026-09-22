using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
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

    // GET /don-hang/thanh-cong/{ma} — trang đặt hàng thành công (công khai)
    [HttpGet("/don-hang/thanh-cong/{ma}")]
    public async Task<IActionResult> Success(string ma, CancellationToken cancellationToken)
    {
        try
        {
            var apiOrder = await _orderApi.GetPublicOrderAsync(ma, cancellationToken);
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

        var don = await _db.DonHangs.FirstOrDefaultAsync(d => d.MaDonHang == ma);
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
            return View(apiOrder.ToModel());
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
        return View(don);
    }

    // POST /don-hang/{ma}/huy — hủy đơn
    [HttpPost("/don-hang/{ma}/huy")]
    [Authorize]
    [IgnoreAntiforgeryToken]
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

        var don = await _db.DonHangs.FirstOrDefaultAsync(d => d.MaDonHang == ma && d.TaiKhoanId == uid);
        if (don == null) return NotFound();
        if (don.TrangThaiDonHang is "cho_xac_nhan" or "dang_chuan_bi")
        {
            don.TrangThaiDonHang = "da_huy";
            don.UpdatedAt = DateTime.Now;
            await _db.SaveChangesAsync();
            TempData["OrderMsg"] = "Đã hủy đơn hàng.";
        }
        else
        {
            TempData["OrderErr"] = "Đơn hàng không thể hủy ở trạng thái hiện tại.";
        }
        return Redirect("/don-hang/" + ma);
    }

    private static bool IsOrderUnavailable(Exception exception, CancellationToken cancellationToken) =>
        exception is HttpRequestException
        || exception is JsonException
        || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested);
}
