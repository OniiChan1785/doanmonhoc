using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.Helpers;
using YukiGamingStore.Integrations.Cart;
using YukiGamingStore.Models;

namespace YukiGamingStore.Controllers;

public class GioHangController : Controller
{
    private readonly YukiDbContext _db;
    private readonly ICartApiClient _cartApi;
    private readonly ILogger<GioHangController> _logger;

    public GioHangController(
        YukiDbContext db,
        ICartApiClient cartApi,
        ILogger<GioHangController> logger)
    {
        _db = db;
        _cartApi = cartApi;
        _logger = logger;
    }

    // GET /gio-hang/drawer — nội dung ngăn kéo giỏ hàng (HTML fragment, nạp qua AJAX)
    [HttpGet("/gio-hang/drawer")]
    public IActionResult Drawer()
    {
        var items = CartHelper.GetCart(HttpContext.Session);
        dynamic totals = CartHelper.Totals(HttpContext.Session, items);
        Response.Headers["X-Cart-Count"] = ((int)CartHelper.Count(HttpContext.Session)).ToString();
        Response.Headers["X-Cart-Subtotal"] = ((long)totals.tam_tinh).ToString();
        return PartialView("_DrawerItems", items);
    }

    // GET /gio-hang — trang giỏ hàng
    [HttpGet("/gio-hang")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var items = CartHelper.GetCart(HttpContext.Session);
        try
        {
            var result = await _cartApi.CalculateAsync(
                items,
                CartHelper.CouponCode(HttpContext.Session),
                CartHelper.CouponDiscount(HttpContext.Session),
                cancellationToken);
            if (result.Success && result.Data is not null)
            {
                ApplyViewTotals(result.Data.Totals);
                Response.Headers["X-Cart-Source"] = "ApiGateway";
                return View("Cart", items);
            }
        }
        catch (Exception exception) when (IsCartUnavailable(exception, cancellationToken))
        {
            _logger.LogWarning(exception,
                "Cart API through Gateway is unavailable. Cart/Index is using the Session fallback.");
        }

        Response.Headers["X-Cart-Source"] = "SessionFallback";
        ViewBag.CouponNotice = await CouponHelper.RevalidateSessionCouponAsync(
            _db, HttpContext.Session, items.Sum(i => i.ThanhTien), cancellationToken);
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
        [FromBody] AddCartRequest req,
        CancellationToken cancellationToken)
    {
        var sessionItems = CartHelper.GetCart(HttpContext.Session);
        try
        {
            var result = await _cartApi.AddItemAsync(
                sessionItems,
                req.SanPhamId,
                req.SoLuong,
                req.MauSac,
                CartHelper.CouponCode(HttpContext.Session),
                CartHelper.CouponDiscount(HttpContext.Session),
                cancellationToken);

            Response.Headers["X-Cart-Source"] = "ApiGateway";
            if (!result.Success || result.Data is null)
                return Json(new { success = false, message = result.Message ?? "Không thêm được sản phẩm." });

            SaveApiState(result.Data);
            var addedItem = result.Data.Items.First(item =>
                item.ProductId == req.SanPhamId && item.Color == req.MauSac);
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

        var sp = await _db.SanPhams.Include(p => p.HinhAnhs).Include(p => p.ThuongHieu)
            .FirstOrDefaultAsync(p => p.Id == req.SanPhamId && p.IsActive);
        if (sp == null) return Json(new { success = false, message = "Sản phẩm không tồn tại." });

        var qty = req.SoLuong < 1 ? 1 : req.SoLuong;
        var items = CartHelper.GetCart(HttpContext.Session);
        var existing = items.FirstOrDefault(i => i.SanPhamId == sp.Id && i.MauSac == req.MauSac);
        var anh = sp.HinhAnhs.OrderByDescending(h => h.IsMain).ThenBy(h => h.ThuTu).FirstOrDefault()?.DuongDan;

        CartItem item;
        if (existing != null)
        {
            existing.SoLuong += qty;
            item = existing;
        }
        else
        {
            item = new CartItem
            {
                Id = items.Count > 0 ? items.Max(i => i.Id) + 1 : 1,
                SanPhamId = sp.Id, Ten = sp.Ten, Slug = sp.Slug, Anh = anh,
                ThuongHieu = sp.ThuongHieu?.Ten, Gia = sp.GiaBan, SoLuong = qty, MauSac = req.MauSac,
            };
            items.Add(item);
        }
        CartHelper.SaveCart(HttpContext.Session, items);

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

    // PATCH /gio-hang/{itemId} — cập nhật số lượng
    [HttpPatch("/gio-hang/{itemId:int}")]
    public async Task<IActionResult> Update(
        int itemId,
        [FromBody] UpdateCartRequest req,
        CancellationToken cancellationToken)
    {
        var items = CartHelper.GetCart(HttpContext.Session);
        try
        {
            var result = await _cartApi.UpdateItemAsync(
                items,
                itemId,
                req.SoLuong,
                CartHelper.CouponCode(HttpContext.Session),
                CartHelper.CouponDiscount(HttpContext.Session),
                cancellationToken);
            Response.Headers["X-Cart-Source"] = "ApiGateway";
            if (!result.Success || result.Data is null)
                return Json(new { success = false, message = result.Message ?? "Không cập nhật được giỏ hàng." });

            SaveApiState(result.Data);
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

        var it = items.FirstOrDefault(i => i.Id == itemId);
        if (it == null) return Json(new { success = false, message = "Không tìm thấy sản phẩm trong giỏ." });
        it.SoLuong = req.SoLuong < 1 ? 1 : req.SoLuong;
        CartHelper.SaveCart(HttpContext.Session, items);
        return Json(new { success = true, data = new { tong = CartHelper.Totals(HttpContext.Session, items), cart_count = CartHelper.Count(HttpContext.Session) } });
    }

    // DELETE /gio-hang/{itemId} — xóa khỏi giỏ
    [HttpDelete("/gio-hang/{itemId:int}")]
    public async Task<IActionResult> Remove(int itemId, CancellationToken cancellationToken)
    {
        var items = CartHelper.GetCart(HttpContext.Session);
        try
        {
            var result = await _cartApi.RemoveItemAsync(
                items,
                itemId,
                CartHelper.CouponCode(HttpContext.Session),
                CartHelper.CouponDiscount(HttpContext.Session),
                cancellationToken);
            Response.Headers["X-Cart-Source"] = "ApiGateway";
            if (!result.Success || result.Data is null)
                return Json(new { success = false, message = result.Message ?? "Không xóa được sản phẩm." });

            SaveApiState(result.Data);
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

        items.RemoveAll(i => i.Id == itemId);
        CartHelper.SaveCart(HttpContext.Session, items);
        return Json(new { success = true, data = new { tong = CartHelper.Totals(HttpContext.Session, items), cart_count = CartHelper.Count(HttpContext.Session) } });
    }

    // POST /gio-hang/coupon — áp mã giảm giá
    [HttpPost("/gio-hang/coupon")]
    public async Task<IActionResult> Coupon(
        [FromBody] CouponRequest req,
        CancellationToken cancellationToken)
    {
        var items = CartHelper.GetCart(HttpContext.Session);
        try
        {
            var result = await _cartApi.ApplyCouponAsync(
                items,
                req.MaCode,
                CartHelper.CouponCode(HttpContext.Session),
                CartHelper.CouponDiscount(HttpContext.Session),
                cancellationToken);
            Response.Headers["X-Cart-Source"] = "ApiGateway";
            if (!result.Success || result.Data is null)
                return Json(new { success = false, message = result.Message ?? "Mã giảm giá không hợp lệ." });

            SaveApiState(result.Data);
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

        decimal tamTinh = items.Sum(i => i.ThanhTien);
        var code = (req.MaCode ?? "").Trim();

        var couponResult = await CouponHelper.ValidateAsync(_db, code, tamTinh, cancellationToken);
        if (!couponResult.Success) return Json(new { success = false, message = couponResult.Message });

        CartHelper.SetCoupon(HttpContext.Session, code, couponResult.Discount);
        return Json(new { success = true, message = couponResult.Message, data = CartHelper.Totals(HttpContext.Session, items) });
    }

    private void SaveApiState(CartStateApiModel state)
    {
        CartHelper.SaveCart(HttpContext.Session, state.ToModels());
        if (string.IsNullOrWhiteSpace(state.CouponCode))
            CartHelper.ClearCoupon(HttpContext.Session);
        else
            CartHelper.SetCoupon(HttpContext.Session, state.CouponCode, state.CouponDiscount);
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
        exception is HttpRequestException
        || exception is JsonException
        || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested);

    // GET /gio-hang/count
    [HttpGet("/gio-hang/count")]
    public IActionResult Count() => Json(new { count = CartHelper.Count(HttpContext.Session) });
}
