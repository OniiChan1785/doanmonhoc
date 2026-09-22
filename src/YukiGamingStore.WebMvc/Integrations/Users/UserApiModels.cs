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
}

public sealed class UserApiResult
{
    public bool Success { get; init; }
    public string? Message { get; init; }
    public string? Field { get; init; }
    public UserApiModel? User { get; init; }
}
