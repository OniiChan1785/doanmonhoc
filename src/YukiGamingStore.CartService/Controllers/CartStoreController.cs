using Microsoft.AspNetCore.Mvc;
using YukiGamingStore.CartService.DTOs;
using YukiGamingStore.CartService.Services;

namespace YukiGamingStore.CartService.Controllers;

// Giỏ hàng lưu ở CartService. Nằm dưới api/cart/... để đi qua route sẵn có của ApiGateway.
// cartKey: u-<tai_khoan_id> hoặc g-<32 hex> (WebMvc tạo và giữ trong cookie).
[ApiController]
[Route("api/cart/store/{cartKey}")]
public sealed class CartStoreController(ICartStoreService store) : ControllerBase
{
    [HttpGet]
    public Task<ActionResult<CartOperationResult>> Get(string cartKey, CancellationToken cancellationToken) =>
        Run(cartKey, () => store.GetAsync(cartKey, cancellationToken));

    [HttpPut]
    public Task<ActionResult<CartOperationResult>> Replace(
        string cartKey, [FromBody] CartSnapshotRequest request, [FromQuery] bool merge, CancellationToken cancellationToken) =>
        Run(cartKey, () => store.ReplaceAsync(cartKey, request, merge, cancellationToken));

    [HttpPost("items")]
    public Task<ActionResult<CartOperationResult>> AddItem(
        string cartKey, [FromBody] StoredAddItemRequest request, CancellationToken cancellationToken) =>
        Run(cartKey, () => store.AddItemAsync(cartKey, request, cancellationToken));

    [HttpPut("items/{itemId:int}")]
    public Task<ActionResult<CartOperationResult>> UpdateItem(
        string cartKey, int itemId, [FromBody] StoredQuantityRequest request, CancellationToken cancellationToken) =>
        Run(cartKey, () => store.UpdateItemAsync(cartKey, itemId, request.Quantity, cancellationToken));

    [HttpPost("items/{itemId:int}/remove")]
    public Task<ActionResult<CartOperationResult>> RemoveItem(string cartKey, int itemId, CancellationToken cancellationToken) =>
        Run(cartKey, () => store.RemoveItemAsync(cartKey, itemId, cancellationToken));

    [HttpPost("coupon")]
    public Task<ActionResult<CartOperationResult>> ApplyCoupon(
        string cartKey, [FromBody] StoredCouponRequest request, CancellationToken cancellationToken) =>
        Run(cartKey, () => store.ApplyCouponAsync(cartKey, request.Code, cancellationToken));

    [HttpPost("refresh")]
    public Task<ActionResult<CartOperationResult>> Refresh(string cartKey, CancellationToken cancellationToken) =>
        Run(cartKey, () => store.RefreshAsync(cartKey, cancellationToken));

    [HttpPost("clear")]
    public Task<ActionResult<CartOperationResult>> Clear(string cartKey, CancellationToken cancellationToken) =>
        Run(cartKey, () => store.ClearAsync(cartKey, cancellationToken));

    [HttpPost("merge")]
    public async Task<ActionResult<CartOperationResult>> Merge(
        string cartKey, [FromBody] MergeCartRequest request, CancellationToken cancellationToken)
    {
        if (!request.FromKey.StartsWith("g-", StringComparison.Ordinal) || request.FromKey == cartKey
            || !CartStoreService.IsValidKey(request.FromKey))
            return BadRequest(new CartOperationResult(false, "Mã giỏ cần gộp không hợp lệ.", null));
        return await Run(cartKey, () => store.MergeAsync(cartKey, request.FromKey, cancellationToken));
    }

    private async Task<ActionResult<CartOperationResult>> Run(string cartKey, Func<Task<CartOperationResult>> action)
    {
        if (!CartStoreService.IsValidKey(cartKey))
            return BadRequest(new CartOperationResult(false, "Mã giỏ hàng không hợp lệ.", null));
        return Ok(await action());
    }
}
