namespace YukiGamingStore.Integrations.Users;

// Gọi UserService qua ApiGateway (api/users). Bảng tài khoản nằm trong database riêng của UserService
// (Database per Service): WebMvc không còn đọc/ghi thẳng tai_khoans, mọi thao tác tài khoản đi qua đây.
public interface IUserApiClient
{
    Task<UserApiResult> LoginAsync(string? email, string? password, CancellationToken cancellationToken);
    Task<UserApiResult> RegisterAsync(string? fullName, string? email, string? password, string? phone, bool emailVerified, CancellationToken cancellationToken);
    Task<UserApiModel?> GetByIdAsync(long userId, CancellationToken cancellationToken);
    Task<UserApiResult> UpdateProfileAsync(long userId, string? fullName, string? email, string? phone, DateTime? dateOfBirth, string? gender, string? avatar, CancellationToken cancellationToken);
    Task<UserApiResult> ChangePasswordAsync(long userId, string? currentPassword, string? newPassword, CancellationToken cancellationToken);
    Task<UserApiResult> ForgotPasswordAsync(string? email, CancellationToken cancellationToken);
    Task<UserApiResult> ResetPasswordAsync(string? email, string? otp, string? newPassword, CancellationToken cancellationToken);

    // Cookie đăng nhập: thông tin để cấp cookie và đối chiếu mỗi request (còn hoạt động, đúng quyền, stamp mật khẩu).
    Task<UserSessionModel?> GetSessionAsync(long userId, CancellationToken cancellationToken);
    Task<bool> EmailExistsAsync(string email, CancellationToken cancellationToken);
    Task<UserApiResult> SocialLoginAsync(string email, string? fullName, string? picture, CancellationToken cancellationToken);

    // Trang admin.
    Task<IReadOnlyList<UserApiModel>> ListAsync(string? query, int take, CancellationToken cancellationToken);
    Task<IReadOnlyList<UserApiModel>> GetManyAsync(IEnumerable<long> ids, CancellationToken cancellationToken);
    Task<int> CountCustomersAsync(DateTime? from, DateTime? to, CancellationToken cancellationToken);
    Task<UserApiResult> AdminCreateAsync(string? fullName, string? email, string? password, string? phone, string? role, CancellationToken cancellationToken);
    Task<UserApiResult> AdminUpdateAsync(long userId, string? fullName, string? email, string? phone, string? role, string? newPassword, string? avatar, CancellationToken cancellationToken);
    Task<UserApiResult> ToggleActiveAsync(long userId, CancellationToken cancellationToken);
    Task<UserApiResult> DeleteAsync(long userId, CancellationToken cancellationToken);
}
