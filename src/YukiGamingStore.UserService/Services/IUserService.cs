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
}
