using Microsoft.AspNetCore.Mvc;
using YukiGamingStore.PaymentService.DTOs;
using YukiGamingStore.PaymentService.Services;

namespace YukiGamingStore.PaymentService.Controllers;

[ApiController]
[Route("api/payments")]
public sealed class PaymentsController(IPaymentService paymentService) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType<PaymentOperationResult>(StatusCodes.Status200OK)]
    public async Task<ActionResult<PaymentOperationResult>> Create(
        [FromBody] CreatePaymentRequest request,
        CancellationToken cancellationToken) =>
        Ok(await paymentService.CreateAsync(request, cancellationToken));

    [HttpGet("order/{orderId:long}")]
    [ProducesResponseType<PaymentDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PaymentDto>> GetByOrder(
        long orderId,
        CancellationToken cancellationToken)
    {
        var payment = await paymentService.GetByOrderIdAsync(orderId, cancellationToken);
        return payment is null ? NotFound() : Ok(payment);
    }

    [HttpPut("{paymentId:long}/status")]
    [ProducesResponseType<PaymentOperationResult>(StatusCodes.Status200OK)]
    public async Task<ActionResult<PaymentOperationResult>> UpdateStatus(
        long paymentId,
        [FromBody] UpdatePaymentStatusRequest request,
        CancellationToken cancellationToken) =>
        Ok(await paymentService.UpdateStatusAsync(paymentId, request, cancellationToken));
}
