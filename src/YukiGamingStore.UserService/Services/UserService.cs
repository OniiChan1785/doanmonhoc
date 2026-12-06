using System.Net;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.UserService.Data;
using YukiGamingStore.UserService.DTOs;
using YukiGamingStore.UserService.Models;
using YukiGamingStore.Shared;

namespace YukiGamingStore.UserService.Services;

public sealed class UserService(
    UserDbContext db,
    IEmailSender emailSender,
    IHostEnvironment environment,
    ILogger<UserService> logger) : IUserService
{
    // Hash BCrypt của một chuỗi ngẫu nhiên, chỉ dùng để so khi email không tồn tại (luôn sai).
    private static readonly string DummyPasswordHash = BCrypt.Net.BCrypt.HashPassword(Guid.NewGuid().ToString("N"));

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
        // Email chưa đăng ký và sai mật khẩu trả CÙNG một câu, và vẫn chạy BCrypt (với hash giả) khi không có
        // tài khoản để thời gian trả lời như nhau: người gọi API không dò được email nào đã có tài khoản.
        // Kiểm tra mật khẩu TRƯỚC trạng thái khóa: chỉ người biết đúng mật khẩu mới biết tài khoản bị khóa.
        var passwordOk = BCrypt.Net.BCrypt.Verify(request.Password, user?.MatKhau ?? DummyPasswordHash);
        if (user is null || !passwordOk)
            return Failure(AccountRules.LoginFailedMessage, "password");
        if (!user.IsActive)
            return Failure("Tài khoản đã bị khóa. Vui lòng liên hệ hỗ trợ.", "email");

        user.LanDangNhapCuoi = DateTime.Now;
        await db.SaveChangesAsync(cancellationToken);
        return Success(user, "Đăng nhập thành công.");
    }

    public async Task<UserOperationResult> RegisterAsync(RegisterRequest request, CancellationToken cancellationToken)
    {
        var fullName = request.FullName?.Trim();
        var email = request.Email?.Trim();
        if (AccountRules.ValidateFullName(fullName) is { } nameError)
            return Failure(nameError, "fullName");
        if (!AccountRules.TryNormalizePhone(request.Phone, out var phone))
            return Failure(AccountRules.InvalidPhoneMessage, "phone");
        if (AccountRules.ValidateEmail(email) is { } emailError)
            return Failure(emailError, "email");
        if (AccountRules.ValidatePassword(request.Password) is { } passwordError)
            return Failure(passwordError, "password");
        if (await db.TaiKhoans.AnyAsync(item => item.Email == email, cancellationToken))
            return Failure("Email này đã được đăng ký.", "email");

        var user = new TaiKhoan
        {
            HoTen = fullName!,
            Email = email!,
            MatKhau = BCrypt.Net.BCrypt.HashPassword(request.Password),
            SoDienThoai = phone,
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
        if (AccountRules.ValidateProfile(fullName, request.Phone, request.DateOfBirth, request.Gender) is { } profileError)
            return Failure(profileError, "profile");
        if (AccountRules.ValidateEmail(email) is { } emailError)
            return Failure(emailError, "email");
        AccountRules.TryNormalizePhone(request.Phone, out var phone);

        var user = await db.TaiKhoans.FirstOrDefaultAsync(
            item => item.Id == userId && item.DeletedAt == null,
            cancellationToken);
        if (user is null)
            return Failure("Không tìm thấy tài khoản.", "user");
        if (await db.TaiKhoans.AnyAsync(
            item => item.Id != userId && item.Email == email && item.DeletedAt == null,
            cancellationToken))
            return Failure("Email này đã được tài khoản khác sử dụng.", "email");

        user.HoTen = fullName!;
        user.Email = email!;
        user.SoDienThoai = phone;
        user.NgaySinh = request.DateOfBirth;
        user.GioiTinh = string.IsNullOrEmpty(request.Gender) ? null : request.Gender;
        await db.SaveChangesAsync(cancellationToken);
        return Success(user, "Đã cập nhật hồ sơ.");
    }

    public async Task<UserOperationResult> ChangePasswordAsync(
        long userId,
        ChangePasswordRequest request,
        CancellationToken cancellationToken)
    {
        if (AccountRules.ValidatePassword(request.NewPassword) is { } passwordError)
            return Failure(passwordError, "newPassword");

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

        // Email chưa đăng ký, tài khoản bị khóa hay vừa gửi mã đều trả cùng một câu như khi gửi thành công,
        // để không lộ email nào có tài khoản. Chỉ khi thật sự gửi được mới tạo và gửi OTP.
        var generic = new UserOperationResult(true, AccountRules.ForgotPasswordGenericMessage, null, null);

        var user = await db.TaiKhoans.FirstOrDefaultAsync(
            item => item.Email == email && item.DeletedAt == null,
            cancellationToken);
        if (user is null || !user.IsActive)
            return generic;

        var now = DateTime.Now;
        var last = await db.PasswordResetTokens
            .Where(item => item.TaiKhoanId == user.Id)
            .OrderByDescending(item => item.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (last is not null && (now - last.CreatedAt).TotalSeconds < OtpResendSeconds)
            return generic;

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
            // Xóa mã chưa gửi được bằng CancellationToken.None: nếu lỗi là do bên gọi hủy request (hết thời gian chờ),
            // dùng lại token đã hủy sẽ làm lệnh xóa thất bại, để lại mã "mồ côi" chặn khách gửi lại trong 60 giây.
            db.PasswordResetTokens.Remove(token);
            await db.SaveChangesAsync(CancellationToken.None);
            // Email chưa đăng ký luôn nhận câu chung ở trên, nên nếu trả lỗi riêng ở đây thì người ngoài nhìn
            // khác biệt là biết email nào có tài khoản. Chỉ khi chạy Development mới báo lỗi rõ để nhóm cấu hình SMTP;
            // môi trường khác trả cùng câu chung, lỗi đã được ghi log mức Error cho quản trị viên.
            if (environment.IsDevelopment())
                return Failure("Không gửi được email OTP: máy chủ email chưa được cấu hình đúng hoặc từ chối đăng nhập (thông báo này chỉ hiện khi chạy Development).", "email");
            return generic;
        }

        return generic;
    }

    // Email không có tài khoản và tài khoản chưa yêu cầu mã nhận cùng một câu, không lộ email nào đã đăng ký.
    private const string OtpExpiredMessage = "Mã OTP đã hết hạn hoặc chưa được yêu cầu. Hãy bấm gửi lại mã.";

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
        if (AccountRules.ValidatePassword(request.NewPassword) is { } passwordError)
            return Failure(passwordError, "newPassword");

        var user = await db.TaiKhoans.FirstOrDefaultAsync(
            item => item.Email == email && item.DeletedAt == null,
            cancellationToken);
        if (user is null)
            return Failure(OtpExpiredMessage, "otp");

        var now = DateTime.Now;
        var active = await db.PasswordResetTokens
            .Where(item => item.TaiKhoanId == user.Id && item.UsedAt == null && item.ExpiresAt > now)
            .OrderByDescending(item => item.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (active is null)
            return Failure(OtpExpiredMessage, "otp");

        var tokenId = active.Id;
        if (active.Token != request.Otp.Trim())
        {
            // Đếm lần sai bằng 1 câu UPDATE có điều kiện (như trừ kho): nhiều request đoán mã gửi cùng lúc
            // không thể cùng đọc "còn lượt" rồi ghi đè nhau để thử quá 5 lần. Lần thứ 5 hủy luôn mã.
            var counted = await db.PasswordResetTokens
                .Where(item => item.Id == tokenId && item.UsedAt == null && item.Attempts < MaxOtpAttempts)
                .ExecuteUpdateAsync(setters => setters
                        .SetProperty(item => item.Attempts, item => item.Attempts + 1)
                        .SetProperty(item => item.UsedAt, item => item.Attempts + 1 >= MaxOtpAttempts ? now : item.UsedAt),
                    cancellationToken);
            var attempts = counted == 0
                ? MaxOtpAttempts
                : await db.PasswordResetTokens.AsNoTracking()
                    .Where(item => item.Id == tokenId)
                    .Select(item => item.Attempts)
                    .FirstAsync(cancellationToken);
            return Failure(attempts >= MaxOtpAttempts
                ? $"Bạn đã nhập sai {MaxOtpAttempts} lần, mã này đã bị hủy. Hãy gửi lại mã mới."
                : $"Mã OTP không đúng. Bạn còn {MaxOtpAttempts - attempts} lần thử.", "otp");
        }

        // Mã đúng: "giữ" mã bằng UPDATE có điều kiện trước khi đổi mật khẩu. Nếu cùng lúc mã vừa bị hủy
        // (sai đủ 5 lần ở request khác) hoặc vừa được dùng thì không đổi mật khẩu nữa.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var claimed = await db.PasswordResetTokens
            .Where(item => item.Id == tokenId && item.UsedAt == null && item.Attempts < MaxOtpAttempts && item.ExpiresAt > now)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.UsedAt, now), cancellationToken);
        if (claimed == 0)
            return Failure(OtpExpiredMessage, "otp");

        user.MatKhau = BCrypt.Net.BCrypt.HashPassword(request.NewPassword);

        // Vô hiệu hoá mọi OTP khác đang chờ của tài khoản này.
        var pendingTokens = await db.PasswordResetTokens
            .Where(item => item.TaiKhoanId == user.Id && item.UsedAt == null)
            .ToListAsync(cancellationToken);
        foreach (var pending in pendingTokens)
            pending.UsedAt = now;

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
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
