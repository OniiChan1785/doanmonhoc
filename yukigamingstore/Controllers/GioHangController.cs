using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.Helpers;
using YukiGamingStore.Models;

namespace YukiGamingStore.Controllers;

public class GioHangController : Controller
{
    private readonly YukiDbContext _db;
    public GioHangController(YukiDbContext db) => _db = db;

    // GET /gio-hang — trang giỏ hàng
    [HttpGet("/gio-hang")]
    public IActionResult Index()
    {
        var items = CartHelper.GetCart(HttpContext.Session);
        dynamic t = CartHelper.Totals(HttpContext.Session, items);
        ViewBag.TamTinh = (long)t.tam_tinh;
        ViewBag.PhiShip = (long)t.phi_ship;
        ViewBag.GiamGia = (long)t.giam_gia;
        ViewBag.TongTien = (long)t.tong_tien;
        return View("Cart", items);
    }

    // POST /gio-hang — thêm vào giỏ (JSON)
    [HttpPost("/gio-hang")]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> Add([FromBody] AddCartRequest req)
    {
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
    [IgnoreAntiforgeryToken]
    public IActionResult Update(int itemId, [FromBody] UpdateCartRequest req)
    {
        var items = CartHelper.GetCart(HttpContext.Session);
        var it = items.FirstOrDefault(i => i.Id == itemId);
        if (it == null) return Json(new { success = false, message = "Không tìm thấy sản phẩm trong giỏ." });
        it.SoLuong = req.SoLuong < 1 ? 1 : req.SoLuong;
        CartHelper.SaveCart(HttpContext.Session, items);
        return Json(new { success = true, data = new { tong = CartHelper.Totals(HttpContext.Session, items), cart_count = CartHelper.Count(HttpContext.Session) } });
    }

    // DELETE /gio-hang/{itemId} — xóa khỏi giỏ
    [HttpDelete("/gio-hang/{itemId:int}")]
    [IgnoreAntiforgeryToken]
    public IActionResult Remove(int itemId)
    {
        var items = CartHelper.GetCart(HttpContext.Session);
        items.RemoveAll(i => i.Id == itemId);
        CartHelper.SaveCart(HttpContext.Session, items);
        return Json(new { success = true, data = new { tong = CartHelper.Totals(HttpContext.Session, items), cart_count = CartHelper.Count(HttpContext.Session) } });
    }

    // POST /gio-hang/coupon — áp mã giảm giá
    [HttpPost("/gio-hang/coupon")]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> Coupon([FromBody] CouponRequest req)
    {
        var items = CartHelper.GetCart(HttpContext.Session);
        decimal tamTinh = items.Sum(i => i.ThanhTien);
        var code = (req.MaCode ?? "").Trim();

        var mg = await _db.MaGiamGias.FirstOrDefaultAsync(m => m.MaCode == code && m.TrangThai && m.DeletedAt == null);
        if (mg == null) return Json(new { success = false, message = "Mã giảm giá không hợp lệ." });
        var today = DateTime.Today;
        if (mg.NgayBatDau.HasValue && mg.NgayBatDau.Value.Date > today) return Json(new { success = false, message = "Mã chưa đến ngày sử dụng." });
        if (mg.NgayHetHan.HasValue && mg.NgayHetHan.Value.Date < today) return Json(new { success = false, message = "Mã đã hết hạn." });
        if (tamTinh < mg.GiaTriDonToiThieu) return Json(new { success = false, message = $"Đơn tối thiểu {mg.GiaTriDonToiThieu:#,##0}đ để dùng mã." });
        if (mg.SoLanSuDungToiDa.HasValue && mg.SoLanDaDung >= mg.SoLanSuDungToiDa.Value) return Json(new { success = false, message = "Mã đã hết lượt sử dụng." });

        decimal giam = mg.Loai == "phan_tram" ? tamTinh * mg.GiaTri / 100m : mg.GiaTri;
        if (giam > tamTinh) giam = tamTinh;
        CartHelper.SetCoupon(HttpContext.Session, code, giam);

        return Json(new { success = true, message = $"Áp dụng mã thành công! Giảm {giam:#,##0}đ.", data = CartHelper.Totals(HttpContext.Session, items) });
    }

    // GET /gio-hang/count
    [HttpGet("/gio-hang/count")]
    public IActionResult Count() => Json(new { count = CartHelper.Count(HttpContext.Session) });
}
