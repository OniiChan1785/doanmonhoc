using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using YukiGamingStore.Models;

namespace YukiGamingStore.Helpers;

// Giữ cookie đăng nhập luôn khớp với tài khoản trong DB. Trước đây cookie sống 7 ngày dù tài khoản đã bị
// admin khóa, bị hạ quyền admin hay vừa đổi mật khẩu (kẻ lấy được cookie vẫn dùng tiếp được).
// Giờ mỗi request đối chiếu lại: tài khoản còn hoạt động, đúng quyền, và "dấu mật khẩu" (stamp) trong cookie
// trùng với mật khẩu hiện tại — đổi mật khẩu là mọi phiên cũ trên thiết bị khác bị đăng xuất.
public static class AccountSession
{
    public const string StampClaim = "stamp";

    // Kết quả đối chiếu được nhớ 30 giây để một trang nhiều ảnh/CSS không hỏi DB hàng chục lần.
    private static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(30);

    private sealed record State(bool Active, string Role, string Stamp);

    // Rút gọn từ chuỗi băm BCrypt (không phải mật khẩu thật); cookie vốn đã được mã hóa.
    public static string Stamp(string? passwordHash) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(passwordHash ?? "")))[..16];

    // Đăng nhập / cấp lại cookie. Luôn đọc tài khoản mới nhất từ DB (dữ liệu trả về từ UserService
    // không có chuỗi băm mật khẩu nên không tự tính stamp được).
    public static async Task SignInAsync(HttpContext http, YukiDbContext db, long accountId)
    {
        var tk = await db.TaiKhoans.AsNoTracking().FirstAsync(t => t.Id == accountId, http.RequestAborted);
        Forget(http.RequestServices, accountId);
        await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
            AccountClaims.CreatePrincipal(tk),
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
        var state = await services.GetRequiredService<IMemoryCache>().GetOrCreateAsync(CacheKey(id), async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheDuration;
            var row = await services.GetRequiredService<YukiDbContext>().TaiKhoans.AsNoTracking()
                .Where(t => t.Id == id)
                .Select(t => new { t.IsActive, t.DeletedAt, t.Role, t.MatKhau })
                .FirstOrDefaultAsync();
            return row == null ? null : new State(row.IsActive && row.DeletedAt == null, row.Role, Stamp(row.MatKhau));
        });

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
