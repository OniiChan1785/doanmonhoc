using YukiGamingStore.CartService.DTOs;

namespace YukiGamingStore.CartService.Services;

public interface ICartService
{
    Task<CartOperationResult> AddItemAsync(AddCartItemRequest request, CancellationToken cancellationToken);
    Task<CartOperationResult> UpdateItemAsync(int itemId, UpdateCartItemRequest request, CancellationToken cancellationToken);
    CartOperationResult RemoveItem(int itemId, CartSnapshotRequest request);
    CartOperationResult Calculate(CartSnapshotRequest request);
    Task<CartOperationResult> ApplyCouponAsync(ApplyCouponRequest request, CancellationToken cancellationToken);
    Task<CartOperationResult> RefreshAsync(CartSnapshotRequest request, CancellationToken cancellationToken);
}
