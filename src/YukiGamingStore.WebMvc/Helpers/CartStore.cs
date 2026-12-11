using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using YukiGamingStore.Integrations.Cart;
using YukiGamingStore.Models;

namespace YukiGamingStore.Helpers;

// Giỏ hàng do CartService lưu (database YukiGamingStore_Cart). Session của WebMvc chỉ giữ BẢN SAO:
//   - để vẽ ngăn kéo giỏ/đếm số món mà không phải gọi API ở mọi trang;
//   - để vẫn bán được khi CartService tắt: sửa trên bản sao, đánh dấu "chưa đẩy", CartService chạy lại thì đẩy lên.
// Mã giỏ: u-<tai_khoan_id> khi đã đăng nhập, g-<32 hex> cho khách (mã nằm trong cookie yuki_cart, 30 ngày).
// Khách thêm hàng rồi mới đăng nhập: lần đồng bộ kế tiếp gộp giỏ khách vào giỏ tài khoản.
public static class CartStore
{
    public const string GuestCookie = "yuki_cart";
    private const string OwnerKey = "cart_owner";   // bản sao trong session là của giỏ nào
    private const string SyncedKey = "cart_synced"; // "1": bản sao lấy từ CartService (đẩy lên thì ghi đè được)
    private const string DirtyKey = "cart_dirty";   // "1": bản sao đã sửa lúc CartService tắt, chưa đẩy lên

    public static string Key(HttpContext http)
    {
        var uid = http.User?.FindFirstValue(ClaimTypes.NameIdentifier);
        return long.TryParse(uid, out var id) && id > 0 ? $"u-{id}" : GuestKey(http, create: true)!;
    }

    // Trước mọi thao tác với CartService: đẩy bản sửa lúc CartService tắt (nếu có), rồi bảo đảm bản sao
    // trong session là của giỏ hiện tại. Trả true nếu vừa lấy giỏ hiện tại từ CartService.
    // Ném HttpRequestException... nếu CartService không phản hồi.
    public static async Task<bool> SyncAsync(HttpContext http, ICartApiClient api, CancellationToken cancellationToken)
    {
        var session = http.Session;
        var key = Key(http);
        var owner = session.GetString(OwnerKey);
        if (owner is not null && session.GetString(DirtyKey) == "1")
        {
            var pushed = await api.ReplaceAsync(owner, CartHelper.GetCart(session), CartHelper.CouponCode(session),
                CartHelper.CouponDiscount(session), merge: session.GetString(SyncedKey) != "1", cancellationToken);
            Save(http, owner, Require(pushed));
        }
        if (owner == key && session.GetString(SyncedKey) == "1")
            return false;

        // Đã đăng nhập mà còn giỏ khách (bản sao hiện tại hoặc cookie): gộp vào giỏ tài khoản.
        string? guest = null;
        if (key.StartsWith("u-", StringComparison.Ordinal))
            guest = owner?.StartsWith("g-", StringComparison.Ordinal) == true ? owner : GuestKey(http, create: false);
        var result = guest is not null
            ? await api.MergeAsync(key, guest, cancellationToken)
            : await api.GetAsync(key, cancellationToken);
        Save(http, key, Require(result));
        return true;
    }

    // Đọc giỏ cho các trang chỉ xem (ngăn kéo, số món, trang thanh toán). CartService tắt thì dùng bản sao đang có.
    // fresh = true: luôn lấy lại giỏ đang lưu (lúc đặt hàng), không tin bản sao.
    public static async Task<List<CartItem>> LoadAsync(HttpContext http, ICartApiClient api, ILogger logger,
        CancellationToken cancellationToken, bool fresh = false)
    {
        try
        {
            if (!await SyncAsync(http, api, cancellationToken) && fresh)
            {
                var key = Key(http);
                Save(http, key, Require(await api.GetAsync(key, cancellationToken)));
            }
        }
        catch (Exception exception) when (IsUnavailable(exception, cancellationToken))
        {
            logger.LogWarning(exception, "CartService is unavailable. Showing the cart copy kept in Session.");
        }
        return CartHelper.GetCart(http.Session);
    }

    // Lưu trạng thái CartService trả về vào bản sao.
    public static void Save(HttpContext http, string cartKey, CartStateApiModel state)
    {
        var session = http.Session;
        CartHelper.SaveCart(session, state.ToModels());
        if (string.IsNullOrWhiteSpace(state.CouponCode))
            CartHelper.ClearCoupon(session);
        else
            CartHelper.SetCoupon(session, state.CouponCode, state.CouponDiscount);
        session.SetString(OwnerKey, cartKey);
        session.SetString(SyncedKey, "1");
        session.Remove(DirtyKey);
    }

    // Bản sao vừa bị sửa mà CartService không nhận được (đang tắt): đánh dấu để lần sau đẩy lên.
    public static void MarkDirty(HttpContext http)
    {
        var session = http.Session;
        if (session.GetString(OwnerKey) is null)
            session.SetString(OwnerKey, Key(http));
        session.SetString(DirtyKey, "1");
    }

    // Đặt hàng xong: làm trống giỏ ở bản sao và ở CartService (CartService tắt thì đẩy lên sau).
    public static async Task ClearAsync(HttpContext http, ICartApiClient api, ILogger logger, CancellationToken cancellationToken)
    {
        CartHelper.SaveCart(http.Session, new List<CartItem>());
        CartHelper.ClearCoupon(http.Session);
        MarkDirty(http);
        try
        {
            await SyncAsync(http, api, cancellationToken);
        }
        catch (Exception exception) when (IsUnavailable(exception, cancellationToken))
        {
            logger.LogWarning(exception, "CartService is unavailable. The cart will be cleared when it is back.");
        }
    }

    public static bool IsUnavailable(Exception exception, CancellationToken cancellationToken) =>
        exception is HttpRequestException or JsonException
        || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested);

    private static CartStateApiModel Require(CartApiResult result) =>
        result.Success && result.Data is not null
            ? result.Data
            : throw new HttpRequestException("CartService returned no cart: " + result.Message);

    private static string? GuestKey(HttpContext http, bool create)
    {
        if (http.Request.Cookies.TryGetValue(GuestCookie, out var token) && IsGuestToken(token))
            return "g-" + token;
        if (http.Items.TryGetValue(GuestCookie, out var created) && created is string pending)
            return "g-" + pending; // vừa tạo trong chính request này
        if (!create)
            return null;

        var value = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        http.Items[GuestCookie] = value;
        http.Response.Cookies.Append(GuestCookie, value, new CookieOptions
        {
            HttpOnly = true,
            IsEssential = true,
            SameSite = SameSiteMode.Lax,
            Secure = http.Request.IsHttps,
            Path = "/",
            Expires = DateTimeOffset.UtcNow.AddDays(30)
        });
        return "g-" + value;
    }

    private static bool IsGuestToken(string? value) =>
        value is { Length: 32 } && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
}
