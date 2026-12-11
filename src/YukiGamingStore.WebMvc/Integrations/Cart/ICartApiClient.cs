using YukiGamingStore.Models;

namespace YukiGamingStore.Integrations.Cart;

// Giỏ hàng lưu ở CartService (database YukiGamingStore_Cart), gọi qua ApiGateway: api/cart/store/{cartKey}/...
// cartKey do Helpers/CartStore.cs tạo: u-<tai_khoan_id> hoặc g-<32 hex>.
public interface ICartApiClient
{
    Task<CartApiResult> GetAsync(string cartKey, CancellationToken cancellationToken);
    Task<CartApiResult> AddItemAsync(string cartKey, long productId, int quantity, string? color, CancellationToken cancellationToken);
    Task<CartApiResult> UpdateItemAsync(string cartKey, int itemId, int quantity, CancellationToken cancellationToken);
    Task<CartApiResult> RemoveItemAsync(string cartKey, int itemId, CancellationToken cancellationToken);
    Task<CartApiResult> ApplyCouponAsync(string cartKey, string? code, CancellationToken cancellationToken);
    Task<CartApiResult> RefreshAsync(string cartKey, CancellationToken cancellationToken);
    // Đẩy bản trong session lên CartService (khách đã sửa giỏ lúc CartService tắt).
    // merge = false: ghi đè; merge = true: cộng vào giỏ đang lưu (bản session chưa từng lấy giỏ đã lưu về).
    Task<CartApiResult> ReplaceAsync(string cartKey, IReadOnlyList<CartItem> items, string? couponCode, decimal couponDiscount,
        bool merge, CancellationToken cancellationToken);
    Task<CartApiResult> ClearAsync(string cartKey, CancellationToken cancellationToken);
    // Gộp giỏ khách (fromKey = g-...) vào giỏ tài khoản cartKey.
    Task<CartApiResult> MergeAsync(string cartKey, string fromKey, CancellationToken cancellationToken);
}
