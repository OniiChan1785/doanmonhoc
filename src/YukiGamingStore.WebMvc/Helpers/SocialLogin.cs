using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.Models;

namespace YukiGamingStore.Helpers;

// Xử lý chung cho đăng nhập Google/Facebook: tìm tài khoản theo email, tạo mới nếu chưa có,
// rồi gắn claim nội bộ (Id, Role) vào principal để cookie phát hành đúng như đăng nhập thường.
public static class SocialLogin
{
    public static async Task LinkAccountAsync(HttpContext httpContext, ClaimsPrincipal externalPrincipal)
    {
        var email = externalPrincipal.FindFirstValue(ClaimTypes.Email);
        if (string.IsNullOrWhiteSpace(email))
            return;

        var hoTen = externalPrincipal.FindFirstValue(ClaimTypes.Name) ?? email;
        var db = httpContext.RequestServices.GetRequiredService<YukiDbContext>();

        var tk = await db.TaiKhoans.FirstOrDefaultAsync(t => t.Email == email && t.DeletedAt == null);
        if (tk is null)
        {
            tk = new TaiKhoan
            {
                HoTen = hoTen,
                Email = email,
                // Tài khoản đăng nhập qua mạng xã hội không dùng mật khẩu nội bộ:
                // đặt một hash ngẫu nhiên không ai biết để cột NOT NULL vẫn hợp lệ.
                MatKhau = BCrypt.Net.BCrypt.HashPassword(Guid.NewGuid().ToString("N")),
                Role = "customer",
                HangThanhVien = "bronze",
                IsActive = true,
                EmailVerifiedAt = DateTime.Now,
                NgayTao = DateTime.Now,
            };
            db.TaiKhoans.Add(tk);
            await db.SaveChangesAsync();
        }
        else if (!tk.IsActive)
        {
            throw new InvalidOperationException("Tài khoản đã bị khóa.");
        }

        tk.LanDangNhapCuoi = DateTime.Now;
        await db.SaveChangesAsync();

        var identity = (ClaimsIdentity)externalPrincipal.Identity!;
        identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, tk.Id.ToString()));
        identity.AddClaim(new Claim(ClaimTypes.Role, tk.Role));
    }
}
