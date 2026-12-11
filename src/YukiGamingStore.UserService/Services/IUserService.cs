using YukiGamingStore.UserService.DTOs;

namespace YukiGamingStore.UserService.Services;

public interface IUserService
{
    Task<UserOperationResult> LoginAsync(LoginRequest request, CancellationToken cancellationToken);
    Task<UserOperationResult> RegisterAsync(RegisterRequest request, CancellationToken cancellationToken);
    Task<UserDto?> GetByIdAsync(long userId, CancellationToken cancellationToken);
    Task<UserOperationResult> UpdateProfileAsync(long userId, UpdateProfileRequest request, CancellationToken cancellationToken);
    Task<UserOperationResult> ChangePasswordAsync(long userId, ChangePasswordRequest request, CancellationToken cancellationToken);
    Task<UserOperationResult> ForgotPasswordAsync(ForgotPasswordRequest request, CancellationToken cancellationToken);
    Task<UserOperationResult> ResetPasswordAsync(ResetPasswordRequest request, CancellationToken cancellationToken);

    // Database per Service: WebMvc không còn đọc bảng tài khoản, các việc dưới đây trước làm thẳng trên database.
    Task<UserSessionDto?> GetSessionAsync(long userId, CancellationToken cancellationToken);
    Task<bool> EmailExistsAsync(string? email, long? exceptUserId, CancellationToken cancellationToken);
    Task<UserOperationResult> SocialLoginAsync(SocialLoginRequest request, CancellationToken cancellationToken);
    Task<IReadOnlyList<UserDto>> ListAsync(string? query, int take, CancellationToken cancellationToken);
    Task<IReadOnlyList<UserDto>> GetManyAsync(IReadOnlyCollection<long> ids, CancellationToken cancellationToken);
    Task<int> CountCustomersAsync(DateTime? from, DateTime? to, CancellationToken cancellationToken);
    Task<UserOperationResult> AdminCreateAsync(AdminCreateUserRequest request, CancellationToken cancellationToken);
    Task<UserOperationResult> AdminUpdateAsync(long userId, AdminUpdateUserRequest request, CancellationToken cancellationToken);
    Task<UserOperationResult> ToggleActiveAsync(long userId, CancellationToken cancellationToken);
    Task<UserOperationResult> DeleteAsync(long userId, CancellationToken cancellationToken);
}
