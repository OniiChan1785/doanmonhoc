namespace YukiGamingStore.Helpers;

// Mục "VnPay" trong appsettings. TmnCode/HashSecret lấy khi đăng ký tài khoản VNPAY Sandbox, điền vào
// appsettings.Development.local.json (không commit) hoặc App Settings (VnPay__TmnCode, VnPay__HashSecret).
public sealed class VnPayOptions
{
    public string TmnCode { get; set; } = "";
    public string HashSecret { get; set; } = "";
    public string PaymentUrl { get; set; } = "https://sandbox.vnpayment.vn/paymentv2/vpcpay.html";
    public string ReturnPath { get; set; } = "/thanh-toan/vnpay/return";

    public bool HasCredentials => !string.IsNullOrWhiteSpace(TmnCode) && !string.IsNullOrWhiteSpace(HashSecret);
}
