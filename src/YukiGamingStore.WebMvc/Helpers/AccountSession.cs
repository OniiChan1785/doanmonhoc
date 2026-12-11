using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Caching.Memory;
using YukiGamingStore.Integrations.Users;

namespace YukiGamingStore.Helpers;

// Giữ cookie đăng nhập luôn khớp với tài khoản. Mỗi request đối chiếu lại: tài khoản còn hoạt động, đúng quyền,
// và "dấu mật khẩu" (stamp) trong cookie trùng với mật khẩu hiện tại — đổi mật khẩu là mọi phiên cũ bị đăng xuất.
// Database per Service: dữ liệu tài khoản nằm ở database riêng của UserService, nên đối chiếu qua API
// api/users/{id}/session thay vì đọc bảng tai_khoans.
public static class AccountSession
{
    public const string StampClaim = "stamp";

    // Kết quả đối chiếu được nhớ 30 giây để một trang nhiều request không hỏi UserService hàng chục lần.
    private static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(30);

    private sealed record State(bool Active, string Role, string Stamp);

    // Đăng nhập / cấp lại cookie với thông tin mới nhất từ UserService.
    public static async Task SignInAsync(HttpContext http, long accountId)
    {
        var users = http.RequestServices.GetRequiredService<IUserApiClient>();
        var session = await users.GetSessionAsync(accountId, http.RequestAborted)
            ?? throw new InvalidOperationException($"Account {accountId} was not found at UserService.");
        Forget(http.RequestServices, accountId);
        await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
            AccountClaims.CreatePrincipal(session),
            new AuthenticationProperties { IsPersistent = true });
    }

    // Gọi sau khi admin khóa/sửa/xóa tài khoản để thay đổi có hiệu lực ngay, không đợi hết 30 giây.
    public static void Forget(IServiceProvider services, long accountId) =>
        services.GetRequiredService<IMemoryCache>().Remove(CacheKey(accountId));

    public static async Task ValidateAsync(CookieValidatePrincipalContext context)
    {
        var principal = context.Principal;
        if (principal?.Identity?.IsAuthenticated != true) return;

        if (!long.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id))
        {
            await RejectAsync(context);
            return;
        }

        var services = context.HttpContext.RequestServices;
        var cache = services.GetRequiredService<IMemoryCache>();
        if (!cache.TryGetValue(CacheKey(id), out State? state))
        {
            try
            {
                var session = await services.GetRequiredService<IUserApiClient>().GetSessionAsync(id, context.HttpContext.RequestAborted);
                state = session == null ? null : new State(session.Active, session.Role, session.Stamp);
                cache.Set(CacheKey(id), state, CacheDuration);
            }
            catch (Exception exception) when (UserApi.IsUnavailable(exception, context.HttpContext.RequestAborted))
            {
                // UserService tạm không phản hồi: giữ phiên đang có (không đăng xuất hàng loạt mọi khách) và không nhớ kết quả,
                // request sau hỏi lại. Đánh đổi: tài khoản vừa bị khóa vẫn dùng được cho tới khi UserService chạy lại.
                services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(AccountSession))
                    .LogWarning(exception, "UserService unavailable: keeping the session of account {AccountId} without re-checking.", id);
                return;
            }
        }

        if (state is null || !state.Active
            || state.Role != principal.FindFirstValue(ClaimTypes.Role)
            || state.Stamp != principal.FindFirstValue(StampClaim))
        {
            await RejectAsync(context);
        }
    }

    private static string CacheKey(long accountId) => $"account-session:{accountId}";

    private static async Task RejectAsync(CookieValidatePrincipalContext context)
    {
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    }
}
