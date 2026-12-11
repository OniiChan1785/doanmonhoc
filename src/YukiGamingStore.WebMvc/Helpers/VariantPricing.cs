using YukiGamingStore.Models;

namespace YukiGamingStore.Helpers;

// Giá theo màu cho các nhánh dự phòng đọc thẳng database (giỏ hàng, đồng bộ giỏ, đặt hàng).
// Cùng quy tắc với CartService.ResolveVariant và OrderService, để mọi đường đi ra cùng một số tiền:
// - Có màu: phải là màu đang bán (is_active) của sản phẩm, không thì từ chối.
// - Không có màu mà sản phẩm có từ 2 màu (nút "Chọn nhanh"): lấy màu mặc định như trang chi tiết,
//   tức màu đầu tiên theo Id còn hàng. Sản phẩm 0-1 màu: không gắn màu, giá gốc.
// Giá = giá bán + chênh lệch của màu. Tồn kho theo màu kiểm tra ở Helpers/ColorStock.cs.
// Cần Include(p => p.BienThes) khi truy vấn sản phẩm.
public static class VariantPricing
{
    public sealed record Choice(bool Ok, string? MauSac, decimal Gia, string? Error);

    public static Choice Resolve(SanPham product, string? mauSac)
    {
        var variants = product.BienThes.Where(v => v.IsActive).OrderBy(v => v.Id).ToList();
        var name = string.IsNullOrWhiteSpace(mauSac) ? null : mauSac.Trim();
        BienTheSanPham? variant = null;
        if (name != null)
        {
            variant = variants.FirstOrDefault(v => string.Equals(v.TenBienThe.Trim(), name, StringComparison.OrdinalIgnoreCase));
            if (variant == null)
                return new Choice(false, null, 0, $"Màu \"{name}\" của \"{product.Ten}\" không còn bán.");
        }
        else if (variants.Count > 1)
        {
            // Không chọn màu: màu đầu tiên còn hàng (Shared/ColorStockRules.DefaultIndex).
            variant = variants[YukiGamingStore.Shared.ColorStockRules.DefaultIndex(variants.Select(v => v.SoLuongTon).ToList())];
        }

        var price = product.GiaBan + (variant?.GiaChenhLech ?? 0);
        // Chặn giá 0 hoặc âm (dữ liệu nhập sai) thay vì bán miễn phí hoặc trừ vào tổng đơn.
        if (price <= 0)
            return new Choice(false, null, 0, $"\"{product.Ten}\" đang có giá không hợp lệ nên tạm ngừng bán.");
        return new Choice(true, variant?.TenBienThe, price, null);
    }
}
