using System.Globalization;
using YukiGamingStore.Models;

namespace YukiGamingStore.Helpers;

// Các hàm hỗ trợ hiển thị (thay cho accessor của Laravel: formattedPrice, mainImagePath...)
public static class ViewHelpers
{
    private static readonly CultureInfo Vi = new("vi-VN");

    public static string Vnd(decimal value) => value.ToString("#,##0", Vi) + "đ";

    // Đường dẫn tài nguyên: thêm "/" ở đầu cho hợp wwwroot
    public static string Asset(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "/assets/images/library/logo.png";
        // Ảnh đại diện lấy từ Google/Facebook là URL https tuyệt đối (SocialLogin), giữ nguyên.
        if (path.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return path;
        return "/" + path.TrimStart('/');
    }

    public static string MainImagePath(this SanPham p)
    {
        var img = p.HinhAnhs?
            .OrderByDescending(h => h.IsMain)
            .ThenBy(h => h.ThuTu)
            .FirstOrDefault()?.DuongDan;
        return Asset(img);
    }

    public static string FormattedPrice(this SanPham p) => Vnd(p.GiaBan);

    // Khoảng giá khách mua được theo màu (Shared/VariantPriceRules). Lấy số CatalogService gửi sang nếu có,
    // không thì tính từ BienThes (nhánh dự phòng đọc DB). Không nạp BienThes thì coi như giá bán.
    public static (decimal Low, decimal High) PriceRange(this SanPham p) =>
        p.GiaTu.HasValue
            ? (p.GiaTu.Value, Math.Max(p.GiaDen ?? p.GiaTu.Value, p.GiaTu.Value))
            : YukiGamingStore.Shared.VariantPriceRules.Range(
                p.GiaBan, (p.BienThes ?? new List<BienTheSanPham>()).Where(v => v.IsActive).Select(v => v.GiaChenhLech));

    // Giá trên thẻ sản phẩm: các màu khác giá thì hiện "Từ <giá thấp nhất>", khớp với bộ lọc và sắp xếp theo giá.
    public static string CardPrice(this SanPham p)
    {
        var (low, high) = p.PriceRange();
        return low < high ? "Từ " + Vnd(low) : Vnd(low);
    }

    public static string? FormattedOldPrice(this SanPham p)
        => (p.GiaGoc.HasValue && p.GiaGoc.Value > p.GiaBan) ? Vnd(p.GiaGoc.Value) : null;

    public static int? DiscountPercent(this SanPham p)
    {
        if (!p.GiaGoc.HasValue || p.GiaGoc.Value <= p.GiaBan) return null;
        return (int)Math.Round((double)((p.GiaGoc.Value - p.GiaBan) / p.GiaGoc.Value) * 100);
    }

    public static string MainImagePath(this SanPham2nd p) => Asset(p.AnhChinh);

    public static List<string> GalleryImages(this SanPham2nd p)
    {
        var images = new List<string>();
        if (!string.IsNullOrWhiteSpace(p.AnhChinh)) images.Add(p.AnhChinh);
        if (!string.IsNullOrWhiteSpace(p.AnhPhu))
        {
            images.AddRange(p.AnhPhu.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }
        return images.Distinct().ToList();
    }

    public static string FormattedPrice(this SanPham2nd p) => Vnd(p.GiaBan);

    public static string? FormattedOldPrice(this SanPham2nd p)
        => (p.GiaGoc.HasValue && p.GiaGoc.Value > p.GiaBan) ? Vnd(p.GiaGoc.Value) : null;

    public static int? DiscountPercent(this SanPham2nd p)
    {
        if (!p.GiaGoc.HasValue || p.GiaGoc.Value <= p.GiaBan) return null;
        return (int)Math.Round((double)((p.GiaGoc.Value - p.GiaBan) / p.GiaGoc.Value) * 100);
    }

    public static string Limit(string? s, int n)
    {
        if (string.IsNullOrEmpty(s)) return "";
        return s.Length <= n ? s : s.Substring(0, n) + "…";
    }

    public static string StatusText(string? status) => status switch
    {
        "cho_xac_nhan" => "Chờ xác nhận",
        "dang_chuan_bi" => "Đang chuẩn bị",
        "dang_giao" => "Đang giao",
        "da_giao" => "Đã giao",
        "da_huy" => "Đã hủy",
        "da_hoan_tien" => "Đã hoàn tiền",
        _ => "Đang xử lý"
    };

    // Địa chỉ đầy đủ "Số nhà, Phường/Xã, Quận/Huyện, Tỉnh": bỏ phần trống. Từ 01/07/2025 chỉ còn 2 cấp (tỉnh, xã)
    // nên đơn mới không có Quận/Huyện; đơn và địa chỉ cũ vẫn hiện đủ 3 cấp như lúc lưu.
    public static string FullAddress(params string?[] parts) =>
        string.Join(", ", parts.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()));

    // ===== Thanh toán: dùng chung cho trang đơn của khách, trang thành công, trang QR và trang admin =====

    public static string PaymentMethodText(string? method) => method switch
    {
        "cod" => "Thanh toán khi nhận hàng (COD)",
        "qr" or "momo" => "Chuyển khoản tự động VietQR (Ngân hàng)",
        "vnpay" => "VNPAY",
        _ => (method ?? "").ToUpperInvariant()
    };

    // Nhãn ngắn cho cột hẹp (bảng đơn hàng của admin).
    public static string PaymentMethodShortText(string? method) => method switch
    {
        "cod" => "COD",
        "qr" or "momo" => "VietQR",
        "vnpay" => "VNPAY",
        _ => (method ?? "").ToUpperInvariant()
    };

    // Phương thức trả trước qua trang VietQR (Controllers/ThanhToanQrController.cs). "momo" là mã của đơn cũ, giữ để đọc được dữ liệu.
    public static bool UsesQrPayment(string? method) => method is "qr" or "momo";

    // Trạng thái thanh toán của đơn (don_hangs.trang_thai_thanh_toan) -> chữ hiển thị + class màu.
    // "that_bai" là giá trị cũ trong dữ liệu mẫu, code hiện ghi "thanh_toan_that_bai"; hiểu cả hai.
    public static (string Text, string Css) PaymentStatus(string? method, string? status) => status switch
    {
        "da_thanh_toan" => ("Đã thanh toán", "txt-green"),
        "da_hoan_tien" => ("Đã hoàn tiền", ""),
        "thanh_toan_that_bai" or "that_bai" => ("Thanh toán thất bại", "txt-red"),
        _ => method == "cod" ? ("Trả khi nhận hàng", "") : ("Chờ thanh toán", "txt-red"),
    };

    // Màu badge trạng thái thanh toán ở trang admin (admin.css .admin-badge--*).
    public static string PaymentBadgeCss(string? method, string? status) => status switch
    {
        "da_thanh_toan" => "admin-badge--done",
        "da_hoan_tien" => "admin-badge--shipping",
        "thanh_toan_that_bai" or "that_bai" => "admin-badge--cancel",
        _ => method == "cod" ? "admin-badge--prep" : "admin-badge--pending",
    };

    // Trạng thái bản ghi thanh toán (thanh_toans.trang_thai) cho trang admin.
    public static string PaymentRecordText(string? status) => status switch
    {
        "pending" => "Chờ thanh toán",
        "success" => "Thành công",
        "failed" => "Thất bại / đã hủy",
        "refunded" => "Đã hoàn tiền",
        _ => status ?? "—"
    };
}
