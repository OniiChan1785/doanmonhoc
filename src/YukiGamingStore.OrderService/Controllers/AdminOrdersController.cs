using Microsoft.AspNetCore.Mvc;
using YukiGamingStore.OrderService.Models;
using YukiGamingStore.OrderService.Services;

namespace YukiGamingStore.OrderService.Controllers;

// API quản trị đơn hàng cho trang admin của WebMvc (bắt buộc khóa nội bộ như mọi /api/*; phân quyền làm ở WebMvc).
[ApiController]
[Route("api/orders/admin")]
public sealed class AdminOrdersController(AdminOrderService admin, IOrderService orders) : ControllerBase
{
    [HttpGet("")]
    public async Task<ActionResult<List<DonHang>>> List(string? status, string? q, long? userId, int? take, CancellationToken cancellationToken) =>
        Ok(await admin.ListAsync(status, q, userId, take, cancellationToken));

    [HttpGet("{id:long}")]
    public async Task<ActionResult<DonHang>> Get(long id, CancellationToken cancellationToken) =>
        await admin.GetAsync(id, cancellationToken) is { } order ? Ok(order) : NotFound();

    [HttpGet("by-code/{code}")]
    public async Task<ActionResult<DonHang>> ByCode(string code, CancellationToken cancellationToken) =>
        await admin.GetByCodeAsync(code, cancellationToken) is { } order ? Ok(order) : NotFound();

    [HttpPost("by-ids")]
    public async Task<ActionResult<List<DonHang>>> ByIds([FromBody] AdminIdsRequest request, CancellationToken cancellationToken) =>
        Ok(await admin.ByIdsAsync(request.Ids ?? new List<long>(), cancellationToken));

    [HttpGet("dashboard")]
    public async Task<ActionResult<AdminDashboardDto>> Dashboard(DateTime from, DateTime to, DateTime previousFrom, CancellationToken cancellationToken) =>
        Ok(await admin.DashboardAsync(from, to, previousFrom, cancellationToken));

    [HttpGet("revenue")]
    public async Task<ActionResult<List<DonHang>>> Revenue(int year, CancellationToken cancellationToken) =>
        Ok(await admin.DeliveredInYearAsync(year, cancellationToken));

    [HttpPost("{id:long}/status")]
    public async Task<ActionResult<AdminStatusResult>> ChangeStatus(long id, [FromBody] AdminStatusRequest request, CancellationToken cancellationToken) =>
        Ok(await admin.ChangeStatusAsync(id, request.Expected, request.Status, cancellationToken));

    [HttpPost("{id:long}/refund-approved")]
    public async Task<ActionResult<AdminRefundResult>> ApproveRefund(long id, CancellationToken cancellationToken) =>
        Ok(await admin.ApproveRefundAsync(id, cancellationToken));

    // WebMvc gọi sau khi đã lưu xong phần của mình (thông báo, yêu cầu hoàn trả): báo kho, mã giảm giá, thanh toán ngay
    // thay vì chờ tác vụ nền. Trả về true khi mọi service đã xác nhận.
    [HttpPost("{id:long}/finish")]
    public async Task<ActionResult<bool>> Finish(long id, CancellationToken cancellationToken) =>
        Ok(await orders.FinishPendingAsync(id, cancellationToken));

    [HttpPost("{id:long}/shipping")]
    public async Task<ActionResult<AdminShippingResult>> Shipping(long id, [FromBody] AdminShippingRequest request, CancellationToken cancellationToken) =>
        Ok(await admin.UpdateShippingAsync(id, request.Carrier, request.TrackingCode, cancellationToken));
}
