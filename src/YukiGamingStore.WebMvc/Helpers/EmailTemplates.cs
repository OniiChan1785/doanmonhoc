using System.Net;

namespace YukiGamingStore.Helpers;

// Mọi dữ liệu do người dùng nhập (họ tên, nội dung phản hồi...) đều được HTML-encode trước khi đưa vào email.
public static class EmailTemplates
{
    public static string Otp(string hoTen, string otp) => $"""
        <p>Xin chào {WebUtility.HtmlEncode(hoTen)},</p>
        <p>Mã OTP đặt lại mật khẩu của bạn là:</p>
        <p style="font-size:28px;font-weight:bold;letter-spacing:4px;">{WebUtility.HtmlEncode(otp)}</p>
        <p>Mã có hiệu lực trong 10 phút và chỉ được nhập sai tối đa 5 lần. Nếu bạn không yêu cầu đổi mật khẩu, hãy bỏ qua email này.</p>
        """;

    public static string ContactReply(string hoTen, string chuDe, string phanHoi) => $"""
        <p>Xin chào {WebUtility.HtmlEncode(hoTen)},</p>
        <p>Cảm ơn bạn đã liên hệ với YukiGamingStore. Đây là phản hồi cho yêu cầu "{WebUtility.HtmlEncode(chuDe)}" của bạn:</p>
        <blockquote>{WebUtility.HtmlEncode(phanHoi).Replace("\n", "<br>")}</blockquote>
        <p>— Đội ngũ YukiGamingStore</p>
        """;

    // admin@skt.test -> ad***@skt.test
    public static string MaskEmail(string email)
    {
        var at = email.IndexOf('@');
        if (at <= 0) return email;
        var local = email[..at];
        var keep = Math.Min(2, local.Length);
        return local[..keep] + "***" + email[at..];
    }
}
