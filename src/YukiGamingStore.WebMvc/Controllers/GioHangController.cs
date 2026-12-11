using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using YukiGamingStore.Helpers;
using YukiGamingStore.Integrations.Cart;
using YukiGamingStore.Integrations.Coupons;
using YukiGamingStore.Integrations.Storefront;
using YukiGamingStore.Models;

namespace YukiGamingStore.Controllers;

public class GioHangController : Controller
{
    // Sản phẩm (giá, tồn kho) hỏi CatalogService qua API; WebMvc không đọc thẳng bảng sản phẩm (Database per Service).
    private readonly IStorefrontApiClient _catalog;
    private readonly ICartApiClient _cartApi;
    private readonly ICouponApiClient _coupons;
    private readonly ILogger<GioHangController> _logger;

    public GioHangController(
        IStorefrontApiClient catalog,
        ICartApiClient cartApi,
        ICouponApiClient coupons,
        ILogger<GioHangController> logger)
    {
        _catalog = catalog;
        _cartApi = cartApi;
        _coupons = coupons;
        _logger = logger;
    }

    // GET /gio-hang/drawer — nội dung ngăn kéo giỏ hàng (HTML fragment, nạp qua AJAX)
    [HttpGet("/gio-hang/drawer")]
    public async Task<IActionResult> Drawer(CancellationToken cancellationToken)
    {
        // Giỏ lưu ở CartService: lấy giỏ đang lưu (có thể vừa đổi ở máy khác); CartService tắt thì dùng bản sao trong session.
        var items = await CartStore.LoadAsync(HttpContext, _cartApi, _logger, cancellationToken, fresh: true);
        dynamic totals = CartHelper.Totals(HttpContext.Session, items);
        Response.Headers["X-Cart-Count"] = ((int)CartHelper.Count(HttpContext.Session)).ToString();
        Response.Headers["X-Cart-Subtotal"] = ((long)totals.tam_tinh).ToString();
        return PartialView("_DrawerItems", items);
    }

    // GET /gio-hang — trang giỏ hàng
    [HttpGet("/gio-hang")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        // Lấy lại giá/tồn kho hiện tại trước khi hiển thị (xem Helpers/CartSync.cs).
        var sync = await CartSync.RefreshAsync(HttpContext, _cartApi, _catalog, _logger, cancellationToken);
        // Thông báo do trang thanh toán chuyển sang (giỏ bị làm trống khi đồng bộ) được hiển thị trước.
        var notices = (TempData["CartNotices"] as string)?
            .Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList() ?? new List<string>();
        notices.AddRange(sync.Notices);
        ViewBag.CartNotices = notices;
        var items = sync.Items;
        Response.Headers["X-Cart-Source"] = sync.Source;
        if (sync.Source == CartSync.SourceApiGateway)
        {
            // CartService đã trả lời (kể cả giỏ trống): dùng tổng tiền của CartService.
            ApplyViewTotals(sync.Totals ?? new CartTotalsApiModel());
            return View("Cart", items);
        }

        // Nhánh dự phòng: CartService/Gateway không phản hồi, tự tính tổng từ session.
        ViewBag.CouponNotice = await CouponHelper.RevalidateSessionCouponAsync(
            _coupons, HttpContext.Session, items.Sum(i => i.ThanhTien), cancellationToken);
        dynamic t = CartHelper.Totals(HttpContext.Session, items);
        ViewBag.TamTinh = (long)t.tam_tinh;
        ViewBag.PhiShip = (long)t.phi_ship;
        ViewBag.GiamGia = (long)t.giam_gia;
        ViewBag.TongTien = (long)t.tong_tien;
        return View("Cart", items);
    }

