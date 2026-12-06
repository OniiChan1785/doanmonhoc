using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.Integrations.Cart;
using YukiGamingStore.Models;

namespace YukiGamingStore.Helpers;

// Đồng bộ giỏ hàng trong session với dữ liệu sản phẩm hiện tại trước khi hiển thị giỏ hàng / trang thanh toán.
// Trước đây giá lưu lúc "thêm vào giỏ" được giữ mãi: admin đổi giá, ẩn sản phẩm hoặc hết hàng thì giỏ vẫn hiện số cũ
// và khách đặt hàng theo giá cũ. Giờ: giá/tên/ảnh lấy lại từ catalog, bỏ sản phẩm ngừng bán/hết hàng,
// giảm số lượng vượt tồn kho, tính lại mã giảm giá. Notices là các câu báo cho khách biết đã đổi gì.
public static class CartSync
{
    public sealed record Result(List<CartItem> Items, List<string> Notices, string Source);

    public static async Task<Result> RefreshAsync(
        HttpContext http, ICartApiClient cartApi, YukiDbContext db, ILogger logger, CancellationToken cancellationToken)
    {
        var session = http.Session;
        var items = CartHelper.GetCart(session);
        if (items.Count == 0)
            return new Result(items, new List<string>(), "Empty");

        try
        {
            var result = await cartApi.RefreshAsync(
                items, CartHelper.CouponCode(session), CartHelper.CouponDiscount(session), cancellationToken);
            if (result.Success && result.Data is not null)
            {
                var refreshed = result.Data.ToModels();
                CartHelper.SaveCart(session, refreshed);
                if (string.IsNullOrWhiteSpace(result.Data.CouponCode))
                    CartHelper.ClearCoupon(session);
                else
                    CartHelper.SetCoupon(session, result.Data.CouponCode, result.Data.CouponDiscount);
                return new Result(refreshed, result.Notices ?? new List<string>(), "ApiGateway");
            }
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException
            || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            logger.LogWarning(exception, "Cart API through Gateway is unavailable. Cart refresh is using the database fallback.");
        }

        return await RefreshFromDatabaseAsync(session, db, items, cancellationToken);
    }

    // Fallback khi CartService/Gateway không phản hồi: cùng luật với CartService.RefreshAsync nhưng đọc thẳng database.
    private static async Task<Result> RefreshFromDatabaseAsync(
        ISession session, YukiDbContext db, List<CartItem> items, CancellationToken cancellationToken)
    {
        var ids = items.Select(i => i.SanPhamId).Distinct().ToList();
        var products = await db.SanPhams.AsNoTracking()
            .Include(p => p.HinhAnhs).Include(p => p.ThuongHieu).Include(p => p.BienThes)
            .Where(p => ids.Contains(p.Id) && p.IsActive && p.DeletedAt == null)
            .ToDictionaryAsync(p => p.Id, cancellationToken);

        var notices = new List<string>();
        var refreshed = new List<CartItem>();
        var remaining = products.ToDictionary(p => p.Key, p => Math.Max(p.Value.SoLuongTon, 0));
        var colorRemaining = new Dictionary<long, int>();
        foreach (var item in items)
        {
            if (!products.TryGetValue(item.SanPhamId, out var sp))
            {
                notices.Add($"\"{item.Ten}\" đã ngừng bán nên được bỏ khỏi giỏ hàng.");
                continue;
            }
            var variant = VariantPricing.Resolve(sp, item.MauSac);
            if (!variant.Ok)
            {
                notices.Add(variant.Error + " Sản phẩm đã được bỏ khỏi giỏ hàng.");
                continue;
            }
            // Sản phẩm có từ 2 màu: giới hạn thêm theo tồn của màu đó (Helpers/ColorStock.cs).
            var colorVariant = ColorStock.TrackedVariant(sp.BienThes, variant.MauSac);
            var colorLabel = colorVariant == null ? "" : $" màu {colorVariant.TenBienThe}";
            var available = remaining[sp.Id];
            if (colorVariant != null)
                available = Math.Min(available, colorRemaining.GetValueOrDefault(colorVariant.Id, Math.Max(colorVariant.SoLuongTon, 0)));
            if (available <= 0)
            {
                notices.Add($"\"{sp.Ten}\"{colorLabel} đã hết hàng nên được bỏ khỏi giỏ hàng.");
                continue;
            }
            var quantity = Math.Min(item.SoLuong, available);
            if (quantity < item.SoLuong)
                notices.Add($"\"{sp.Ten}\"{colorLabel} chỉ còn {available} sản phẩm, số lượng trong giỏ đã được giảm còn {quantity}.");
            if (variant.Gia != item.Gia)
                notices.Add($"Giá \"{sp.Ten}\" đã thay đổi từ {Vnd(item.Gia)}đ thành {Vnd(variant.Gia)}đ.");
            remaining[sp.Id] -= quantity;
            if (colorVariant != null)
                colorRemaining[colorVariant.Id] = colorRemaining.GetValueOrDefault(colorVariant.Id, Math.Max(colorVariant.SoLuongTon, 0)) - quantity;

            refreshed.Add(new CartItem
            {
                Id = item.Id, SanPhamId = sp.Id, Ten = sp.Ten, Slug = sp.Slug, MauSac = variant.MauSac,
                Anh = sp.HinhAnhs.OrderByDescending(h => h.IsMain).ThenBy(h => h.ThuTu).FirstOrDefault()?.DuongDan ?? item.Anh,
                ThuongHieu = sp.ThuongHieu?.Ten, Gia = variant.Gia, SoLuong = quantity,
            });
        }

        CartHelper.SaveCart(session, refreshed);
        var couponNotice = await CouponHelper.RevalidateSessionCouponAsync(
            db, session, refreshed.Sum(i => i.ThanhTien), cancellationToken);
        if (couponNotice != null) notices.Add(couponNotice);
        return new Result(refreshed, notices, "DatabaseFallback");
    }

    private static string Vnd(decimal amount) =>
        amount.ToString("#,##0", System.Globalization.CultureInfo.GetCultureInfo("vi-VN"));
}
