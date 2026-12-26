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

    [HttpGet("transaction/{transactionCode}")]
    [ProducesResponseType<PaymentDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PaymentDto>> GetByTransaction(
        string transactionCode,
        CancellationToken cancellationToken)
    {
        var payment = await paymentService.GetByTransactionAsync(transactionCode, cancellationToken);
        return payment is null ? NotFound() : Ok(payment);
    }

    // Đơn bị hủy: chờ -> thất bại, đã thu -> đã hoàn tiền (gọi sau khi phía đơn hàng đã hủy xong).
    [HttpPost("order/{orderId:long}/cancel")]
    public async Task<ActionResult<OrderPaymentResult>> CancelForOrder(long orderId, CancellationToken cancellationToken) =>
        Ok(await paymentService.CancelForOrderAsync(orderId, cancellationToken));

    // Đơn COD đã giao: ghi nhận đã thu tiền.
    [HttpPost("order/{orderId:long}/collected")]
    public async Task<ActionResult<OrderPaymentResult>> MarkCollected(long orderId, CancellationToken cancellationToken) =>
        Ok(await paymentService.MarkCollectedAsync(orderId, cancellationToken));

    // Đơn được duyệt hoàn tiền.
    [HttpPost("order/{orderId:long}/refund")]
    public async Task<ActionResult<OrderPaymentResult>> RefundForOrder(long orderId, CancellationToken cancellationToken) =>
        Ok(await paymentService.RefundForOrderAsync(orderId, cancellationToken));

    // Giữ mã giao dịch cho đơn này trước khi phía đơn hàng ghi "đã thanh toán".
    [HttpPost("{paymentId:long}/transaction")]
    public async Task<ActionResult<PaymentOperationResult>> ReserveTransaction(
        long paymentId, [FromBody] ReserveTransactionRequest request, CancellationToken cancellationToken) =>
        Ok(await paymentService.ReserveTransactionAsync(paymentId, request.TransactionCode, cancellationToken));

    [HttpPut("{paymentId:long}/status")]
    [ProducesResponseType<PaymentOperationResult>(StatusCodes.Status200OK)]
    public async Task<ActionResult<PaymentOperationResult>> UpdateStatus(
        long paymentId,
        [FromBody] UpdatePaymentStatusRequest request,
        CancellationToken cancellationToken) =>
        Ok(await paymentService.UpdateStatusAsync(paymentId, request, cancellationToken));
}
