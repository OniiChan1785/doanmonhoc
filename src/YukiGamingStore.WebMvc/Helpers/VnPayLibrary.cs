using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;

namespace YukiGamingStore.Helpers;

// Dữ liệu tạo một lần thanh toán VNPAY.
public sealed record VnPayPaymentRequest(
    string TxnRef, decimal Amount, string OrderInfo, string ReturnUrl, string IpAddress,
    DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt);

// Kết quả VNPAY gửi về (ReturnUrl và IPN dùng cùng bộ tham số).
public sealed record VnPayCallback(
    string TxnRef, string? CompactOrderCode, decimal? Amount, string ResponseCode, string TransactionStatus,
    string TransactionNo, string TmnCode, string BankCode)
{
    public bool IsSuccess => ResponseCode == "00" && TransactionStatus == "00";
}

// Cổng thanh toán VNPAY phiên bản 2.1.0: tạo URL thanh toán có chữ ký HMAC-SHA512 và kiểm tra chữ ký VNPAY gửi về.
// Chữ ký tính trên chuỗi tham số vnp_* (bỏ vnp_SecureHash, vnp_SecureHashType, bỏ giá trị rỗng), sắp xếp theo khóa
// (Ordinal), mỗi khóa/giá trị mã hóa URL như thư viện mẫu C# của VNPAY (WebUtility.UrlEncode, dấu cách thành "+").
public static partial class VnPayLibrary
{
    public const string Version = "2.1.0";

    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    // Tạo URL chuyển khách sang trang thanh toán VNPAY.
    public static string BuildPaymentUrl(VnPayOptions options, VnPayPaymentRequest request)
    {
        if (!options.HasCredentials)
            throw new InvalidOperationException("VNPAY chưa được cấu hình (thiếu TmnCode/HashSecret).");
        if (request.Amount <= 0 || request.Amount != decimal.Truncate(request.Amount))
            throw new ArgumentOutOfRangeException(nameof(request), "Số tiền VNPAY phải là số nguyên VND lớn hơn 0.");

        var parameters = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["vnp_Version"] = Version,
            ["vnp_Command"] = "pay",
            ["vnp_TmnCode"] = options.TmnCode.Trim(),
            // VNPAY tính tiền theo đơn vị nhỏ nhất: nhân 100 (150.000đ -> 15000000).
            ["vnp_Amount"] = ((long)(request.Amount * 100)).ToString(CultureInfo.InvariantCulture),
            ["vnp_CurrCode"] = "VND",
            ["vnp_TxnRef"] = request.TxnRef,
            ["vnp_OrderInfo"] = request.OrderInfo,
            ["vnp_OrderType"] = "other",
            ["vnp_Locale"] = "vn",
            ["vnp_ReturnUrl"] = request.ReturnUrl,
            ["vnp_IpAddr"] = request.IpAddress,
            ["vnp_CreateDate"] = VietnamTime(request.CreatedAt),
            ["vnp_ExpireDate"] = VietnamTime(request.ExpiresAt),
        };
        var query = Encode(parameters);
        return options.PaymentUrl + "?" + query + "&vnp_SecureHash=" + Sign(query, options.HashSecret);
    }

    // Chữ ký HMAC-SHA512 (chữ hex thường) của chuỗi dữ liệu.
    public static string Sign(string data, string hashSecret)
    {
        var hash = HMACSHA512.HashData(Encoding.UTF8.GetBytes(hashSecret), Encoding.UTF8.GetBytes(data));
        return Convert.ToHexStringLower(hash);
    }

    public static bool VerifySignature(IQueryCollection query, string hashSecret) =>
        VerifySignature(query.Select(item => new KeyValuePair<string, string>(item.Key, item.Value.ToString())), hashSecret);

    // Chữ ký VNPAY gửi về có đúng không (so theo thời gian hằng để không lộ chữ ký đúng qua thời gian phản hồi).
    // Chưa cấu hình khóa thì không chữ ký nào hợp lệ, kể cả chữ ký tính bằng khóa rỗng.
    public static bool VerifySignature(IEnumerable<KeyValuePair<string, string>> query, string hashSecret)
    {
        if (string.IsNullOrWhiteSpace(hashSecret)) return false;
        var parameters = new SortedDictionary<string, string>(StringComparer.Ordinal);
        string? provided = null;
        foreach (var (key, value) in query)
        {
            if (key.Equals("vnp_SecureHash", StringComparison.OrdinalIgnoreCase)) { provided = value; continue; }
            if (key.Equals("vnp_SecureHashType", StringComparison.OrdinalIgnoreCase)) continue;
            if (key.StartsWith("vnp_", StringComparison.Ordinal) && !string.IsNullOrEmpty(value))
                parameters[key] = value;
        }
        if (string.IsNullOrEmpty(provided) || parameters.Count == 0) return false;

        var expected = Encoding.ASCII.GetBytes(Sign(Encode(parameters), hashSecret));
        var actual = Encoding.ASCII.GetBytes(provided.Trim().ToLowerInvariant());
        return CryptographicOperations.FixedTimeEquals(expected, actual);
    }

    // Đọc tham số VNPAY gửi về (chưa kiểm tra chữ ký: gọi VerifySignature trước).
    public static VnPayCallback ReadCallback(IQueryCollection query)
    {
        string Get(string key) => query[key].ToString();
        var txnRef = Get("vnp_TxnRef");
        decimal? amount = long.TryParse(Get("vnp_Amount"), NumberStyles.None, CultureInfo.InvariantCulture, out var minor)
            ? minor / 100m
            : null;
        return new VnPayCallback(txnRef, OrderCodeOf(txnRef), amount, Get("vnp_ResponseCode"), Get("vnp_TransactionStatus"),
            Get("vnp_TransactionNo"), Get("vnp_TmnCode"), Get("vnp_BankCode"));
    }

    // vnp_TxnRef = mã đơn (bỏ gạch) + "X" + giờ phút giây tạo lần thanh toán. VNPAY không cho trùng TxnRef trong ngày,
    // nên mỗi lần "Thanh toán lại" phải có TxnRef mới; phần sau chữ X chỉ để phân biệt các lần thử.
    public static string CreateTxnRef(string orderCode, DateTimeOffset now) =>
        VietQr.Compact(orderCode) + "X" + now.ToOffset(VietnamOffset).ToString("HHmmss", CultureInfo.InvariantCulture);

    // Lấy lại mã đơn (bỏ gạch) từ vnp_TxnRef; sai định dạng thì null.
    public static string? OrderCodeOf(string? txnRef)
    {
        var match = TxnRefPattern().Match(txnRef ?? "");
        return match.Success ? match.Groups[1].Value : null;
    }

    // VNPAY yêu cầu vnp_OrderInfo tiếng Việt không dấu, không ký tự đặc biệt.
    public static string OrderInfo(string orderCode) => "Thanh toan don hang " + VietQr.Compact(orderCode);

    // Địa chỉ IP gửi sang VNPAY: IPv4 (đổi ::1 và IPv4 viết dạng IPv6 về IPv4).
    public static string IpAddressOf(IPAddress? address)
    {
        if (address == null || IPAddress.IPv6Loopback.Equals(address)) return "127.0.0.1";
        return address.IsIPv4MappedToIPv6 ? address.MapToIPv4().ToString() : address.ToString();
    }

    // Lời giải thích cho khách theo mã phản hồi VNPAY (các mã hay gặp; mã khác dùng câu chung).
    public static string Describe(string responseCode) => responseCode switch
    {
        "00" => "Giao dịch thành công.",
        "07" => "Giao dịch bị nghi ngờ gian lận, đang chờ VNPAY xác minh.",
        "09" => "Thẻ/tài khoản chưa đăng ký dịch vụ InternetBanking.",
        "10" => "Xác thực thông tin thẻ/tài khoản sai quá 3 lần.",
        "11" => "Đã hết thời gian chờ thanh toán.",
        "12" => "Thẻ/tài khoản đang bị khóa.",
        "13" => "Mã OTP không đúng.",
        "24" => "Bạn đã hủy giao dịch.",
        "51" => "Tài khoản không đủ số dư.",
        "65" => "Tài khoản đã vượt hạn mức giao dịch trong ngày.",
        "75" => "Ngân hàng thanh toán đang bảo trì.",
        "79" => "Nhập sai mật khẩu thanh toán quá số lần quy định.",
        _ => "Giao dịch không thành công (mã " + (string.IsNullOrEmpty(responseCode) ? "?" : responseCode) + ").",
    };

    private static string VietnamTime(DateTimeOffset time) =>
        time.ToOffset(VietnamOffset).ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);

    private static string Encode(IEnumerable<KeyValuePair<string, string>> parameters) =>
        string.Join("&", parameters.Select(item => WebUtility.UrlEncode(item.Key) + "=" + WebUtility.UrlEncode(item.Value)));

    [GeneratedRegex(@"^([A-Z0-9]+)X\d{6}$")]
    private static partial Regex TxnRefPattern();
}
