using YukiGamingStore.Shared;

namespace YukiGamingStore.Helpers;

// Một quy tắc mật khẩu dùng chung cho đăng ký, quên mật khẩu, đổi mật khẩu và admin tạo/sửa tài khoản.
// Luật thật nằm ở src/Shared/AccountRules.cs (UserService dùng cùng file), lớp này giữ tên cũ cho code/view hiện có.
public static class PasswordPolicy
{
    public const int MinLength = AccountRules.PasswordMinLength;
    public const int MaxLength = AccountRules.PasswordMaxBytes;
    public const string Hint = AccountRules.PasswordHint;

    // Trả về câu báo lỗi, hoặc null nếu mật khẩu hợp lệ.
    public static string? Validate(string? password) => AccountRules.ValidatePassword(password);
}
