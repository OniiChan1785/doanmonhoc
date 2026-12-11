using System;
using System.Collections.Generic;

namespace YukiGamingStore.Shared;

// Tồn kho theo màu (bien_the_san_pham.so_luong_ton). Dùng chung cho WebMvc, CartService, OrderService
// (file được liên kết (Link) vào từng project giống ShippingRules.cs).
// - Sản phẩm có từ 2 màu đang bán: mỗi màu giữ tồn riêng; tồn của sản phẩm (san_phams.so_luong_ton) là tổng các màu.
//   Đặt hàng trừ cả màu lẫn sản phẩm, hủy/hoàn đơn cộng lại cả hai, nhập kho phải chọn màu.
// - Sản phẩm 0–1 màu: dòng giỏ/đơn không gắn màu, chỉ dùng tồn của sản phẩm như trước.
public static class ColorStockRules
{
    public static bool IsTracked(int activeColorCount) => activeColorCount >= 2;

    public static bool SameColor(string? a, string? b) =>
        a is not null && b is not null && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    // Màu mặc định khi khách không chọn (nút "Chọn nhanh", trang chi tiết lúc mới mở): màu đầu tiên theo Id còn hàng;
    // hết cả thì màu đầu tiên (giỏ hàng sẽ báo hết hàng). stocks theo đúng thứ tự Id của các màu đang bán.
    public static int DefaultIndex(IReadOnlyList<int> stocks)
    {
        for (var i = 0; i < stocks.Count; i++)
            if (stocks[i] > 0) return i;
        return 0;
    }
}
