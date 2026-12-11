using System.Security.Cryptography;
using System.Text;

namespace YukiGamingStore.Helpers;

// Đăng ký chờ xác minh email: lưu trong Session (phía máy chủ) tới khi khách nhập đúng mã OTP gửi về email.
// Mật khẩu được mã hóa bằng Data Protection (ProtectedPassword), mã OTP chỉ lưu dạng băm.
public sealed record PendingRegistration(
    string HoTen, string Email, string ProtectedPassword, string? Phone,
    string OtpHash, DateTime ExpiresAt, DateTime SentAt, int Attempts);

public enum RegistrationOtpResult { Ok, Expired, TooManyAttempts, Wrong }

public static class RegistrationOtp
{
    public const string SessionKey = "PendingRegistration";
    public const int ValidMinutes = 10;
    public const int ResendSeconds = 60;
    public const int MaxAttempts = 5;

    public static string NewCode() => RandomNumberGenerator.GetInt32(100000, 1000000).ToString();

    // Băm kèm email để mã của người này không dùng được cho email khác.
    public static string Hash(string code, string email) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(email.Trim().ToLowerInvariant() + ":" + code.Trim())));

    public static RegistrationOtpResult Check(PendingRegistration pending, string? code, DateTime now)
    {
        if (now > pending.ExpiresAt) return RegistrationOtpResult.Expired;
        if (pending.Attempts >= MaxAttempts) return RegistrationOtpResult.TooManyAttempts;
        var given = Encoding.ASCII.GetBytes(Hash(code ?? "", pending.Email));
        var expected = Encoding.ASCII.GetBytes(pending.OtpHash);
        return CryptographicOperations.FixedTimeEquals(given, expected) ? RegistrationOtpResult.Ok : RegistrationOtpResult.Wrong;
    }

    public static string Message(RegistrationOtpResult result, int attemptsLeft) => result switch
    {
        RegistrationOtpResult.Expired => "Mã OTP đã hết hạn. Bấm \"Gửi lại mã\" để nhận mã mới.",
        RegistrationOtpResult.TooManyAttempts => "Nhập sai quá nhiều lần. Bấm \"Gửi lại mã\" để nhận mã mới.",
        RegistrationOtpResult.Wrong => $"Mã OTP không đúng. Còn {attemptsLeft} lần thử.",
        _ => "",
    };
}