    // POST /gio-hang — thêm vào giỏ (JSON)
    [HttpPost("/gio-hang")]
    public async Task<IActionResult> Add(
        [FromBody] AddCartRequest? req,
        CancellationToken cancellationToken)
    {
        if (req is null) return InvalidCartRequest();
        if (req.SoLuong < 1) return InvalidQuantity();
        var cartKey = CartStore.Key(HttpContext);
        try
        {
            await CartStore.SyncAsync(HttpContext, _cartApi, cancellationToken);
            var result = await _cartApi.AddItemAsync(cartKey, req.SanPhamId, req.SoLuong, req.MauSac, cancellationToken);

            Response.Headers["X-Cart-Source"] = "ApiGateway";
            if (!result.Success || result.Data is null)
                return Json(new { success = false, message = result.Message ?? "Không thêm được sản phẩm." });

            CartStore.Save(HttpContext, cartKey, result.Data);
            // CartService có thể chuẩn hóa tên màu hoặc gán màu mặc định (thêm nhanh không chọn màu),
            // nên không so khớp tuyệt đối với màu gửi lên.
            var sameProduct = result.Data.Items.Where(item => item.ProductId == req.SanPhamId).ToList();
            var addedItem = sameProduct.FirstOrDefault(item =>
                    string.Equals(item.Color?.Trim(), req.MauSac?.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? sameProduct.Last();
            return Json(new
            {
                success = true,
                data = new
                {
                    cart_count = result.Data.CartCount,
                    tong = LegacyTotals(result.Data.Totals),
                    item = new
                    {
                        id = addedItem.Id,
                        so_luong = addedItem.Quantity,
                        gia_tai_thoi_diem = (long)addedItem.Price,
                        mau_sac = addedItem.Color,
                        san_pham = new
                        {
                            ten = addedItem.Name,
                            hinh_anh = new[]
                            {
                                new { duong_dan = addedItem.Image ?? "assets/images/library/logo.png" }
                            }
                        }
                    }
                }
            });
        }
        catch (Exception exception) when (IsCartUnavailable(exception, cancellationToken))
        {
            _logger.LogWarning(exception,
                "Cart API through Gateway is unavailable. Cart/Add is using the Session fallback.");
            Response.Headers["X-Cart-Source"] = "SessionFallback";
        }

        SanPham? sp;
        try
        {
            sp = await FindActiveProductAsync(req.SanPhamId, cancellationToken);
        }
        catch (Exception exception) when (CartStore.IsUnavailable(exception, cancellationToken))
        {
            _logger.LogWarning(exception, "CartService and CatalogService are unavailable. Cart/Add failed.");
            return Json(new { success = false, message = BusyMessage });
        }
        if (sp == null) return Json(new { success = false, message = "Sản phẩm không tồn tại hoặc đã ngừng bán." });
        var variant = VariantPricing.Resolve(sp, req.MauSac);
        if (!variant.Ok) return Json(new { success = false, message = variant.Error });

        var qty = req.SoLuong < 1 ? 1 : req.SoLuong;
        var items = CartHelper.GetCart(HttpContext.Session);
        // Cùng luật với CartService.AddItemAsync: tồn kho tính theo sản phẩm, cộng mọi dòng cùng sản phẩm.
        var alreadyInCart = items.Where(i => i.SanPhamId == sp.Id).Sum(i => i.SoLuong);
        if (sp.SoLuongTon <= 0)
            return Json(new { success = false, message = $"\"{sp.Ten}\" đã hết hàng." });
        if (alreadyInCart + qty > sp.SoLuongTon)
            return Json(new { success = false, message = alreadyInCart > 0
                ? $"Chỉ còn {sp.SoLuongTon} sản phẩm \"{sp.Ten}\", giỏ hàng đã có {alreadyInCart}."
                : $"Chỉ còn {sp.SoLuongTon} sản phẩm \"{sp.Ten}\" trong kho." });
        var colorError = ColorStock.CartError(sp, variant.MauSac,
            items.Where(i => i.SanPhamId == sp.Id && YukiGamingStore.Shared.ColorStockRules.SameColor(i.MauSac, variant.MauSac)).Sum(i => i.SoLuong) + qty);
        if (colorError != null) return Json(new { success = false, message = colorError });
        var existing = items.FirstOrDefault(i => i.SanPhamId == sp.Id && i.MauSac == variant.MauSac);
        var anh = sp.HinhAnhs.OrderByDescending(h => h.IsMain).ThenBy(h => h.ThuTu).FirstOrDefault()?.DuongDan;

        CartItem item;
        if (existing != null)
        {
            existing.SoLuong += qty;
            existing.Gia = variant.Gia; // giá hiện tại (kể cả chênh lệch theo màu), không giữ giá lúc thêm lần đầu
            item = existing;
        }
        else
        {
            item = new CartItem
            {
                Id = items.Count > 0 ? items.Max(i => i.Id) + 1 : 1,
                SanPhamId = sp.Id, Ten = sp.Ten, Slug = sp.Slug, Anh = anh,
                ThuongHieu = sp.ThuongHieu?.Ten, Gia = variant.Gia, SoLuong = qty, MauSac = variant.MauSac,
            };
            items.Add(item);
        }
        CartHelper.SaveCart(HttpContext.Session, items);
        CartStore.MarkDirty(HttpContext);

        return Json(new
        {
            success = true,
            data = new
            {
                cart_count = CartHelper.Count(HttpContext.Session),
                tong = CartHelper.Totals(HttpContext.Session, items),
                item = new
                {
                    id = item.Id,
                    so_luong = item.SoLuong,
                    gia_tai_thoi_diem = (long)item.Gia,
                    mau_sac = item.MauSac,
                    san_pham = new { ten = item.Ten, hinh_anh = new[] { new { duong_dan = item.Anh ?? "assets/images/library/logo.png" } } }
                }
            }
        });
    }

    // Nội dung gửi lên không phải JSON hợp lệ (trang web luôn gửi đúng, chỉ xảy ra khi bị gửi tay/giả mạo):
    // trả 400 cùng dạng {success, message} mà JavaScript giỏ hàng đang đọc, thay vì để văng lỗi 500.
    private BadRequestObjectResult InvalidCartRequest() =>
        BadRequest(new { success = false, message = "Dữ liệu gửi lên không hợp lệ." });

    // Số lượng 0 hoặc âm (gõ tay ô số lượng, form sửa tay): báo cho khách thay vì âm thầm đổi thành 1.
    private BadRequestObjectResult InvalidQuantity() =>
        BadRequest(new { success = false, message = "Số lượng phải từ 1 trở lên." });

    // PATCH /gio-hang/{itemId} — cập nhật số lượng
    [HttpPatch("/gio-hang/{itemId:int}")]
    public async Task<IActionResult> Update(
        int itemId,
        [FromBody] UpdateCartRequest? req,
        CancellationToken cancellationToken)
    {
        if (req is null) return InvalidCartRequest();
        if (req.SoLuong < 1) return InvalidQuantity();
        var cartKey = CartStore.Key(HttpContext);
        try
        {
            await CartStore.SyncAsync(HttpContext, _cartApi, cancellationToken);
            var result = await _cartApi.UpdateItemAsync(cartKey, itemId, req.SoLuong, cancellationToken);
            Response.Headers["X-Cart-Source"] = "ApiGateway";
            if (!result.Success || result.Data is null)
                return Json(new { success = false, message = result.Message ?? "Không cập nhật được giỏ hàng." });

            CartStore.Save(HttpContext, cartKey, result.Data);
            return Json(new
            {
                success = true,
                data = new { tong = LegacyTotals(result.Data.Totals), cart_count = result.Data.CartCount }
            });
        }
        catch (Exception exception) when (IsCartUnavailable(exception, cancellationToken))
        {
            _logger.LogWarning(exception,
                "Cart API through Gateway is unavailable. Cart/Update is using the Session fallback.");
            Response.Headers["X-Cart-Source"] = "SessionFallback";
        }

        var items = CartHelper.GetCart(HttpContext.Session);
        var it = items.FirstOrDefault(i => i.Id == itemId);
        if (it == null) return Json(new { success = false, message = "Không tìm thấy sản phẩm trong giỏ." });
        var newQty = req.SoLuong < 1 ? 1 : req.SoLuong;
        SanPham? product;
        try
        {
            product = await FindActiveProductAsync(it.SanPhamId, cancellationToken);
        }
        catch (Exception exception) when (CartStore.IsUnavailable(exception, cancellationToken))
        {
            _logger.LogWarning(exception, "CartService and CatalogService are unavailable. Cart/Update failed.");
            return Json(new { success = false, message = BusyMessage });
        }
        if (product == null) return Json(new { success = false, message = $"\"{it.Ten}\" đã ngừng bán, vui lòng xóa khỏi giỏ hàng." });
        var variant = VariantPricing.Resolve(product, it.MauSac);
        if (!variant.Ok) return Json(new { success = false, message = variant.Error + " Vui lòng xóa khỏi giỏ hàng." });
        var otherLines = items.Where(i => i.SanPhamId == it.SanPhamId && i.Id != itemId).Sum(i => i.SoLuong);
        if (otherLines + newQty > product.SoLuongTon)
            return Json(new { success = false, message = $"Chỉ còn {product.SoLuongTon} sản phẩm \"{product.Ten}\" trong kho." });
        var colorError = ColorStock.CartError(product, variant.MauSac,
            items.Where(i => i.SanPhamId == it.SanPhamId && i.Id != itemId && YukiGamingStore.Shared.ColorStockRules.SameColor(i.MauSac, variant.MauSac)).Sum(i => i.SoLuong) + newQty);
        if (colorError != null) return Json(new { success = false, message = colorError });
        it.SoLuong = newQty;
        it.Gia = variant.Gia;
        it.MauSac = variant.MauSac;
        CartHelper.SaveCart(HttpContext.Session, items);
        CartStore.MarkDirty(HttpContext);
        return Json(new { success = true, data = new { tong = CartHelper.Totals(HttpContext.Session, items), cart_count = CartHelper.Count(HttpContext.Session) } });
    }

    // DELETE /gio-hang/{itemId} — xóa khỏi giỏ
    [HttpDelete("/gio-hang/{itemId:int}")]
    public async Task<IActionResult> Remove(int itemId, CancellationToken cancellationToken)
    {
        var cartKey = CartStore.Key(HttpContext);
        try
        {
            await CartStore.SyncAsync(HttpContext, _cartApi, cancellationToken);
            var result = await _cartApi.RemoveItemAsync(cartKey, itemId, cancellationToken);
            Response.Headers["X-Cart-Source"] = "ApiGateway";
            if (!result.Success || result.Data is null)
                return Json(new { success = false, message = result.Message ?? "Không xóa được sản phẩm." });

            CartStore.Save(HttpContext, cartKey, result.Data);
            return Json(new
            {
                success = true,
                data = new { tong = LegacyTotals(result.Data.Totals), cart_count = result.Data.CartCount }
            });
        }
        catch (Exception exception) when (IsCartUnavailable(exception, cancellationToken))
        {
            _logger.LogWarning(exception,
                "Cart API through Gateway is unavailable. Cart/Remove is using the Session fallback.");
            Response.Headers["X-Cart-Source"] = "SessionFallback";
        }

        var items = CartHelper.GetCart(HttpContext.Session);
        items.RemoveAll(i => i.Id == itemId);
        CartHelper.SaveCart(HttpContext.Session, items);
        CartStore.MarkDirty(HttpContext);
        return Json(new { success = true, data = new { tong = CartHelper.Totals(HttpContext.Session, items), cart_count = CartHelper.Count(HttpContext.Session) } });
    }

    // POST /gio-hang/coupon — áp mã giảm giá
    [HttpPost("/gio-hang/coupon")]
    public async Task<IActionResult> Coupon(
        [FromBody] CouponRequest? req,
        CancellationToken cancellationToken)
    {
        if (req is null) return InvalidCartRequest();
        var cartKey = CartStore.Key(HttpContext);
        try
        {
            await CartStore.SyncAsync(HttpContext, _cartApi, cancellationToken);
            var result = await _cartApi.ApplyCouponAsync(cartKey, req.MaCode, cancellationToken);
            Response.Headers["X-Cart-Source"] = "ApiGateway";
            if (!result.Success || result.Data is null)
                return Json(new { success = false, message = result.Message ?? "Mã giảm giá không hợp lệ." });

            CartStore.Save(HttpContext, cartKey, result.Data);
            return Json(new
            {
                success = true,
                message = result.Message,
                data = LegacyTotals(result.Data.Totals)
            });
        }
        catch (Exception exception) when (IsCartUnavailable(exception, cancellationToken))
        {
            _logger.LogWarning(exception,
                "Cart API through Gateway is unavailable. Cart/Coupon is using the Session fallback.");
            Response.Headers["X-Cart-Source"] = "SessionFallback";
        }

        var items = CartHelper.GetCart(HttpContext.Session);
        decimal tamTinh = items.Sum(i => i.ThanhTien);
        var code = (req.MaCode ?? "").Trim();

        var couponResult = await CouponHelper.ValidateAsync(_coupons, code, tamTinh, cancellationToken);
        if (!couponResult.Success) return Json(new { success = false, message = couponResult.Message });

        CartHelper.SetCoupon(HttpContext.Session, code, couponResult.Discount);
        CartStore.MarkDirty(HttpContext);
        return Json(new { success = true, message = couponResult.Message, data = CartHelper.Totals(HttpContext.Session, items) });
    }

    private void ApplyViewTotals(CartTotalsApiModel totals)
    {
        ViewBag.TamTinh = (long)totals.Subtotal;
        ViewBag.PhiShip = (long)totals.ShippingFee;
        ViewBag.GiamGia = (long)totals.Discount;
        ViewBag.TongTien = (long)totals.Total;
    }

    private static object LegacyTotals(CartTotalsApiModel totals) => new
    {
        tam_tinh = (long)totals.Subtotal,
        phi_ship = (long)totals.ShippingFee,
        giam_gia = (long)totals.Discount,
        tong_tien = (long)totals.Total
    };

    private static bool IsCartUnavailable(Exception exception, CancellationToken cancellationToken) =>
        CartStore.IsUnavailable(exception, cancellationToken);

    // GET /gio-hang/count
    [HttpGet("/gio-hang/count")]
    public async Task<IActionResult> Count(CancellationToken cancellationToken) =>
        Json(new { count = (await CartStore.LoadAsync(HttpContext, _cartApi, _logger, cancellationToken, fresh: true)).Sum(i => i.SoLuong) });

    private const string BusyMessage = "Hệ thống sản phẩm tạm thời không phản hồi, vui lòng thử lại sau ít phút.";

    // Sản phẩm đang bán, lấy qua CatalogService (nhánh dự phòng khi CartService không phản hồi).
    private async Task<SanPham?> FindActiveProductAsync(long productId, CancellationToken cancellationToken)
    {
        var products = await _catalog.ProductsByIdsAsync(new[] { productId }, cancellationToken);
        return products.FirstOrDefault(p => p.Id == productId && p.IsActive && p.DeletedAt == null);
    }
}
