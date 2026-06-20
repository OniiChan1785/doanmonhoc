using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.Helpers;
using YukiGamingStore.Models;

namespace YukiGamingStore.Controllers;

[Authorize] // bắt buộc đăng nhập mới thanh toán
public class CheckoutController : Controller
{
    private readonly YukiDbContext _db;
    public CheckoutController(YukiDbContext db) => _db = db;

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
        long phi_ship, string phuong_thuc_thanh_toan)
    {
        var items = CartHelper.GetCart(HttpContext.Session);
        if (items.Count == 0) return Redirect("/gio-hang");

        var uid = long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        decimal tamTinh = items.Sum(i => i.ThanhTien);
        dynamic t = CartHelper.Totals(HttpContext.Session, items);
        decimal giamGia = (long)t.giam_gia;
        decimal tongTien = tamTinh + phi_ship - giamGia;

        var ma = "SKT" + DateTime.Now.ToString("yyMMddHHmmss");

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
            // trừ tồn kho + tăng lượt bán
            var sp = await _db.SanPhams.FindAsync(it.SanPhamId);
            if (sp != null)
            {
                sp.SoLuongTon = Math.Max(0, sp.SoLuongTon - it.SoLuong);
                sp.LuotBan += it.SoLuong;
            }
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
        await _db.SaveChangesAsync();

        // Xóa giỏ + coupon
        CartHelper.SaveCart(HttpContext.Session, new List<CartItem>());
        CartHelper.ClearCoupon(HttpContext.Session);

        return Redirect("/don-hang/thanh-cong/" + ma);
    }
}
