using System.Net;
using YukiGamingStore.Models;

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

    public static string RegisterOtp(string hoTen, string otp) => $"""
        <p>Xin chào {WebUtility.HtmlEncode(hoTen)},</p>
        <p>Mã xác minh email để hoàn tất đăng ký tài khoản YUKI Gaming Store:</p>
        <p style="font-size:28px;font-weight:bold;letter-spacing:4px;">{WebUtility.HtmlEncode(otp)}</p>
        <p>Mã có hiệu lực trong {RegistrationOtp.ValidMinutes} phút. Nếu bạn không đăng ký tài khoản, hãy bỏ qua email này.</p>
        """;

    public static string ContactReply(string hoTen, string chuDe, string phanHoi) => $"""
        <p>Xin chào {WebUtility.HtmlEncode(hoTen)},</p>
        <p>Cảm ơn bạn đã liên hệ với YukiGamingStore. Đây là phản hồi cho yêu cầu "{WebUtility.HtmlEncode(chuDe)}" của bạn:</p>
        <blockquote>{WebUtility.HtmlEncode(phanHoi).Replace("\n", "<br>")}</blockquote>
        <p>— Đội ngũ YukiGamingStore</p>
        """;

    public static string OrderPlaced(DonHang order, string? link)
    {
        var rows = string.Concat(order.ChiTiets.Select(c =>
            $"<tr><td>{WebUtility.HtmlEncode(c.TenSanPham)}{(string.IsNullOrWhiteSpace(c.MauSac) ? "" : " (" + WebUtility.HtmlEncode(c.MauSac) + ")")}</td>" +
            $"<td align=\"center\">{c.SoLuong}</td><td align=\"right\">{ViewHelpers.Vnd(c.ThanhTien)}</td></tr>"));
        return $"""
            <p>Xin chào {WebUtility.HtmlEncode(order.TenNguoiNhan)},</p>
            <p>YUKI Gaming Store đã nhận đơn hàng <strong>{WebUtility.HtmlEncode(order.MaDonHang)}</strong> của bạn.</p>
            <table cellpadding="6" cellspacing="0" border="1" style="border-collapse:collapse;border-color:#ddd">
              <tr><th align="left">Sản phẩm</th><th>SL</th><th align="right">Thành tiền</th></tr>
              {rows}
              <tr><td colspan="2">Phí vận chuyển</td><td align="right">{ViewHelpers.Vnd(order.PhiShip)}</td></tr>
              {(order.GiamGia > 0 ? $"<tr><td colspan=\"2\">Giảm giá</td><td align=\"right\">-{ViewHelpers.Vnd(order.GiamGia)}</td></tr>" : "")}
              <tr><td colspan="2"><strong>Tổng thanh toán</strong></td><td align="right"><strong>{ViewHelpers.Vnd(order.TongTien)}</strong></td></tr>
            </table>
            <p>Thanh toán: {WebUtility.HtmlEncode(ViewHelpers.PaymentMethodText(order.PhuongThucThanhToan))}<br>
            Giao tới: {WebUtility.HtmlEncode(ViewHelpers.FullAddress(order.DiaChiGiaoHang, order.PhuongXa, order.QuanHuyen, order.TinhThanh))}</p>
            {(ViewHelpers.UsesQrPayment(order.PhuongThucThanhToan) ? "<p>Đơn chuyển khoản sẽ được xử lý sau khi bạn thanh toán; đơn chưa thanh toán sau 30 phút sẽ tự hủy.</p>"
                : order.PhuongThucThanhToan == "vnpay" ? "<p>Đơn VNPAY sẽ được xử lý sau khi bạn thanh toán; đơn chưa thanh toán sau 30 phút sẽ tự hủy.</p>" : "")}
            {OrderLink(link)}
            <p>— YUKI Gaming Store</p>
            """;
    }

    public static string OrderUpdate(DonHang order, string message, string? link) => $"""
        <p>Xin chào {WebUtility.HtmlEncode(order.TenNguoiNhan)},</p>
        <p>Đơn hàng <strong>{WebUtility.HtmlEncode(order.MaDonHang)}</strong> ({ViewHelpers.Vnd(order.TongTien)}): {WebUtility.HtmlEncode(message)}</p>
        {OrderLink(link)}
        <p>— YUKI Gaming Store</p>
        """;

    private static string OrderLink(string? link) =>
        link == null ? "" : $"<p><a href=\"{WebUtility.HtmlEncode(link)}\">Xem chi tiết đơn hàng</a> (cần đăng nhập).</p>";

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
