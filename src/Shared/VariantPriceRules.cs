using System.Collections.Generic;
using System.Linq;

namespace YukiGamingStore.Shared;

// Khoảng giá khách thực sự mua được của một sản phẩm có màu (giá bán + phụ thu của màu).
// Cùng quy tắc chọn màu với WebMvc VariantPricing, CartService.ResolveVariant và OrderService:
// - Từ 2 màu đang bán: mỗi màu một giá (không chọn màu thì lấy màu đầu tiên), giá gốc không tự đứng một mình.
// - 0–1 màu: không chọn màu thì tính giá gốc; chọn đúng màu duy nhất thì giá gốc + phụ thu.
// Dùng để hiện "Từ X" trên thẻ sản phẩm. Câu lọc/sắp xếp theo giá chạy trong SQL nên được viết lại
// cùng quy tắc trong CatalogService.GetProductsAsync và nhánh dự phòng ProductsController.Index.
// (File được liên kết (Link) vào CatalogService và WebMvc giống ShippingRules.cs.)
public static class VariantPriceRules
{
    public static (decimal Low, decimal High) Range(decimal basePrice, IEnumerable<decimal> activeVariantDiffs)
    {
        var diffs = activeVariantDiffs.ToList();
        if (diffs.Count < 2) diffs.Add(0);
        return (basePrice + diffs.Min(), basePrice + diffs.Max());
    }
}
