using System.Net;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.UserService.Data;
using YukiGamingStore.UserService.DTOs;
using YukiGamingStore.UserService.Models;

namespace YukiGamingStore.UserService.Services;

public sealed class UserService(
    UserDbContext db,
    IEmailSender emailSender,
    ILogger<UserService> logger) : IUserService
{
    public async Task<UserOperationResult> LoginAsync(LoginRequest request, CancellationToken cancellationToken)
    {
        var email = request.Email?.Trim();
        if (string.IsNullOrWhiteSpace(email))
            return Failure("Vui lòng nhập email.", "email");
        if (string.IsNullOrWhiteSpace(request.Password))
            return Failure("Vui lòng nhập mật khẩu.", "password");

        var user = await db.TaiKhoans.FirstOrDefaultAsync(
            item => item.Email == email && item.DeletedAt == null,
            cancellationToken);
        if (user is null)
            return Failure("Email không tồn tại trong hệ thống.", "email");
        if (!user.IsActive)
            return Failure("Tài khoản đã bị khóa. Vui lòng liên hệ hỗ trợ.", "email");
        if (!BCrypt.Net.BCrypt.Verify(request.Password, user.MatKhau))
            return Failure("Mật khẩu không chính xác.", "password");

        user.LanDangNhapCuoi = DateTime.Now;
        await db.SaveChangesAsync(cancellationToken);
        return Success(user, "Đăng nhập thành công.");
    }

    public async Task<UserOperationResult> RegisterAsync(RegisterRequest request, CancellationToken cancellationToken)
    {
        var fullName = request.FullName?.Trim();
        var email = request.Email?.Trim();
        if (string.IsNullOrWhiteSpace(fullName))
            return Failure("Vui lòng nhập họ và tên.", "fullName");
        if (string.IsNullOrWhiteSpace(email))
            return Failure("Vui lòng nhập email.", "email");
        if (await db.TaiKhoans.AnyAsync(item => item.Email == email, cancellationToken))
            return Failure("Email này đã được đăng ký.", "email");
        if (string.IsNullOrEmpty(request.Password) || request.Password.Length < 8)
            return Failure("Mật khẩu tối thiểu 8 ký tự.", "password");

        var user = new TaiKhoan
        {
            HoTen = fullName,
            Email = email,
            MatKhau = BCrypt.Net.BCrypt.HashPassword(request.Password),
            SoDienThoai = request.Phone,
            Role = "customer",
            HangThanhVien = "bronze",
            DiemTichLuy = 0,
            IsActive = true,
            NgayTao = DateTime.Now
        };
        db.TaiKhoans.Add(user);
        await db.SaveChangesAsync(cancellationToken);
        return Success(user, "Đăng ký thành công.");
    }

    public async Task<UserDto?> GetByIdAsync(long userId, CancellationToken cancellationToken)
    {
        var user = await db.TaiKhoans.AsNoTracking().FirstOrDefaultAsync(
            item => item.Id == userId && item.DeletedAt == null,
            cancellationToken);
        return user is null ? null : Map(user);
    }

    public async Task<UserOperationResult> UpdateProfileAsync(
        long userId,
        UpdateProfileRequest request,
        CancellationToken cancellationToken)
    {
        var fullName = request.FullName?.Trim();
        var email = request.Email?.Trim();
        if (string.IsNullOrWhiteSpace(fullName))
            return Failure("Vui lòng nhập họ và tên.", "fullName");
        if (string.IsNullOrWhiteSpace(email))
            return Failure("Vui lòng nhập email.", "email");

        var user = await db.TaiKhoans.FirstOrDefaultAsync(
            item => item.Id == userId && item.DeletedAt == null,
            cancellationToken);
        if (user is null)
            return Failure("Không tìm thấy tài khoản.", "user");
        if (await db.TaiKhoans.AnyAsync(
            item => item.Id != userId && item.Email == email && item.DeletedAt == null,
            cancellationToken))
            return Failure("Email này đã được tài khoản khác sử dụng.", "email");

        user.HoTen = fullName;
        user.Email = email;
        user.SoDienThoai = request.Phone;
        user.NgaySinh = request.DateOfBirth;
        user.GioiTinh = request.Gender;
        await db.SaveChangesAsync(cancellationToken);
        return Success(user, "Đã cập nhật hồ sơ.");
    }

    public async Task<UserOperationResult> ChangePasswordAsync(
        long userId,
        ChangePasswordRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.NewPassword) || request.NewPassword.Length < 8)
            return Failure("Mật khẩu mới tối thiểu 8 ký tự.", "newPassword");

        var user = await db.TaiKhoans.FirstOrDefaultAsync(
            item => item.Id == userId && item.DeletedAt == null,
            cancellationToken);
        if (user is null)
            return Failure("Không tìm thấy tài khoản.", "user");
        if (string.IsNullOrWhiteSpace(request.CurrentPassword)
            || !BCrypt.Net.BCrypt.Verify(request.CurrentPassword, user.MatKhau))
            return Failure("Mật khẩu hiện tại không chính xác.", "currentPassword");

        user.MatKhau = BCrypt.Net.BCrypt.HashPassword(request.NewPassword);
        await db.SaveChangesAsync(cancellationToken);
        return Success(user, "Đã đổi mật khẩu.");
    }

    public async Task<UserOperationResult> ForgotPasswordAsync(
        ForgotPasswordRequest request,
        CancellationToken cancellationToken)
    {
        var email = request.Email?.Trim();
        if (string.IsNullOrWhiteSpace(email))
            return Failure("Vui lòng nhập email.", "email");

        var user = await db.TaiKhoans.FirstOrDefaultAsync(
            item => item.Email == email && item.DeletedAt == null,
            cancellationToken);
        if (user is null)
            return Failure("Email này chưa được đăng ký tài khoản.", "email");
        if (!user.IsActive)
            return Failure("Tài khoản này đã bị khóa. Vui lòng liên hệ hỗ trợ.", "email");

        var now = DateTime.Now;
        var last = await db.PasswordResetTokens
            .Where(item => item.TaiKhoanId == user.Id)
            .OrderByDescending(item => item.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (last is not null && (now - last.CreatedAt).TotalSeconds < OtpResendSeconds)
        {
            var wait = OtpResendSeconds - (int)(now - last.CreatedAt).TotalSeconds;
            return Failure($"Mã vừa được gửi. Vui lòng đợi {wait} giây rồi yêu cầu gửi lại.", "email");
        }

        var otp = RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
        var token = new PasswordResetToken
        {
            TaiKhoanId = user.Id,
            Token = otp,
            ExpiresAt = now.AddMinutes(10),
            CreatedAt = now
        };
        db.PasswordResetTokens.Add(token);
        await db.SaveChangesAsync(cancellationToken);

        try
        {
            await emailSender.SendAsync(
                user.Email,
                "Mã OTP đặt lại mật khẩu YukiGamingStore",
                $"""
                <p>Xin chào {WebUtility.HtmlEncode(user.HoTen)},</p>
                <p>Mã OTP đặt lại mật khẩu của bạn là:</p>
                <p style="font-size:28px;font-weight:bold;letter-spacing:4px;">{otp}</p>
                <p>Mã có hiệu lực trong 10 phút và chỉ được nhập sai tối đa 5 lần. Nếu bạn không yêu cầu đổi mật khẩu, hãy bỏ qua email này.</p>
                """,
                cancellationToken);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Could not send OTP email to {Email}.", user.Email);
            db.PasswordResetTokens.Remove(token);
            await db.SaveChangesAsync(cancellationToken);
            return Failure("Không gửi được email OTP: máy chủ email chưa được cấu hình đúng hoặc từ chối đăng nhập. Vui lòng liên hệ quản trị viên.", "email");
        }

        var at = user.Email.IndexOf('@');
        var masked = at > 0 ? user.Email[..Math.Min(2, at)] + "***" + user.Email[at..] : user.Email;
        return new UserOperationResult(true, $"Đã gửi mã OTP tới {masked}. Mã có hiệu lực 10 phút, nhớ kiểm tra cả thư mục Spam.", null, null);
    }

    private const int MaxOtpAttempts = 5;
    private const int OtpResendSeconds = 60;

    public async Task<UserOperationResult> ResetPasswordAsync(
        ResetPasswordRequest request,
        CancellationToken cancellationToken)
    {
        var email = request.Email?.Trim();
        if (string.IsNullOrWhiteSpace(email))
            return Failure("Vui lòng nhập email.", "email");
        if (string.IsNullOrWhiteSpace(request.Otp))
            return Failure("Vui lòng nhập mã OTP.", "otp");
        if (string.IsNullOrWhiteSpace(request.NewPassword) || request.NewPassword.Length < 8)
            return Failure("Mật khẩu mới tối thiểu 8 ký tự.", "newPassword");

        var user = await db.TaiKhoans.FirstOrDefaultAsync(
            item => item.Email == email && item.DeletedAt == null,
            cancellationToken);
        if (user is null)
            return Failure("Mã OTP không đúng hoặc đã hết hạn.", "otp");

        var now = DateTime.Now;
        var active = await db.PasswordResetTokens
            .Where(item => item.TaiKhoanId == user.Id && item.UsedAt == null && item.ExpiresAt > now)
            .OrderByDescending(item => item.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (active is null)
            return Failure("Mã OTP đã hết hạn hoặc chưa được yêu cầu. Hãy bấm gửi lại mã.", "otp");

        if (active.Token != request.Otp.Trim())
        {
            active.Attempts++;
            string message;
            if (active.Attempts >= MaxOtpAttempts)
            {
                active.UsedAt = now;
                message = $"Bạn đã nhập sai {MaxOtpAttempts} lần, mã này đã bị hủy. Hãy gửi lại mã mới.";
            }
            else
            {
                message = $"Mã OTP không đúng. Bạn còn {MaxOtpAttempts - active.Attempts} lần thử.";
            }
            await db.SaveChangesAsync(cancellationToken);
            return Failure(message, "otp");
        }

        user.MatKhau = BCrypt.Net.BCrypt.HashPassword(request.NewPassword);

        // Vô hiệu hoá mọi OTP khác đang chờ của tài khoản này.
        var pendingTokens = await db.PasswordResetTokens
            .Where(item => item.TaiKhoanId == user.Id && item.UsedAt == null)
            .ToListAsync(cancellationToken);
        foreach (var pending in pendingTokens)
            pending.UsedAt = now;

        await db.SaveChangesAsync(cancellationToken);
        return Success(user, "Đặt lại mật khẩu thành công. Vui lòng đăng nhập lại.");
    }

    private static UserDto Map(TaiKhoan user) => new(
        user.Id,
        user.HoTen,
        user.Email,
        user.SoDienThoai,
        user.NgaySinh,
        user.GioiTinh,
        user.Avatar,
        user.HangThanhVien,
        user.DiemTichLuy,
        user.Role,
        user.IsActive,
        user.LanDangNhapCuoi,
        user.NgayTao);

    private static UserOperationResult Success(TaiKhoan user, string message) =>
        new(true, message, null, Map(user));

    private static UserOperationResult Failure(string message, string field) =>
        new(false, message, field, null);
}
