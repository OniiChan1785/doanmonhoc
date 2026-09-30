using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.Helpers;
using YukiGamingStore.Integrations.Orders;
using YukiGamingStore.Models;

namespace YukiGamingStore.Controllers;

[Authorize] // bắt buộc đăng nhập mới thanh toán
public class CheckoutController : Controller
{
    private readonly YukiDbContext _db;
    private readonly IOrderApiClient _orderApi;
    private readonly ILogger<CheckoutController> _logger;

    public CheckoutController(
        YukiDbContext db,
        IOrderApiClient orderApi,
        ILogger<CheckoutController> logger)
    {
        _db = db;
        _orderApi = orderApi;
        _logger = logger;
    }

    // GET /thanh-toan
    [HttpGet("/thanh-toan")]
    public IActionResult Index()
    {
        var items = CartHelper.GetCart(HttpContext.Session);
        if (items.Count == 0) return Redirect("/gio-hang");

        dynamic t = CartHelper.Totals(HttpContext.Session, items);
        ViewBag.TamTinh = (long)t.tam_tinh;
        ViewBag.PhiShip = (long)t.phi_ship;
        ViewBag.GiamGia = (long)t.giam_gia;
        ViewBag.TongTien = (long)t.tong_tien;
        ViewBag.HoTen = User.Identity?.Name ?? "";
        ViewBag.Email = User.FindFirstValue(ClaimTypes.Email) ?? "";
        return View(items);
    }

    // POST /thanh-toan — tạo đơn hàng
    [HttpPost("/thanh-toan")]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> Place(string ten_nguoi_nhan, string sdt_nguoi_nhan, string? email,
        string tinh_thanh, string quan_huyen, string dia_chi_giao_hang, string? ghi_chu,
        long phi_ship, string phuong_thuc_thanh_toan,
        CancellationToken cancellationToken)
    {
        var items = CartHelper.GetCart(HttpContext.Session);
        if (items.Count == 0) return Redirect("/gio-hang");

        var uid = long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        decimal tamTinh = items.Sum(i => i.ThanhTien);
        dynamic t = CartHelper.Totals(HttpContext.Session, items);
        decimal giamGia = (long)t.giam_gia;
        decimal tongTien = tamTinh + phi_ship - giamGia;

        var ma = "SKT" + DateTime.Now.ToString("yyMMddHHmmssfff");
        var maGiamGiaCode = CartHelper.CouponCode(HttpContext.Session);

        try
        {
            var result = await _orderApi.CreateAsync(new CreateOrderApiRequest
            {
                OrderCode = ma,
                UserId = uid,
                RecipientName = ten_nguoi_nhan,
                RecipientPhone = sdt_nguoi_nhan,
                RecipientEmail = email ?? User.FindFirstValue(ClaimTypes.Email),
                DeliveryAddress = dia_chi_giao_hang,
                Province = tinh_thanh,
                District = quan_huyen,
                ShippingFee = phi_ship,
                Discount = giamGia,
                CouponCode = maGiamGiaCode,
                PaymentMethod = phuong_thuc_thanh_toan ?? "cod",
                Note = ghi_chu,
                Items = items.Select(item => new CreateOrderItemApiRequest
                {
                    ProductId = item.SanPhamId,
                    ProductName = item.Ten,
                    ProductImage = item.Anh,
                    Color = item.MauSac,
                    Quantity = item.SoLuong,
                    UnitPrice = item.Gia
                }).ToList()
            }, cancellationToken);

            Response.Headers["X-Order-Source"] = "ApiGateway";
            if (!result.Success || result.Order is null)
            {
                TempData["CheckoutError"] = result.Message ?? "Không tạo được đơn hàng.";
                return Redirect("/thanh-toan");
            }

            CartHelper.SaveCart(HttpContext.Session, new List<CartItem>());
            CartHelper.ClearCoupon(HttpContext.Session);
            return Redirect("/don-hang/thanh-cong/" + result.Order.OrderCode);
        }
        catch (Exception exception) when (IsOrderUnavailable(exception, cancellationToken))
        {
            _logger.LogWarning(exception,
                "Order API through Gateway is unavailable. Checkout/Place is using the database fallback.");
            Response.Headers["X-Order-Source"] = "DatabaseFallback";
        }

        await using var fallbackTransaction = await _db.Database.BeginTransactionAsync(cancellationToken);

        // Trừ kho nguyên tử ngay tại DB: điều kiện SoLuongTon đủ hàng nằm trong WHERE
        // của UPDATE nên SQL Server tự khóa dòng trong transaction này. Nếu thiếu hàng
        // thì rollback toàn bộ, không tạo đơn/thanh toán trên phần trừ kho dở dang.
        foreach (var it in items)
        {
            var rowsUpdated = await _db.SanPhams
                .Where(sp => sp.Id == it.SanPhamId && sp.SoLuongTon >= it.SoLuong)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(sp => sp.SoLuongTon, sp => sp.SoLuongTon - it.SoLuong)
                    .SetProperty(sp => sp.LuotBan, sp => sp.LuotBan + it.SoLuong));
            if (rowsUpdated == 0)
            {
                await fallbackTransaction.RollbackAsync(cancellationToken);
                TempData["CheckoutError"] = $"Sản phẩm \"{it.Ten}\" không đủ hàng trong kho.";
                return Redirect("/thanh-toan");
            }
        }

