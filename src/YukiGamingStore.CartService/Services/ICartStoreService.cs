using YukiGamingStore.CartService.DTOs;

namespace YukiGamingStore.CartService.Services;

// Giỏ hàng lưu trong database của CartService, theo mã giỏ (u-<id> hoặc g-<32 hex>).
public interface ICartStoreService
{
    Task<CartOperationResult> GetAsync(string cartKey, CancellationToken cancellationToken);
    Task<CartOperationResult> AddItemAsync(string cartKey, StoredAddItemRequest request, CancellationToken cancellationToken);
    Task<CartOperationResult> UpdateItemAsync(string cartKey, int itemId, int quantity, CancellationToken cancellationToken);
    Task<CartOperationResult> RemoveItemAsync(string cartKey, int itemId, CancellationToken cancellationToken);
    Task<CartOperationResult> ApplyCouponAsync(string cartKey, string? code, CancellationToken cancellationToken);
    Task<CartOperationResult> RefreshAsync(string cartKey, CancellationToken cancellationToken);
    // merge = true: cộng các dòng gửi lên vào giỏ đang lưu thay vì ghi đè.
    Task<CartOperationResult> ReplaceAsync(string cartKey, CartSnapshotRequest snapshot, bool merge, CancellationToken cancellationToken);
    Task<CartOperationResult> ClearAsync(string cartKey, CancellationToken cancellationToken);
    Task<CartOperationResult> MergeAsync(string cartKey, string fromKey, CancellationToken cancellationToken);
}
