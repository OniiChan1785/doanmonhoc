using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.Cookies;
using YukiGamingStore.Integrations.Users;

namespace YukiGamingStore.Helpers;

// Bộ claim của cookie đăng nhập. Cả hệ thống đọc ClaimTypes.NameIdentifier như id tài khoản (UserService).
// Stamp do UserService tính từ chuỗi băm mật khẩu (WebMvc không còn thấy chuỗi băm), xem AccountSession.
public static class AccountClaims
{
    public static ClaimsPrincipal CreatePrincipal(UserSessionModel session) => new(new ClaimsIdentity(new List<Claim>
    {
        new(ClaimTypes.NameIdentifier, session.Id.ToString()),
        new(ClaimTypes.Name, session.FullName),
        new(ClaimTypes.Email, session.Email),
        new(ClaimTypes.Role, session.Role),
        new("avatar", session.Avatar ?? ""),
        new(AccountSession.StampClaim, session.Stamp),
    }, CookieAuthenticationDefaults.AuthenticationScheme));
}
