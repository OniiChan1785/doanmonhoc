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

    // Trừ tồn của màu khi đặt hàng, bằng 1 câu UPDATE có điều kiện (như trừ tồn sản phẩm) để 2 đơn tranh nhau màu
    // cuối cùng không cùng trừ được. Phải gọi trong cùng transaction với câu trừ tồn sản phẩm.
    // Trả false nếu màu không đủ hàng; sản phẩm không giữ tồn theo màu thì luôn true.
    // missingColorOk: hủy phiếu nhập của màu đã bị xóa/tắt thì chỉ trừ tồn sản phẩm (ở nơi gọi), không chặn.
    public static async Task<bool> TryReserveAsync(YukiDbContext db, long productId, string? color, int quantity, CancellationToken cancellationToken = default, bool missingColorOk = false)
    {
        if (string.IsNullOrWhiteSpace(color)) return true;
        var variants = await db.BienTheSanPhams.AsNoTracking()
            .Where(v => v.SanPhamId == productId && v.IsActive)
            .OrderBy(v => v.Id)
            .ToListAsync(cancellationToken);
        if (!ColorStockRules.IsTracked(variants.Count)) return true;
        var variant = variants.FirstOrDefault(v => ColorStockRules.SameColor(v.TenBienThe, color));
        if (variant == null) return missingColorOk;
        var rows = await db.BienTheSanPhams
            .Where(v => v.Id == variant.Id && v.SoLuongTon >= quantity)
            .ExecuteUpdateAsync(s => s.SetProperty(v => v.SoLuongTon, v => v.SoLuongTon - quantity), cancellationToken);
        return rows > 0;
    }

    // Cộng lại tồn của màu khi hủy/hoàn đơn (cùng lúc với cộng tồn sản phẩm). Sản phẩm không còn giữ tồn theo màu
    // hoặc màu đã bị xóa thì bỏ qua: tồn sản phẩm vẫn được cộng ở nơi gọi.
    public static async Task ReleaseAsync(YukiDbContext db, long productId, string? color, int quantity, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(color) || quantity <= 0) return;
        var variants = await db.BienTheSanPhams.AsNoTracking()
            .Where(v => v.SanPhamId == productId)
            .OrderByDescending(v => v.IsActive).ThenBy(v => v.Id)
            .ToListAsync(cancellationToken);
        if (!ColorStockRules.IsTracked(variants.Count(v => v.IsActive))) return;
        var variant = variants.FirstOrDefault(v => ColorStockRules.SameColor(v.TenBienThe, color));
        if (variant == null) return;
        await db.BienTheSanPhams.Where(v => v.Id == variant.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(v => v.SoLuongTon, v => v.SoLuongTon + quantity), cancellationToken);
    }
}
