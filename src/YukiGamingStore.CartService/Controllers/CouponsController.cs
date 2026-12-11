using Microsoft.AspNetCore.Mvc;
using YukiGamingStore.CartService.DTOs;
using YukiGamingStore.CartService.Services;

namespace YukiGamingStore.CartService.Controllers;

// API mã giảm giá của CartService. Đặt dưới api/cart/... để đi qua route sẵn có của ApiGateway.
// Các service khác (OrderService, WebMvc) chỉ dùng mã qua đây, không đọc thẳng database của CartService.
[ApiController]
[Route("api/cart/coupons")]
public sealed class CouponsController(ICouponService coupons) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<CouponDto>>> List(CancellationToken cancellationToken) =>
        Ok(await coupons.ListAsync(cancellationToken));

    [HttpGet("{id:long}")]
    public async Task<ActionResult<CouponDto>> Get(long id, CancellationToken cancellationToken) =>
        await coupons.GetAsync(id, cancellationToken) is { } coupon ? Ok(coupon) : NotFound();

    [HttpPost]
    public async Task<ActionResult<CouponSaveResult>> Create([FromBody] SaveCouponRequest request, CancellationToken cancellationToken) =>
        Ok(await coupons.CreateAsync(request, cancellationToken));

    [HttpPut("{id:long}")]
    public async Task<ActionResult<CouponSaveResult>> Update(long id, [FromBody] SaveCouponRequest request, CancellationToken cancellationToken) =>
        Ok(await coupons.UpdateAsync(id, request, cancellationToken));

    [HttpPost("{id:long}/toggle")]
    public async Task<ActionResult<CouponSaveResult>> Toggle(long id, CancellationToken cancellationToken) =>
        Ok(await coupons.ToggleAsync(id, cancellationToken));

    // Chỉ kiểm tra, không giữ lượt (giỏ hàng, trang thanh toán).
    [HttpPost("check")]
    public async Task<ActionResult<CouponCheckResult>> Check([FromBody] CheckCouponRequest request, CancellationToken cancellationToken) =>
        Ok(await coupons.CheckAsync(request.Code, request.Subtotal, cancellationToken));

    // Bước 1 của saga đặt hàng: giữ 1 lượt cho mã đơn.
    [HttpPost("claim")]
    public async Task<ActionResult<CouponClaimResult>> Claim([FromBody] ClaimCouponRequest request, CancellationToken cancellationToken) =>
        Ok(await coupons.ClaimAsync(request, cancellationToken));

    // Bước bù trừ: trả lượt khi đặt đơn thất bại hoặc đơn bị hủy.
    [HttpPost("release")]
    public async Task<ActionResult<CouponReleaseResult>> Release([FromBody] ReleaseCouponRequest request, CancellationToken cancellationToken) =>
        Ok(await coupons.ReleaseAsync(request.OrderCode, cancellationToken));
}
