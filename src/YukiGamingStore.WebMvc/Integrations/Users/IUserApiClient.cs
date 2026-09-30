namespace YukiGamingStore.Integrations.Users;

public interface IUserApiClient
{
    Task<UserApiResult> LoginAsync(string? email, string? password, CancellationToken cancellationToken);
    Task<UserApiResult> RegisterAsync(string? fullName, string? email, string? password, string? phone, CancellationToken cancellationToken);
    Task<UserApiModel?> GetByIdAsync(long userId, CancellationToken cancellationToken);
    Task<UserApiResult> UpdateProfileAsync(long userId, string? fullName, string? email, string? phone, DateTime? dateOfBirth, string? gender, CancellationToken cancellationToken);
    Task<UserApiResult> ChangePasswordAsync(long userId, string? currentPassword, string? newPassword, CancellationToken cancellationToken);
    Task<UserApiResult> ForgotPasswordAsync(string? email, CancellationToken cancellationToken);
    Task<UserApiResult> ResetPasswordAsync(string? email, string? otp, string? newPassword, CancellationToken cancellationToken);
}
