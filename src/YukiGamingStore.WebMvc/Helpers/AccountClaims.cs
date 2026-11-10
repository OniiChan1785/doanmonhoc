using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.Cookies;
using YukiGamingStore.Models;

namespace YukiGamingStore.Helpers;

// Bộ claim của cookie đăng nhập. Cả hệ thống đọc ClaimTypes.NameIdentifier như id trong bảng tai_khoans.
// tk phải là bản đọc từ DB (có MatKhau) vì stamp được tính từ chuỗi băm mật khẩu, xem AccountSession.
public static class AccountClaims
{
    public static ClaimsPrincipal CreatePrincipal(TaiKhoan tk) => new(new ClaimsIdentity(new List<Claim>
    {
        new(ClaimTypes.NameIdentifier, tk.Id.ToString()),
        new(ClaimTypes.Name, tk.HoTen),
        new(ClaimTypes.Email, tk.Email),
        new(ClaimTypes.Role, tk.Role),
        new("avatar", tk.Avatar ?? ""),
        new(AccountSession.StampClaim, AccountSession.Stamp(tk.MatKhau)),
    }, CookieAuthenticationDefaults.AuthenticationScheme));
}