        var don = new DonHang
        {
            MaDonHang = ma,
            TaiKhoanId = uid,
            TenNguoiNhan = ten_nguoi_nhan,
            SdtNguoiNhan = sdt_nguoi_nhan,
            EmailNguoiNhan = email ?? User.FindFirstValue(ClaimTypes.Email),
            DiaChiGiaoHang = dia_chi_giao_hang,
            TinhThanh = tinh_thanh,
            QuanHuyen = quan_huyen,
            TamTinh = tamTinh,
            PhiShip = phi_ship,
            GiamGia = giamGia,
            TongTien = tongTien,
            PhuongThucThanhToan = phuong_thuc_thanh_toan ?? "cod",
            TrangThaiThanhToan = "chua_thanh_toan",
            TrangThaiDonHang = "cho_xac_nhan",
            GhiChu = ghi_chu,
            CreatedAt = DateTime.Now,
            UpdatedAt = DateTime.Now,
        };
        _db.DonHangs.Add(don);
        await _db.SaveChangesAsync();

        foreach (var it in items)
        {
            _db.ChiTietDonHangs.Add(new ChiTietDonHang
            {
                DonHangId = don.Id, SanPhamId = it.SanPhamId, TenSanPham = it.Ten,
                AnhSanPham = it.Anh, MauSac = it.MauSac, SoLuong = it.SoLuong,
                DonGia = it.Gia, ThanhTien = it.ThanhTien,
                CreatedAt = DateTime.Now, UpdatedAt = DateTime.Now,
            });
        }

        // Lưu thanh toán
        _db.ThanhToans.Add(new ThanhToan
        {
            DonHangId = don.Id, CongThanhToan = don.PhuongThucThanhToan, SoTien = tongTien,
            TrangThai = "pending", CreatedAt = DateTime.Now, UpdatedAt = DateTime.Now,
        });

        // Thông báo cho admin có đơn mới
        _db.ThongBaos.Add(new ThongBao
        {
            DoiTuong = "admin", Loai = "don_hang", TieuDe = "Đơn hàng mới " + ma,
            NoiDung = $"Khách {ten_nguoi_nhan} vừa đặt đơn {ma} trị giá {tongTien:#,##0}đ.",
            Link = "/admin/don-hang", DaDoc = false, CreatedAt = DateTime.Now,
        });

        if (giamGia > 0 && !string.IsNullOrWhiteSpace(maGiamGiaCode))
        {
            var coupon = await _db.MaGiamGias.FirstOrDefaultAsync(m => m.MaCode == maGiamGiaCode.Trim());
            if (coupon != null)
            {
                coupon.SoLanDaDung += 1;
                coupon.UpdatedAt = DateTime.Now;
            }
        }

        await _db.SaveChangesAsync();
        await fallbackTransaction.CommitAsync(cancellationToken);

        // Xóa giỏ + coupon
        CartHelper.SaveCart(HttpContext.Session, new List<CartItem>());
        CartHelper.ClearCoupon(HttpContext.Session);

        return Redirect("/don-hang/thanh-cong/" + ma);
    }

    private static bool IsOrderUnavailable(Exception exception, CancellationToken cancellationToken) =>
        exception is HttpRequestException
        || exception is JsonException
        || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested);
}
