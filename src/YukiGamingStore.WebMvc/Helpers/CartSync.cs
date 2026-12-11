using System.Text.Json;
using YukiGamingStore.Integrations.Cart;
using YukiGamingStore.Integrations.Coupons;
using YukiGamingStore.Integrations.Storefront;
using YukiGamingStore.Models;

namespace YukiGamingStore.Helpers;

// Đồng bộ giỏ hàng trong session với dữ liệu sản phẩm hiện tại trước khi hiển thị giỏ hàng / trang thanh toán.
// Trước đây giá lưu lúc "thêm vào giỏ" được giữ mãi: admin đổi giá, ẩn sản phẩm hoặc hết hàng thì giỏ vẫn hiện số cũ
// và khách đặt hàng theo giá cũ. Giờ: giá/tên/ảnh lấy lại từ catalog, bỏ sản phẩm ngừng bán/hết hàng,
// giảm số lượng vượt tồn kho, tính lại mã giảm giá. Notices là các câu báo cho khách biết đã đổi gì.
public static class CartSync
{
    // Nguồn dữ liệu giỏ (trang giỏ trả trong header X-Cart-Source):
    // - ApiGateway: CartService (qua ApiGateway) đã trả lời, kể cả khi giỏ trống;
    // - SessionFallback: CartService/Gateway không phản hồi, dùng bản sao trong session, giá/tồn kho hỏi CatalogService.
    public const string SourceApiGateway = "ApiGateway";
    public const string SourceSessionFallback = "SessionFallback";

    // Totals: tổng tiền CartService tính (null khi dùng nhánh dự phòng, trang tự tính từ session).
    public sealed record Result(List<CartItem> Items, List<string> Notices, string Source, CartTotalsApiModel? Totals = null);

    public static async Task<Result> RefreshAsync(
        HttpContext http, ICartApiClient cartApi, IStorefrontApiClient catalog, ILogger logger, CancellationToken cancellationToken)
    {
        var session = http.Session;
        try
        {
            // Giỏ lưu ở CartService (Helpers/CartStore.cs): đồng bộ bản sao trong session rồi nhờ CartService làm mới giá/tồn kho.
            // Luôn hỏi CartService, kể cả khi bản sao đang trống: giỏ có thể vừa được thêm ở máy khác.
            await CartStore.SyncAsync(http, cartApi, cancellationToken);
            var key = CartStore.Key(http);
            var result = await cartApi.RefreshAsync(key, cancellationToken);
            if (result.Success && result.Data is not null)
            {
                CartStore.Save(http, key, result.Data);
                // Giỏ trống vẫn là dữ liệu CartService trả về (tổng tiền = 0), không phải nhánh dự phòng.
                return new Result(result.Data.ToModels(), result.Notices ?? new List<string>(), SourceApiGateway, result.Data.Totals);
            }
        }
        catch (Exception exception) when (CartStore.IsUnavailable(exception, cancellationToken))
        {
            logger.LogWarning(exception, "Cart API through Gateway is unavailable. Cart refresh is using the session fallback.");
        }

        var items = CartHelper.GetCart(session);
        if (items.Count == 0)
            return new Result(items, new List<string>(), SourceSessionFallback);

        // Mã giảm giá kiểm tra qua API của CartService (chủ sở hữu dữ liệu mã). Test không đăng ký client thì bỏ qua.
        var coupons = http.RequestServices?.GetService(typeof(ICouponApiClient)) as ICouponApiClient;
        Result fallback;
        try
        {
            fallback = await RefreshFromCatalogAsync(session, catalog, coupons, items, cancellationToken);
        }
        catch (Exception exception) when (CartStore.IsUnavailable(exception, cancellationToken))
        {
            // CatalogService cũng không phản hồi: giữ nguyên giỏ, báo khách. Đặt hàng vẫn do OrderService kiểm tra lại giá và tồn kho.
            logger.LogWarning(exception, "Catalog API is unavailable too. The session cart is shown without refreshing prices.");
            return new Result(items, new List<string> { "Chưa kiểm tra lại được giá và tồn kho mới nhất, vui lòng tải lại trang sau ít phút." }, SourceSessionFallback);
        }
        // Bản sao vừa được sửa (giá, số lượng) mà CartService chưa biết: đẩy lên khi CartService chạy lại.
        CartStore.MarkDirty(http);
        return fallback;
    }

    // Fallback khi CartService/Gateway không phản hồi: cùng luật với CartService.RefreshAsync, sản phẩm lấy qua API
    // của CatalogService (Database per Service: WebMvc không đọc thẳng bảng sản phẩm).
    private static async Task<Result> RefreshFromCatalogAsync(
        ISession session, IStorefrontApiClient catalog, ICouponApiClient? coupons, List<CartItem> items, CancellationToken cancellationToken)
    {
        var products = (await catalog.ProductsByIdsAsync(items.Select(i => i.SanPhamId), cancellationToken))
            .Where(p => p.IsActive && p.DeletedAt == null)
            .ToDictionary(p => p.Id);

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
        if (coupons is not null)
        {
            var couponNotice = await CouponHelper.RevalidateSessionCouponAsync(
                coupons, session, refreshed.Sum(i => i.ThanhTien), cancellationToken);
            if (couponNotice != null) notices.Add(couponNotice);
        }
        return new Result(refreshed, notices, SourceSessionFallback);
    }

    private static string Vnd(decimal amount) =>
        amount.ToString("#,##0", System.Globalization.CultureInfo.GetCultureInfo("vi-VN"));
}
