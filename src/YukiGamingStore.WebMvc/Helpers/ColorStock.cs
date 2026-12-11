using Microsoft.EntityFrameworkCore;
using YukiGamingStore.Models;
using YukiGamingStore.Shared;

namespace YukiGamingStore.Helpers;

// Tồn kho theo màu phía WebMvc (quy tắc chung ở Shared/ColorStockRules.cs):
// sản phẩm có từ 2 màu đang bán thì mỗi màu giữ tồn riêng, tồn sản phẩm = tổng các màu.
// Dùng cho các nhánh dự phòng đọc thẳng database (giỏ hàng, đặt hàng), hủy/hoàn đơn và trang quản trị.
public static class ColorStock
{
    public static List<BienTheSanPham> Active(IEnumerable<BienTheSanPham> variants) =>
        variants.Where(v => v.IsActive).OrderBy(v => v.Id).ToList();

    public static bool Tracked(IEnumerable<BienTheSanPham> variants) =>
        ColorStockRules.IsTracked(variants.Count(v => v.IsActive));

    // Màu đang bán khớp tên (không phân biệt hoa thường, bỏ khoảng trắng thừa) của sản phẩm có tồn theo màu; null nếu
    // sản phẩm không giữ tồn theo màu hoặc không có màu đó.
    public static BienTheSanPham? TrackedVariant(IEnumerable<BienTheSanPham> variants, string? color)
    {
        var active = Active(variants);
        return ColorStockRules.IsTracked(active.Count)
            ? active.FirstOrDefault(v => ColorStockRules.SameColor(v.TenBienThe, color))
            : null;
    }

    // Kiểm tra số lượng một màu trong giỏ (cộng mọi dòng cùng màu) với tồn của màu đó. Null nếu hợp lệ
    // hoặc sản phẩm không giữ tồn theo màu. Cần Include(p => p.BienThes).
    public static string? CartError(SanPham product, string? color, int quantityOfColor)
    {
        var variant = TrackedVariant(product.BienThes, color);
        if (variant == null) return null;
        if (variant.SoLuongTon <= 0) return $"\"{product.Ten}\" màu {variant.TenBienThe} đã hết hàng.";
        return quantityOfColor > variant.SoLuongTon
            ? $"Chỉ còn {variant.SoLuongTon} sản phẩm \"{product.Ten}\" màu {variant.TenBienThe} trong kho."
            : null;
    }

    // Trừ/cộng tồn kho (cả tồn theo màu) do CatalogService làm qua API (Integrations/Catalog/StockApiClient.cs):
    // kho nằm trong database riêng của CatalogService.
}
