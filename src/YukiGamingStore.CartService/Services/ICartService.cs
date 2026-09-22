using YukiGamingStore.CartService.DTOs;

namespace YukiGamingStore.CartService.Services;

public interface ICartService
{
    Task<CartOperationResult> AddItemAsync(AddCartItemRequest request, CancellationToken cancellationToken);
    CartOperationResult UpdateItem(int itemId, UpdateCartItemRequest request);
    CartOperationResult RemoveItem(int itemId, CartSnapshotRequest request);
    CartOperationResult Calculate(CartSnapshotRequest request);
    Task<CartOperationResult> ApplyCouponAsync(ApplyCouponRequest request, CancellationToken cancellationToken);
}
