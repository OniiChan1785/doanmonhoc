using Microsoft.AspNetCore.Mvc;
using YukiGamingStore.OrderService.Models;
using YukiGamingStore.OrderService.Services;

namespace YukiGamingStore.OrderService.Controllers;

// API cho trang phía khách của WebMvc (cần khóa nội bộ như mọi /api/* của service).
[ApiController]
[Route("api/orders/storefront")]
public sealed class StorefrontOrdersController(StorefrontOrderService storefront) : ControllerBase
{
    [HttpGet("purchased")]
    public async Task<IActionResult> Purchased([FromQuery] long userId, [FromQuery] long productId, CancellationToken cancellationToken) =>
        Ok(new { purchased = await storefront.HasPurchasedAsync(userId, productId, cancellationToken) });

    [HttpGet("payment/{compactCode}")]
    public async Task<ActionResult<DonHang>> FindForPayment(string compactCode, CancellationToken cancellationToken) =>
        await storefront.FindForPaymentAsync(compactCode, cancellationToken) is { } order ? Ok(order) : NotFound();

    [HttpPost("{id:long}/paid")]
    public async Task<ActionResult<PaymentReceivedResult>> Paid(long id, CancellationToken cancellationToken) =>
        Ok(await storefront.MarkPaidAsync(id, cancellationToken));

    [HttpPost("{id:long}/start-preparing")]
    public async Task<IActionResult> StartPreparing(long id, CancellationToken cancellationToken) =>
        Ok(new { updated = await storefront.StartPreparingAsync(id, cancellationToken) });
}
