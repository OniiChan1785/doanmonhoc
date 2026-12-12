namespace YukiGamingStore.Shared;

// Danh sách phương thức thanh toán hợp lệ, dùng chung cho WebMvc, OrderService và PaymentService
// (file được liên kết (Link) vào từng project giống InternalApiKey.cs). Mỗi tầng tự kiểm tra lại,
// vì form và API đều có thể bị gửi giá trị tùy ý, ví dụ phuong_thuc_thanh_toan = "abc".
public static class PaymentMethods
{
    public const string Cod = "cod";
    public const string Momo = "momo"; // mã của đơn cũ, trang đặt hàng không còn cho chọn (đã thay bằng VietQR)
    public const string Qr = "qr"; // Chuyển khoản VietQR (WebMvc ThanhToanQrController)
    public const string Vnpay = "vnpay"; // Cổng VNPAY Sandbox (WebMvc ThanhToanVnpayController)

    public static readonly IReadOnlyList<string> All = [Cod, Qr, Momo, Vnpay];

    // Đơn thanh toán online (mọi phương thức khác COD) chưa thanh toán sau ngần này phút thì OrderService tự hủy
    // (hoàn kho, trả lượt mã), để hàng không bị giữ vô thời hạn. Trang QR của WebMvc dùng cùng con số để báo khách.
    public const int UnpaidOnlineOrderTimeoutMinutes = 30;

    // Mỗi lần mở trang QR, mã có hiệu lực ngần này phút (đồng hồ đếm ngược); hết giờ khách bấm "Tạo lại mã".
    public const int QrValidMinutes = 15;

    public const string InvalidMessage = "Phương thức thanh toán không hợp lệ. Vui lòng chọn COD, chuyển khoản VietQR hoặc VNPAY.";

    // Để trống thì mặc định COD (giữ hành vi cũ); có giá trị thì phải nằm trong danh sách.
    public static bool TryNormalize(string? value, out string method)
    {
        method = string.IsNullOrWhiteSpace(value) ? Cod : value.Trim().ToLowerInvariant();
        return All.Contains(method);
    }
}
