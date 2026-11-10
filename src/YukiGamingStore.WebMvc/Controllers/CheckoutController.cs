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
    public async Task<IActionResult> Index()
    {
        var items = CartHelper.GetCart(HttpContext.Session);
        if (items.Count == 0) return Redirect("/gio-hang");

        ViewBag.CouponNotice = await CouponHelper.RevalidateSessionCouponAsync(
            _db, HttpContext.Session, items.Sum(i => i.ThanhTien), HttpContext.RequestAborted);
        dynamic t = CartHelper.Totals(HttpContext.Session, items);
        ViewBag.TamTinh = (long)t.tam_tinh;
        ViewBag.PhiShip = (long)t.phi_ship;
        ViewBag.GiamGia = (long)t.giam_gia;
        ViewBag.TongTien = (long)t.tong_tien;
        ViewBag.HoTen = User.Identity?.Name ?? "";
        ViewBag.Email = User.FindFirstValue(ClaimTypes.Email) ?? "";

        var uid = long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        ViewBag.SavedAddresses = await _db.DiaChis
            .Where(x => x.TaiKhoanId == uid && x.DeletedAt == null)
            .OrderByDescending(x => x.IsMacDinh)
            .ThenByDescending(x => x.Id)
            .ToListAsync();
        return View(items);
    }

    // POST /thanh-toan — tạo đơn hàng
    [HttpPost("/thanh-toan")]
    public async Task<IActionResult> Place(string ten_nguoi_nhan, string sdt_nguoi_nhan, string? email,
        string tinh_thanh, string quan_huyen, string? phuong_xa, string dia_chi_giao_hang, string? ghi_chu,
        long phi_ship, string phuong_thuc_thanh_toan,
        CancellationToken cancellationToken)
    {
        var items = CartHelper.GetCart(HttpContext.Session);
        if (items.Count == 0) return Redirect("/gio-hang");

        var uid = long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        decimal tamTinh = items.Sum(i => i.ThanhTien);

        // Phí ship do server quyết định theo lựa chọn giao hàng, không tin số tiền gửi lên từ form
        // (sửa form gửi phi_ship âm sẽ kéo tổng tiền đơn hàng về 0).
        phi_ship = phi_ship == CartHelper.ExpressShippingFee
            ? CartHelper.ExpressShippingFee
            : CartHelper.StandardShippingFee(tamTinh);

        // Kiểm tra lại mã giảm giá ngay tại thời điểm đặt hàng (không tin số liệu cũ trong session):
        // tránh trường hợp mã hết hạn/hết lượt/đơn không còn đủ tối thiểu giữa lúc xem trang và lúc bấm đặt hàng.
        var maGiamGiaCode = CartHelper.CouponCode(HttpContext.Session);
        decimal giamGia = 0;
        if (!string.IsNullOrWhiteSpace(maGiamGiaCode))
        {
            var couponCheck = await CouponHelper.ValidateAsync(_db, maGiamGiaCode, tamTinh, cancellationToken);
            if (couponCheck.Success)
            {
                giamGia = couponCheck.Discount;
            }
            else
            {
                CartHelper.ClearCoupon(HttpContext.Session);
                maGiamGiaCode = null;
                TempData["CheckoutError"] = $"Mã giảm giá không còn áp dụng được ({couponCheck.Message}). Vui lòng kiểm tra lại đơn hàng.";
                return Redirect("/thanh-toan");
            }
        }
        decimal tongTien = tamTinh + phi_ship - giamGia;

        var ma = "SKT" + DateTime.Now.ToString("yyMMddHHmmssfff");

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
                Ward = phuong_xa,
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

            await SaveRecentAddressAsync(uid, ten_nguoi_nhan, sdt_nguoi_nhan, tinh_thanh, quan_huyen, phuong_xa, dia_chi_giao_hang, cancellationToken);
            await NotifyOrderPlacedAsync(uid, ma, ten_nguoi_nhan, tongTien, items, cancellationToken);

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
            PhuongXa = phuong_xa,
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

        await SaveRecentAddressAsync(uid, ten_nguoi_nhan, sdt_nguoi_nhan, tinh_thanh, quan_huyen, phuong_xa, dia_chi_giao_hang, cancellationToken);
        await NotifyOrderPlacedAsync(uid, ma, ten_nguoi_nhan, tongTien, items, cancellationToken);

        // Xóa giỏ + coupon
        CartHelper.SaveCart(HttpContext.Session, new List<CartItem>());
        CartHelper.ClearCoupon(HttpContext.Session);

        return Redirect("/don-hang/thanh-cong/" + ma);
    }

    // Lưu/ cập nhật địa chỉ gần nhất của khách để lần thanh toán sau có thể chọn lại.
    private async Task SaveRecentAddressAsync(
        long uid, string tenNguoiNhan, string sdt, string tinhThanh, string quanHuyen, string? phuongXa, string diaChiCuThe,
        CancellationToken cancellationToken)
    {
        var existing = await _db.DiaChis.FirstOrDefaultAsync(x =>
            x.TaiKhoanId == uid && x.DeletedAt == null &&
            x.DiaChiCuThe == diaChiCuThe && x.TinhThanh == tinhThanh && x.QuanHuyen == quanHuyen,
            cancellationToken);

        if (existing != null)
        {
            existing.TenNguoiNhan = tenNguoiNhan;
            existing.SoDienThoai = sdt;
            existing.PhuongXa = phuongXa;
            existing.NgayCapNhat = DateTime.Now;
        }
        else
        {
            var hasAny = await _db.DiaChis.AnyAsync(x => x.TaiKhoanId == uid && x.DeletedAt == null, cancellationToken);
            _db.DiaChis.Add(new DiaChi
            {
                TaiKhoanId = uid,
                TenNguoiNhan = tenNguoiNhan,
                SoDienThoai = sdt,
                TinhThanh = tinhThanh,
                QuanHuyen = quanHuyen,
                PhuongXa = phuongXa,
                DiaChiCuThe = diaChiCuThe,
                IsMacDinh = !hasAny,
                NgayTao = DateTime.Now,
                NgayCapNhat = DateTime.Now,
            });
        }
        await _db.SaveChangesAsync(cancellationToken);
    }

    // Báo đơn mới cho admin + báo đặt hàng thành công cho chính khách hàng (kèm ảnh sản phẩm đầu tiên).
    private async Task NotifyOrderPlacedAsync(
        long uid, string ma, string tenNguoiNhan, decimal tongTien, List<CartItem> items,
        CancellationToken cancellationToken)
    {
        var firstImage = items.Select(i => i.Anh).FirstOrDefault(a => !string.IsNullOrWhiteSpace(a));
        var itemSummary = items.Count == 1
            ? items[0].Ten
            : $"{items[0].Ten} và {items.Count - 1} sản phẩm khác";

        _db.ThongBaos.Add(new ThongBao
        {
            DoiTuong = "admin", Loai = "don_hang", TieuDe = "Đơn hàng mới " + ma,
            NoiDung = $"Khách {tenNguoiNhan} vừa đặt đơn {ma} trị giá {tongTien:#,##0}đ.",
            Link = "/admin/don-hang", DaDoc = false, CreatedAt = DateTime.Now,
        });

        _db.ThongBaos.Add(new ThongBao
        {
            TaiKhoanId = uid, DoiTuong = "customer", Loai = "don_hang",
            TieuDe = "Đặt hàng thành công " + ma,
            NoiDung = $"Bạn đã đặt {itemSummary}, tổng {tongTien:#,##0}đ. YUKI sẽ xử lý đơn sớm nhất.",
            HinhAnh = firstImage,
            Link = "/don-hang/" + ma, DaDoc = false, CreatedAt = DateTime.Now,
        });

        await _db.SaveChangesAsync(cancellationToken);
    }

    private static bool IsOrderUnavailable(Exception exception, CancellationToken cancellationToken) =>
        exception is HttpRequestException
        || exception is JsonException
        || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested);
}
