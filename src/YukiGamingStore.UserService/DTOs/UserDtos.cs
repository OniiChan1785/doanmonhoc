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
}

public sealed class UpdateProfileRequest
{
    public string? FullName { get; init; }
    public string? Email { get; init; }
    public string? Phone { get; init; }
    public DateTime? DateOfBirth { get; init; }
    public string? Gender { get; init; }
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
    DateTime? CreatedAt);

public sealed record UserOperationResult(
    bool Success,
    string? Message,
    string? Field,
    UserDto? User);
