namespace YukiGamingStore.Integrations.Users;

public sealed class UserApiModel
{
    public long Id { get; init; }
    public string FullName { get; init; } = "";
    public string Email { get; init; } = "";
    public string? Phone { get; init; }
    public DateTime? DateOfBirth { get; init; }
    public string? Gender { get; init; }
    public string? Avatar { get; init; }
    public string MembershipLevel { get; init; } = "bronze";
    public int LoyaltyPoints { get; init; }
    public string Role { get; init; } = "customer";
    public bool IsActive { get; init; }
    public DateTime? LastLoginAt { get; init; }
    public DateTime? CreatedAt { get; init; }
    public DateTime? EmailVerifiedAt { get; init; }
    public DateTime? DeletedAt { get; init; }
}

public sealed class UserSessionModel
{
    public long Id { get; init; }
    public string FullName { get; init; } = "";
    public string Email { get; init; } = "";
    public string Role { get; init; } = "customer";
    public string? Avatar { get; init; }
    public bool Active { get; init; }
    public string Stamp { get; init; } = "";
}

public sealed class UserApiResult
{
    public bool Success { get; init; }
    public string? Message { get; init; }
    public string? Field { get; init; }
    public UserApiModel? User { get; init; }
    // Đăng nhập: tài khoản đang bị tạm khóa tới lúc này; LockedAccountId có giá trị khi lần sai này vừa gây khóa.
    public DateTime? LockedUntil { get; init; }
    public long? LockedAccountId { get; init; }
}

public static class UserApi
{
    public static bool IsUnavailable(Exception exception, CancellationToken cancellationToken = default) =>
        exception is HttpRequestException or System.Text.Json.JsonException
        || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested);

    public const string UnavailableMessage = "Hệ thống tài khoản đang bận, vui lòng thử lại sau ít phút.";
}
