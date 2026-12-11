using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace YukiGamingStore.Helpers;

// Cấu hình mục "VietQr" trong appsettings. Để trống tài khoản ngân hàng thì trang QR chạy ở chế độ MÔ PHỎNG
// (QR không chuyển tiền được). Khóa webhook là bí mật: chỉ đặt trong appsettings.Development.local.json,
// User Secrets hoặc App Settings của Azure (VietQr__WebhookSecret, VietQr__SepayApiKey), không commit.
public sealed class VietQrOptions
{
    public string BankBin { get; set; } = "";        // mã BIN 6 số của ngân hàng theo chuẩn NAPAS
    public string BankName { get; set; } = "";
    public string AccountNumber { get; set; } = "";
    public string AccountName { get; set; } = "";
    public string WebhookSecret { get; set; } = "";  // khóa HMAC-SHA256 của header X-Yuki-Signature
    public string SepayApiKey { get; set; } = "";    // SePay gửi header "Authorization: Apikey <khóa>"

    public bool HasBankAccount =>
        Regex.IsMatch(BankBin ?? "", "^[0-9]{6}$") && Regex.IsMatch(AccountNumber ?? "", "^[A-Za-z0-9]{4,19}$");

    public bool HasWebhookKey => !string.IsNullOrWhiteSpace(WebhookSecret) || !string.IsNullOrWhiteSpace(SepayApiKey);

    // Nút "Giả lập thanh toán": luôn có khi Development; ngoài Development chỉ khi web chưa nối tài khoản/webhook thật,
    // để khách không thể tự ghi "đã thanh toán" cho đơn phải trả tiền thật.
    public bool AllowsSimulation(bool isDevelopment) => isDevelopment || (!HasBankAccount && !HasWebhookKey);
}

public static partial class VietQr
{
    // Nội dung chuyển khoản: "DH" + mã đơn, chỉ giữ chữ và số (ngân hàng thường bỏ dấu gạch), tối đa 25 ký tự.
    public static string TransferContent(string orderCode) => "DH" + Compact(orderCode);

    // Mã đơn bỏ dấu gạch, dùng để so khớp nội dung chuyển khoản với don_hangs.ma_don_hang.
    public static string Compact(string orderCode) =>
        new(orderCode.Where(char.IsAsciiLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

    // Tìm mã đơn (đã bỏ gạch) trong nội dung chuyển khoản ngân hàng gửi về, ví dụ "MBVCB.123.DHSKT2611...-CT tu ...".
    public static string? FindOrderCode(string? transferContent)
    {
        var match = OrderCodeInContent().Match((transferContent ?? "").ToUpperInvariant());
        return match.Success ? match.Groups[1].Value : null;
    }

    [GeneratedRegex("DH(SKT(?:DEMO)?[0-9]+)", RegexOptions.CultureInvariant)]
    private static partial Regex OrderCodeInContent();

    // Chuỗi QR theo chuẩn EMVCo/NAPAS VietQR (chuyển nhanh tới số tài khoản, có sẵn số tiền và nội dung).
    public static string BuildPayload(VietQrOptions options, decimal amount, string content)
    {
        if (!options.HasBankAccount) throw new InvalidOperationException("Chưa cấu hình tài khoản nhận tiền (VietQr).");
        var account = Tlv("00", "A000000727")
            + Tlv("01", Tlv("00", options.BankBin) + Tlv("01", options.AccountNumber))
            + Tlv("02", "QRIBFTTA");
        var payload = Tlv("00", "01") + Tlv("01", "12") + Tlv("38", account) + Tlv("53", "704")
            + Tlv("54", decimal.Truncate(amount).ToString("0", CultureInfo.InvariantCulture))
            + Tlv("58", "VN") + Tlv("62", Tlv("08", content)) + "6304";
        return payload + Crc16(payload);
    }

    // CRC-16/CCITT-FALSE (đa thức 0x1021, khởi tạo 0xFFFF) theo chuẩn EMVCo.
    public static string Crc16(string text)
    {
        ushort crc = 0xFFFF;
        foreach (var value in Encoding.ASCII.GetBytes(text))
        {
            crc ^= (ushort)(value << 8);
            for (var i = 0; i < 8; i++)
                crc = (crc & 0x8000) != 0 ? (ushort)((crc << 1) ^ 0x1021) : (ushort)(crc << 1);
        }
        return crc.ToString("X4", CultureInfo.InvariantCulture);
    }

    // Chữ ký webhook: HMAC-SHA256 của nguyên văn body, dạng hex thường.
    public static string Sign(byte[] body, string secret) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body));

    public static bool IsAuthorized(VietQrOptions options, byte[] body, string? signature, string? authorization)
    {
        if (!string.IsNullOrWhiteSpace(options.WebhookSecret) && !string.IsNullOrWhiteSpace(signature)
            && SameText(signature.Trim().ToLowerInvariant(), Sign(body, options.WebhookSecret)))
            return true;
        return !string.IsNullOrWhiteSpace(options.SepayApiKey) && !string.IsNullOrWhiteSpace(authorization)
            && SameText(authorization.Trim(), "Apikey " + options.SepayApiKey);
    }

    private static bool SameText(string left, string right) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(left), Encoding.UTF8.GetBytes(right));

    private static string Tlv(string id, string value) => id + value.Length.ToString("00", CultureInfo.InvariantCulture) + value;
}
