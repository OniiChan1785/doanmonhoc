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
}
