using System.Net;
using System.Text;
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
        // Tài khoản đang bị tạm khóa vì nhập sai nhiều lần thì không kiểm tra mật khẩu nữa.
        if (user?.KhoaDangNhapDen > DateTime.Now)
            return new UserOperationResult(false, AccountRules.LoginFailedMessage, "locked", null, user.KhoaDangNhapDen);
        // Email chưa đăng ký và sai mật khẩu trả CÙNG một câu, và vẫn chạy BCrypt (với hash giả) khi không có
        // tài khoản để thời gian trả lời như nhau: người gọi API không dò được email nào đã có tài khoản.
        // Kiểm tra mật khẩu TRƯỚC trạng thái khóa: chỉ người biết đúng mật khẩu mới biết tài khoản bị khóa.
        var passwordOk = BCrypt.Net.BCrypt.Verify(request.Password, user?.MatKhau ?? DummyPasswordHash);
        if (user is null)
            return Failure(AccountRules.LoginFailedMessage, "password");
        if (!passwordOk)
            return await LoginFailedAsync(user.Id, cancellationToken);
        if (!user.IsActive)
            return Failure("Tài khoản đã bị khóa. Vui lòng liên hệ hỗ trợ.", "email");

        user.LanDangNhapCuoi = DateTime.Now;
        user.SoLanDangNhapSai = 0;
        user.KhoaDangNhapDen = null;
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
        if (await db.TaiKhoans.AnyAsync(item => item.Email == email && item.DeletedAt == null, cancellationToken))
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
            EmailVerifiedAt = request.EmailVerified ? DateTime.Now : null,
            NgayTao = DateTime.Now
        };
        db.TaiKhoans.Add(user);
        if (!await TrySaveEmailAsync(email!, 0, cancellationToken))
            return Failure("Email này đã được đăng ký.", "email");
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
        if (!string.IsNullOrWhiteSpace(request.Avatar))
            user.Avatar = request.Avatar;
        if (!await TrySaveEmailAsync(email!, userId, cancellationToken))
            return Failure("Email này đã được tài khoản khác sử dụng.", "email");
        return Success(user, "Đã cập nhật hồ sơ.");
    }

    // 2 yêu cầu dùng cùng một email chạy song song đều qua được bước AnyAsync phía trên; chỉ mục duy nhất của database
    // (db/31) chỉ nhận 1. Trả false nếu email vừa bị tài khoản khác lấy; lỗi database khác thì ném tiếp.
    private async Task<bool> TrySaveEmailAsync(string email, long ownId, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            if (await db.TaiKhoans.AnyAsync(
                item => item.Id != ownId && item.Email == email && item.DeletedAt == null, cancellationToken))
                return false;
            throw;
        }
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
            // Chỉ lưu bản băm (BCrypt, có muối) như mật khẩu: ai đọc được database cũng không lấy được mã 6 số còn hạn.
            Token = BCrypt.Net.BCrypt.HashPassword(otp),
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

    // Mã lưu dạng chữ thường từ bản code cũ (chỉ sống 10 phút) coi như sai: khách bấm gửi lại mã.
    private static bool OtpMatches(string otp, string stored) =>
        stored.StartsWith("$2", StringComparison.Ordinal) && BCrypt.Net.BCrypt.Verify(otp, stored);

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
        if (!OtpMatches(request.Otp.Trim(), active.Token))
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
        // Đã chứng minh là chủ email: mở khóa đăng nhập luôn.
        user.SoLanDangNhapSai = 0;
        user.KhoaDangNhapDen = null;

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

    // ---------- Khóa đăng nhập khi nhập sai mật khẩu ----------
    private const int MaxFailedLogins = 5;
    private static readonly TimeSpan LoginLockDuration = TimeSpan.FromMinutes(15);

    // Đếm lần sai bằng UPDATE cộng dồn (nhiều request sai cùng lúc không ghi đè nhau); đủ 5 lần thì khóa 15 phút.
    // Chỉ request làm khóa thật sự (UPDATE có điều kiện trả 1 dòng) mới báo LockedAccountId để WebMvc gửi thông báo một lần.
    private async Task<UserOperationResult> LoginFailedAsync(long userId, CancellationToken cancellationToken)
    {
        await db.TaiKhoans.Where(item => item.Id == userId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.SoLanDangNhapSai, item => item.SoLanDangNhapSai + 1), cancellationToken);
        var until = DateTime.Now.Add(LoginLockDuration);
        var locked = await db.TaiKhoans.Where(item => item.Id == userId && item.SoLanDangNhapSai >= MaxFailedLogins)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(item => item.SoLanDangNhapSai, 0)
                .SetProperty(item => item.KhoaDangNhapDen, until), cancellationToken);
        if (locked == 0)
            return Failure(AccountRules.LoginFailedMessage, "password");
        logger.LogWarning("Account {AccountId} locked until {Until} after {Count} failed logins.", userId, until, MaxFailedLogins);
        return new UserOperationResult(false, AccountRules.LoginFailedMessage, "locked", null, until, userId);
    }

    // ---------- Phiên đăng nhập của WebMvc ----------
    public async Task<UserSessionDto?> GetSessionAsync(long userId, CancellationToken cancellationToken)
    {
        var user = await db.TaiKhoans.AsNoTracking().FirstOrDefaultAsync(item => item.Id == userId, cancellationToken);
        return user is null
            ? null
            : new UserSessionDto(user.Id, user.HoTen, user.Email, user.Role, user.Avatar,
                user.IsActive && user.DeletedAt == null, Stamp(user.MatKhau));
    }

    // Rút gọn từ chuỗi băm BCrypt (giữ đúng công thức cũ của WebMvc để cookie đang có vẫn hợp lệ).
    private static string Stamp(string? passwordHash) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(passwordHash ?? "")))[..16];

    public Task<bool> EmailExistsAsync(string? email, long? exceptUserId, CancellationToken cancellationToken)
    {
        var normalized = email?.Trim() ?? "";
        return db.TaiKhoans.AnyAsync(item => item.Email == normalized && item.DeletedAt == null && (exceptUserId == null || item.Id != exceptUserId), cancellationToken);
    }

    // ---------- Đăng nhập Google/Facebook ----------
    // WebMvc đã xác thực với Google/Facebook (và kiểm tra email đã xác minh); ở đây tìm tài khoản theo email, chưa có thì tạo.
    // Lỗi trả mã cố định trong Field: "locked" (tài khoản bị khóa), "admin_password" (quản trị/nhân viên chỉ dùng mật khẩu).
    public async Task<UserOperationResult> SocialLoginAsync(SocialLoginRequest request, CancellationToken cancellationToken)
    {
        var email = request.Email?.Trim();
        if (string.IsNullOrWhiteSpace(email))
            return Failure("Thiếu email.", "no_email");
        var picture = string.IsNullOrWhiteSpace(request.Picture) ? null : request.Picture;
        var user = await db.TaiKhoans.FirstOrDefaultAsync(item => item.Email == email && item.DeletedAt == null, cancellationToken);
        if (user is null)
        {
            user = new TaiKhoan
            {
                HoTen = string.IsNullOrWhiteSpace(request.FullName) ? email : request.FullName.Trim(),
                Email = email,
                // Tài khoản mạng xã hội không có mật khẩu nội bộ: đặt hash ngẫu nhiên cho cột NOT NULL.
                MatKhau = BCrypt.Net.BCrypt.HashPassword(Guid.NewGuid().ToString("N")),
                Avatar = picture,
                Role = "customer",
                HangThanhVien = "bronze",
                IsActive = true,
                EmailVerifiedAt = DateTime.Now,
                NgayTao = DateTime.Now
            };
            db.TaiKhoans.Add(user);
        }
        else if (!user.IsActive)
            return Failure("Tài khoản đã bị khóa.", "locked");
        else if (user.Role is "admin" or StaffRole)
            return Failure("Tài khoản quản trị chỉ đăng nhập bằng mật khẩu.", "admin_password");
        else if (string.IsNullOrWhiteSpace(user.Avatar) && picture != null)
            user.Avatar = picture; // không ghi đè ảnh khách đã tự tải lên

        user.LanDangNhapCuoi = DateTime.Now;
        // Bấm đăng nhập 2 lần lúc chưa có tài khoản: lần sau vướng email duy nhất thì dùng tài khoản lần đầu vừa tạo.
        if (!await TrySaveEmailAsync(email, user.Id, cancellationToken))
            return await SocialLoginAsync(request, cancellationToken);
        return Success(user, "Đăng nhập thành công.");
    }

    // ---------- Quản trị tài khoản (trang admin của WebMvc) ----------
    private const string StaffRole = "staff";
    private static bool IsValidRole(string? role) => role is "customer" or "admin" or StaffRole;
    private const string InvalidRoleMessage = "Vai trò không hợp lệ (chỉ có Khách hàng hoặc Quản trị viên).";

    public async Task<IReadOnlyList<UserDto>> ListAsync(string? query, int take, CancellationToken cancellationToken)
    {
        var users = db.TaiKhoans.AsNoTracking().Where(item => item.DeletedAt == null);
        if (!string.IsNullOrWhiteSpace(query))
            users = users.Where(item => item.HoTen.Contains(query) || item.Email.Contains(query));
        var list = await users.OrderByDescending(item => item.NgayTao).Take(Math.Clamp(take, 1, 1000)).ToListAsync(cancellationToken);
        return list.Select(Map).ToList();
    }

    // Tra tên/email/ảnh theo danh sách id (trang đơn hàng, đánh giá, phiếu nhập...). Lấy cả tài khoản đã xóa để đơn cũ vẫn có tên.
    public async Task<IReadOnlyList<UserDto>> GetManyAsync(IReadOnlyCollection<long> ids, CancellationToken cancellationToken)
    {
        var wanted = ids.Distinct().Take(500).ToList();
        if (wanted.Count == 0)
            return Array.Empty<UserDto>();
        var list = await db.TaiKhoans.AsNoTracking().Where(item => wanted.Contains(item.Id)).ToListAsync(cancellationToken);
        return list.Select(Map).ToList();
    }

    public Task<int> CountCustomersAsync(DateTime? from, DateTime? to, CancellationToken cancellationToken) =>
        db.TaiKhoans.CountAsync(item => item.Role == "customer" && item.DeletedAt == null
            && (from == null || item.NgayTao >= from) && (to == null || item.NgayTao < to), cancellationToken);

    public async Task<UserOperationResult> AdminCreateAsync(AdminCreateUserRequest request, CancellationToken cancellationToken)
    {
        var fullName = request.FullName?.Trim();
        var email = request.Email?.Trim();
        if (string.IsNullOrWhiteSpace(fullName) || string.IsNullOrWhiteSpace(email))
            return Failure("Vui lòng nhập họ tên và email.", "fullName");
        if (AccountRules.ValidateEmail(email) is { } emailError)
            return Failure(emailError, "email");
        if (AccountRules.ValidateFullName(fullName) is { } nameError)
            return Failure(nameError, "fullName");
        if (!AccountRules.TryNormalizePhone(request.Phone, out var phone))
            return Failure(AccountRules.InvalidPhoneMessage, "phone");
        if (!IsValidRole(request.Role))
            return Failure(InvalidRoleMessage, "role");
        if (await db.TaiKhoans.AnyAsync(item => item.Email == email && item.DeletedAt == null, cancellationToken))
            return Failure("Email này đã được sử dụng.", "email");
        if (AccountRules.ValidatePassword(request.Password) is { } passwordError)
            return Failure(passwordError, "password");

        var user = new TaiKhoan
        {
            HoTen = fullName,
            Email = email,
            MatKhau = BCrypt.Net.BCrypt.HashPassword(request.Password),
            SoDienThoai = phone,
            Role = request.Role!,
            HangThanhVien = "bronze",
            IsActive = true,
            NgayTao = DateTime.Now
        };
        db.TaiKhoans.Add(user);
        if (!await TrySaveEmailAsync(email, 0, cancellationToken))
            return Failure("Email này đã được sử dụng.", "email");
        return Success(user, "Đã thêm tài khoản.");
    }

    public async Task<UserOperationResult> AdminUpdateAsync(long userId, AdminUpdateUserRequest request, CancellationToken cancellationToken)
    {
        var user = await db.TaiKhoans.FirstOrDefaultAsync(item => item.Id == userId && item.DeletedAt == null, cancellationToken);
        if (user is null)
            return Failure("Không tìm thấy tài khoản.", "user");
        var fullName = request.FullName?.Trim();
        var email = request.Email?.Trim();
        if (string.IsNullOrWhiteSpace(fullName) || string.IsNullOrWhiteSpace(email))
            return Failure("Vui lòng nhập họ tên và email.", "fullName");
        if (AccountRules.ValidateEmail(email) is { } emailError)
            return Failure(emailError, "email");
        if (AccountRules.ValidateFullName(fullName) is { } nameError)
            return Failure(nameError, "fullName");
        if (!AccountRules.TryNormalizePhone(request.Phone, out var phone))
            return Failure(AccountRules.InvalidPhoneMessage, "phone");
        if (await db.TaiKhoans.AnyAsync(item => item.Id != userId && item.Email == email && item.DeletedAt == null, cancellationToken))
            return Failure("Email này đã được tài khoản khác sử dụng.", "email");
        if (!IsValidRole(request.Role))
            return Failure(InvalidRoleMessage, "role");
        var passwordChanged = !string.IsNullOrWhiteSpace(request.NewPassword);
        if (passwordChanged && AccountRules.ValidatePassword(request.NewPassword) is { } passwordError)
            return Failure(passwordError, "password");

        user.HoTen = fullName;
        user.Email = email;
        user.SoDienThoai = phone;
        if (user.Role != "admin") // không hạ quyền tài khoản admin
            user.Role = request.Role!;
        if (passwordChanged)
        {
            user.MatKhau = BCrypt.Net.BCrypt.HashPassword(request.NewPassword);
            user.SoLanDangNhapSai = 0;
            user.KhoaDangNhapDen = null;
        }
        if (!string.IsNullOrWhiteSpace(request.Avatar))
            user.Avatar = request.Avatar;
        if (!await TrySaveEmailAsync(email, userId, cancellationToken))
            return Failure("Email này đã được tài khoản khác sử dụng.", "email");
        return Success(user, "Đã cập nhật tài khoản.");
    }

    // Khóa/mở khóa và xóa (mềm) không áp dụng cho tài khoản admin.
    public async Task<UserOperationResult> ToggleActiveAsync(long userId, CancellationToken cancellationToken)
    {
        var user = await db.TaiKhoans.FirstOrDefaultAsync(item => item.Id == userId && item.DeletedAt == null, cancellationToken);
        if (user is null || user.Role == "admin")
            return Failure("Không đổi được trạng thái tài khoản này.", "user");
        user.IsActive = !user.IsActive;
        await db.SaveChangesAsync(cancellationToken);
        return Success(user, user.IsActive ? "Đã mở khóa tài khoản." : "Đã khóa tài khoản.");
    }

    public async Task<UserOperationResult> DeleteAsync(long userId, CancellationToken cancellationToken)
    {
        var user = await db.TaiKhoans.FirstOrDefaultAsync(item => item.Id == userId, cancellationToken);
        if (user is null || user.Role == "admin")
            return Failure("Không xóa được tài khoản này.", "user");
        user.DeletedAt ??= DateTime.Now;
        user.IsActive = false;
        await db.SaveChangesAsync(cancellationToken);
        return Success(user, "Đã xóa tài khoản.");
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
        user.NgayTao,
        user.EmailVerifiedAt,
        user.DeletedAt);

    private static UserOperationResult Success(TaiKhoan user, string message) =>
        new(true, message, null, Map(user));

    private static UserOperationResult Failure(string message, string field) =>
        new(false, message, field, null);
}
