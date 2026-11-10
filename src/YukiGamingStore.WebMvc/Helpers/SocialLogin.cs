using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.Models;

namespace YukiGamingStore.Helpers;

// Đăng nhập/đăng ký bằng Google/Facebook: tìm tài khoản theo email (chưa có thì tạo mới),
// rồi phát hành cookie với đúng bộ claim nội bộ như đăng nhập bằng mật khẩu.
public static class SocialLogin
{
    private sealed class SocialLoginException(string code) : Exception(code)
    {
        public string Code { get; } = code;
    }

    public static async Task LinkAccountAsync(OAuthCreatingTicketContext context)
    {
        var email = context.Principal?.FindFirstValue(ClaimTypes.Email)?.Trim();
        if (string.IsNullOrWhiteSpace(email))
            throw new SocialLoginException("no_email");

        var cancellationToken = context.HttpContext.RequestAborted;
        var db = context.HttpContext.RequestServices.GetRequiredService<YukiDbContext>();
        var tk = await db.TaiKhoans.FirstOrDefaultAsync(t => t.Email == email && t.DeletedAt == null, cancellationToken);
        if (tk is null)
        {
            tk = new TaiKhoan
            {
                HoTen = context.Principal!.FindFirstValue(ClaimTypes.Name) ?? email,
                Email = email,
                // Tài khoản mạng xã hội không có mật khẩu nội bộ: đặt hash ngẫu nhiên cho cột NOT NULL.
                // Muốn đăng nhập bằng mật khẩu thì dùng "Quên mật khẩu" để đặt mật khẩu qua OTP.
                MatKhau = BCrypt.Net.BCrypt.HashPassword(Guid.NewGuid().ToString("N")),
                Role = "customer",
                HangThanhVien = "bronze",
                IsActive = true,
                EmailVerifiedAt = DateTime.Now,
                NgayTao = DateTime.Now,
            };
            db.TaiKhoans.Add(tk);
        }
        else if (!tk.IsActive)
        {
            throw new SocialLoginException("locked");
        }

        tk.LanDangNhapCuoi = DateTime.Now;
        await db.SaveChangesAsync(cancellationToken);

        // Thay hẳn principal của Google/Facebook chứ không thêm claim vào: NameIdentifier của họ là
        // id bên ngoài (Google dài 21 chữ số), sẽ bị đọc nhầm thành id tài khoản ở giỏ hàng/đơn hàng.
        context.Principal = AccountClaims.CreatePrincipal(tk);
        context.Properties.IsPersistent = true;
        AccountSession.Forget(context.HttpContext.RequestServices, tk.Id);
    }

    // Khách bấm "Hủy" ở màn hình Google/Facebook, thiếu email, tài khoản bị khóa...: quay về trang
    // đăng nhập kèm mã lỗi thay vì văng trang lỗi. Chỉ truyền mã cố định, không truyền câu chữ
    // qua URL để kẻ xấu không gửi link hiển thị thông báo giả trên trang đăng nhập.
    public static Task RedirectOnFailure(RemoteFailureContext context, string provider)
    {
        var code = context.Failure is SocialLoginException ex ? ex.Code : "failed";
        context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>()
            .CreateLogger(typeof(SocialLogin))
            .LogWarning(context.Failure, "{Provider} login failed ({Code}).", provider, code);
        context.Response.Redirect($"/dang-nhap?social_error={code}&provider={provider}");
        context.HandleResponse();
        return Task.CompletedTask;
    }

    public static string? ErrorMessage(string? code, string? provider)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        var name = provider == "facebook" ? "Facebook" : "Google";
        return code switch
        {
            "not_configured" => $"Đăng nhập bằng {name} chưa được cấu hình.",
            "no_email" => $"Tài khoản {name} không cung cấp email. Vui lòng cho phép chia sẻ email hoặc đăng ký bằng email.",
            "locked" => "Tài khoản đã bị khóa. Vui lòng liên hệ hỗ trợ.",
            _ => $"Đăng nhập bằng {name} không thành công hoặc đã bị hủy. Vui lòng thử lại.",
        };
    }
}
