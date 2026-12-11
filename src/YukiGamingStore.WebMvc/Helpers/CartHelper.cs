using System.Text.Json;
using YukiGamingStore.Models;

namespace YukiGamingStore.Helpers;

// Quản lý giỏ hàng trong Session
public static class CartHelper
{
    private const string CartKey = "cart";
    private const string CouponKey = "coupon_code";
    private const string DiscountKey = "coupon_discount";

    public static List<CartItem> GetCart(ISession session)
    {
        var json = session.GetString(CartKey);
        if (string.IsNullOrEmpty(json)) return new List<CartItem>();
        try { return JsonSerializer.Deserialize<List<CartItem>>(json) ?? new(); }
        catch { return new(); }
    }

    public static void SaveCart(ISession session, List<CartItem> items)
        => session.SetString(CartKey, JsonSerializer.Serialize(items));

    public static int Count(ISession session) => GetCart(session).Sum(i => i.SoLuong);

    public static void SetCoupon(ISession session, string code, decimal discount)
    {
        session.SetString(CouponKey, code);
        session.SetString(DiscountKey, discount.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    public static void ClearCoupon(ISession session)
    {
        session.Remove(CouponKey);
        session.Remove(DiscountKey);
    }

    public static string? CouponCode(ISession session) => session.GetString(CouponKey);

    public static decimal CouponDiscount(ISession session)
    {
        var value = session.GetString(DiscountKey);
        return !string.IsNullOrEmpty(value) && decimal.TryParse(
            value,
            System.Globalization.NumberStyles.Any,
            System.Globalization.CultureInfo.InvariantCulture,
            out var discount)
            ? discount
            : 0;
    }

    // Quy tắc phí ship nằm ở Shared/ShippingRules.cs (dùng chung với CartService và OrderService).
    public const long ExpressShippingFee = YukiGamingStore.Shared.ShippingRules.ExpressFee;

    public const long FreeShippingThreshold = YukiGamingStore.Shared.ShippingRules.FreeShippingThreshold;
    public const long StandardShippingFeeAmount = YukiGamingStore.Shared.ShippingRules.StandardFee;

    public static long StandardShippingFee(decimal tamTinh) => YukiGamingStore.Shared.ShippingRules.Standard(tamTinh);

    // Trả về object tổng tiền theo đúng hợp đồng JS: tam_tinh, phi_ship, giam_gia, tong_tien
    public static object Totals(ISession session, List<CartItem>? items = null)
    {
        items ??= GetCart(session);
        decimal tamTinh = items.Sum(i => i.ThanhTien);
        decimal phiShip = StandardShippingFee(tamTinh);

        decimal giamGia = 0;
        var d = session.GetString(DiscountKey);
        if (!string.IsNullOrEmpty(d) && decimal.TryParse(d, System.Globalization.NumberStyles.Any,
            System.Globalization.CultureInfo.InvariantCulture, out var dv)) giamGia = dv;
        if (giamGia > tamTinh) giamGia = tamTinh;

        decimal tongTien = tamTinh + phiShip - giamGia;
        return new
        {
            tam_tinh = (long)tamTinh,
            phi_ship = (long)phiShip,
            giam_gia = (long)giamGia,
            tong_tien = (long)tongTien,
        };
    }
}
