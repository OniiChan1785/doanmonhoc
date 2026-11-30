using System.Net.Mail;
using System.Text;

namespace YukiGamingStore.Shared;

// Quy tắc email/mật khẩu dùng chung cho WebMvc (form, nhánh dự phòng, admin) và UserService (API).
// Trước đây UserService chỉ kiểm tra "mật khẩu >= 8 ký tự" và không kiểm tra định dạng email,
// nên gọi thẳng API (bỏ qua WebMvc) vẫn tạo được tài khoản "abc" / "12345678".
// File được link vào từng project như PaymentMethods.cs, không phải thư viện riêng.
public static class AccountRules
{
    public const int PasswordMinLength = 8;

    // BCrypt chỉ dùng 72 byte đầu: dài hơn thì phần sau bị bỏ qua mà người dùng không biết.
    public const int PasswordMaxBytes = 72;

    public const string PasswordHint = "Tối thiểu 8 ký tự, gồm cả chữ và số";

    // Giới hạn độ dài địa chỉ email theo RFC 5321.
    public const int EmailMaxLength = 254;

    // Câu báo khi đăng nhập sai: dùng chung cho email chưa đăng ký và sai mật khẩu (UserService + WebMvc).
    public const string LoginFailedMessage = "Email hoặc mật khẩu không đúng.";

    // Câu trả lời chung của "Quên mật khẩu": dùng cho cả email chưa đăng ký, tài khoản bị khóa, vừa gửi mã
    // chưa đủ 60 giây và gửi thành công — để người ngoài không dò được email nào có tài khoản
    // (đăng nhập cũng báo chung "Email hoặc mật khẩu không đúng").
    public const string ForgotPasswordGenericMessage =
        "Nếu email này đã đăng ký tài khoản, mã OTP sẽ được gửi tới email trong ít phút (nhớ kiểm tra cả thư mục Spam). " +
        "Mã có hiệu lực 10 phút; nếu chưa nhận được, bạn có thể yêu cầu gửi lại sau 60 giây.";

    // Trả về câu báo lỗi, hoặc null nếu mật khẩu hợp lệ.
    public static string? ValidatePassword(string? password)
    {
        if (string.IsNullOrEmpty(password) || password.Length < PasswordMinLength)
            return $"Mật khẩu tối thiểu {PasswordMinLength} ký tự.";
        if (Encoding.UTF8.GetByteCount(password) > PasswordMaxBytes)
            return $"Mật khẩu quá dài (tối đa {PasswordMaxBytes} ký tự không dấu).";
        if (!password.Any(char.IsLetter) || !password.Any(char.IsDigit))
            return "Mật khẩu phải có cả chữ và số.";
        return null;
    }

    // Trả về câu báo lỗi, hoặc null nếu email hợp lệ. Bên gọi nên Trim() trước khi lưu.
    public static string? ValidateEmail(string? email)
    {
        var value = email?.Trim();
        if (string.IsNullOrEmpty(value))
            return "Vui lòng nhập email.";
        if (value.Length > EmailMaxLength)
            return "Email quá dài.";
        // MailAddress chấp nhận cả dạng "Tên <a@b.c>", nên yêu cầu phần địa chỉ phải trùng nguyên chuỗi nhập.
        // Phần tên miền phải có dấu chấm (chặn "a@localhost" của form đăng ký công khai).
        if (value.Any(char.IsWhiteSpace)
            || !MailAddress.TryCreate(value, out var parsed)
            || parsed.Address != value
            || !parsed.Host.Contains('.')
            || parsed.Host.StartsWith('.') || parsed.Host.EndsWith('.'))
            return "Email không hợp lệ.";
        return null;
    }
}
