using System.Net.Mail;
using System.Text;
using System.Text.RegularExpressions;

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

    public const int FullNameMaxLength = 100;

    // Trả về câu báo lỗi, hoặc null nếu họ tên hợp lệ.
    public static string? ValidateFullName(string? fullName)
    {
        var value = fullName?.Trim();
        if (string.IsNullOrEmpty(value)) return "Vui lòng nhập họ và tên.";
        return value.Length > FullNameMaxLength ? $"Họ và tên tối đa {FullNameMaxLength} ký tự." : null;
    }

    // Số điện thoại không bắt buộc: để trống -> phone = null. Bỏ khoảng trắng, dấu chấm, gạch và đổi +84 thành 0.
    public static bool TryNormalizePhone(string? input, out string? phone)
    {
        phone = null;
        if (string.IsNullOrWhiteSpace(input)) return true;
        var value = Regex.Replace(input, @"[\s.\-()]", "");
        if (value.StartsWith("+84")) value = "0" + value[3..];
        if (!Regex.IsMatch(value, "^0[0-9]{9,10}$")) return false;
        phone = value;
        return true;
    }

    public const string InvalidPhoneMessage = "Số điện thoại phải gồm 10-11 chữ số và bắt đầu bằng 0.";

    // Kiểm tra phần hồ sơ: họ tên, số điện thoại, ngày sinh, giới tính (3 mục sau được để trống).
    public static string? ValidateProfile(string? fullName, string? phone, DateTime? dateOfBirth, string? gender)
    {
        if (ValidateFullName(fullName) is { } nameError) return nameError;
        if (!TryNormalizePhone(phone, out _)) return InvalidPhoneMessage;
        if (dateOfBirth is { } dob && (dob.Date > DateTime.Today || dob.Date < DateTime.Today.AddYears(-120)))
            return "Ngày sinh không hợp lệ.";
        return string.IsNullOrEmpty(gender) || gender is "nam" or "nu" or "khac" ? null : "Giới tính không hợp lệ.";
    }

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
