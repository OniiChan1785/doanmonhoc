using Microsoft.AspNetCore.Mvc;
using YukiGamingStore.CartService.DTOs;
using YukiGamingStore.CartService.Services;

namespace YukiGamingStore.CartService.Controllers;

[ApiController]
[Route("api/cart")]
public sealed class CartController(ICartService cartService) : ControllerBase
{
    [HttpPost("items")]
    [ProducesResponseType<CartOperationResult>(StatusCodes.Status200OK)]
    public async Task<ActionResult<CartOperationResult>> AddItem(
        [FromBody] AddCartItemRequest request,
        CancellationToken cancellationToken) =>
        Ok(await cartService.AddItemAsync(request, cancellationToken));

    [HttpPut("items/{itemId:int}")]
    [ProducesResponseType<CartOperationResult>(StatusCodes.Status200OK)]
    public async Task<ActionResult<CartOperationResult>> UpdateItem(
        int itemId,
        [FromBody] UpdateCartItemRequest request,
        CancellationToken cancellationToken) =>
        Ok(await cartService.UpdateItemAsync(itemId, request, cancellationToken));

    [HttpPost("items/{itemId:int}/remove")]
    [ProducesResponseType<CartOperationResult>(StatusCodes.Status200OK)]
    public ActionResult<CartOperationResult> RemoveItem(
        int itemId,
        [FromBody] CartSnapshotRequest request) =>
        Ok(cartService.RemoveItem(itemId, request));

    [HttpPost("totals")]
    [ProducesResponseType<CartOperationResult>(StatusCodes.Status200OK)]
    public ActionResult<CartOperationResult> Calculate([FromBody] CartSnapshotRequest request) =>
        Ok(cartService.Calculate(request));

    // Đồng bộ giỏ với catalog (giá, tồn kho, ngừng bán) trước khi hiển thị giỏ hàng/trang thanh toán.
    [HttpPost("refresh")]
    [ProducesResponseType<CartOperationResult>(StatusCodes.Status200OK)]
    public async Task<ActionResult<CartOperationResult>> Refresh(
        [FromBody] CartSnapshotRequest request,
        CancellationToken cancellationToken) =>
        Ok(await cartService.RefreshAsync(request, cancellationToken));

    [HttpPost("coupon")]
    [ProducesResponseType<CartOperationResult>(StatusCodes.Status200OK)]
    public async Task<ActionResult<CartOperationResult>> ApplyCoupon(
        [FromBody] ApplyCouponRequest request,
        CancellationToken cancellationToken) =>
        Ok(await cartService.ApplyCouponAsync(request, cancellationToken));
}
