namespace YukiGamingStore.Helpers;

// Một quy tắc mật khẩu dùng chung cho đăng ký, quên mật khẩu, đổi mật khẩu và admin tạo/sửa tài khoản.
public static class PasswordPolicy
{
    public const int MinLength = 8;

    // BCrypt chỉ dùng 72 byte đầu: dài hơn thì phần sau bị bỏ qua mà người dùng không biết.
    public const int MaxLength = 72;

    public const string Hint = "Tối thiểu 8 ký tự, gồm cả chữ và số";

    // Trả về câu báo lỗi, hoặc null nếu mật khẩu hợp lệ.
    public static string? Validate(string? password)
    {
        if (string.IsNullOrEmpty(password) || password.Length < MinLength)
            return $"Mật khẩu tối thiểu {MinLength} ký tự.";
        if (System.Text.Encoding.UTF8.GetByteCount(password) > MaxLength)
            return $"Mật khẩu quá dài (tối đa {MaxLength} ký tự không dấu).";
        if (!password.Any(char.IsLetter) || !password.Any(char.IsDigit))
            return "Mật khẩu phải có cả chữ và số.";
        return null;
    }
}
