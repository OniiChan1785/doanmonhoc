namespace YukiGamingStore.UserService.DTOs;

public sealed class LoginRequest
{
    public string? Email { get; init; }
    public string? Password { get; init; }
}

public sealed class RegisterRequest
{
    public string? FullName { get; init; }
    public string? Email { get; init; }
    public string? Password { get; init; }
    public string? Phone { get; init; }
    // Khách đã nhập đúng mã OTP gửi tới email ở WebMvc trước khi tạo tài khoản.
    public bool EmailVerified { get; init; }
}

public sealed class UpdateProfileRequest
{
    public string? FullName { get; init; }
    public string? Email { get; init; }
    public string? Phone { get; init; }
    public DateTime? DateOfBirth { get; init; }
    public string? Gender { get; init; }
    // Đường dẫn ảnh đại diện mới (WebMvc lưu file), null = giữ ảnh cũ.
    public string? Avatar { get; init; }
}

public sealed class ChangePasswordRequest
{
    public string? CurrentPassword { get; init; }
    public string? NewPassword { get; init; }
}

public sealed class ForgotPasswordRequest
{
    public string? Email { get; init; }
}

public sealed class ResetPasswordRequest
{
    public string? Email { get; init; }
    public string? Otp { get; init; }
    public string? NewPassword { get; init; }
}

public sealed record UserDto(
    long Id,
    string FullName,
    string Email,
    string? Phone,
    DateTime? DateOfBirth,
    string? Gender,
    string? Avatar,
    string MembershipLevel,
    int LoyaltyPoints,
    string Role,
    bool IsActive,
    DateTime? LastLoginAt,
    DateTime? CreatedAt,
    DateTime? EmailVerifiedAt = null,
    DateTime? DeletedAt = null);

public sealed record UserOperationResult(
    bool Success,
    string? Message,
    string? Field,
    UserDto? User,
    // Đăng nhập: tài khoản đang bị tạm khóa tới lúc này (nhập sai mật khẩu nhiều lần).
    DateTime? LockedUntil = null,
    // Đăng nhập: lần sai này vừa làm tài khoản bị khóa (WebMvc báo cho chủ tài khoản), kèm id tài khoản.
    long? LockedAccountId = null);

// Dữ liệu để WebMvc cấp và đối chiếu cookie đăng nhập. Stamp rút từ chuỗi băm mật khẩu (không phải mật khẩu):
// đổi mật khẩu là stamp đổi, các phiên cũ bị đăng xuất.
public sealed record UserSessionDto(long Id, string FullName, string Email, string Role, string? Avatar, bool Active, string Stamp);

public sealed class SocialLoginRequest
{
    public string? Email { get; init; }
    public string? FullName { get; init; }
    public string? Picture { get; init; }
}

public sealed class AdminCreateUserRequest
{
    public string? FullName { get; init; }
    public string? Email { get; init; }
    public string? Password { get; init; }
    public string? Phone { get; init; }
    public string? Role { get; init; }
}

public sealed class AdminUpdateUserRequest
{
    public string? FullName { get; init; }
    public string? Email { get; init; }
    public string? Phone { get; init; }
    public string? Role { get; init; }
    public string? NewPassword { get; init; }
    public string? Avatar { get; init; }
}

public sealed class UserIdsRequest
{
    public List<long> Ids { get; init; } = new();
}
