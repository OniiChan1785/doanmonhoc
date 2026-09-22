using Microsoft.AspNetCore.Mvc;
using YukiGamingStore.OrderService.DTOs;
using YukiGamingStore.OrderService.Services;

namespace YukiGamingStore.OrderService.Controllers;

[ApiController]
[Route("api/orders")]
public sealed class OrdersController(IOrderService orderService) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType<OrderOperationResult>(StatusCodes.Status200OK)]
    public async Task<ActionResult<OrderOperationResult>> Create(
        [FromBody] CreateOrderRequest request,
        CancellationToken cancellationToken) =>
        Ok(await orderService.CreateAsync(request, cancellationToken));

    [HttpGet("user/{userId:long}")]
    [ProducesResponseType<IReadOnlyList<OrderDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<OrderDto>>> GetUserOrders(
        long userId,
        [FromQuery] string? status,
        CancellationToken cancellationToken) =>
        Ok(await orderService.GetUserOrdersAsync(userId, status, cancellationToken));

    [HttpGet("public/{orderCode}")]
    [ProducesResponseType<OrderDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<OrderDto>> GetPublicOrder(
        string orderCode,
        CancellationToken cancellationToken)
    {
        var order = await orderService.GetByCodeAsync(orderCode, null, cancellationToken);
        return order is null ? NotFound() : Ok(order);
    }

    [HttpGet("{orderCode}")]
    [ProducesResponseType<OrderDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<OrderDto>> GetOrder(
        string orderCode,
        [FromQuery] long userId,
        CancellationToken cancellationToken)
    {
        var order = await orderService.GetByCodeAsync(orderCode, userId, cancellationToken);
        return order is null ? NotFound() : Ok(order);
    }

    [HttpPost("{orderCode}/cancel")]
    [ProducesResponseType<OrderOperationResult>(StatusCodes.Status200OK)]
    public async Task<ActionResult<OrderOperationResult>> Cancel(
        string orderCode,
        [FromQuery] long userId,
        CancellationToken cancellationToken) =>
        Ok(await orderService.CancelAsync(orderCode, userId, cancellationToken));
}
