using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using YukiGamingStore.Helpers;
using YukiGamingStore.Integrations.Storefront;
using YukiGamingStore.Models;

namespace YukiGamingStore.Controllers;

// Các trang tĩnh: Giới thiệu, Liên hệ
public class TrangTinhController : Controller
{
    private readonly YukiDbContext _db;
    private readonly IStorefrontApiClient _storefront;
    private readonly ILogger<TrangTinhController> _logger;

    public TrangTinhController(YukiDbContext db, IStorefrontApiClient storefront, ILogger<TrangTinhController> logger)
    {
        _db = db;
        _storefront = storefront;
        _logger = logger;
    }

    // Số liệu trang Giới thiệu lấy thật từ database (trước đây ghi cứng "8 năm, 50.000 khách hàng" không có cơ sở).
    [HttpGet("/gioi-thieu")]
    public async Task<IActionResult> About(CancellationToken cancellationToken)
    {
        // Số sản phẩm/danh mục/thương hiệu: CatalogService. Service không phản hồi thì hiện 0 thay vì báo lỗi cả trang.
        try
        {
            var stats = await _storefront.StatsAsync(cancellationToken);
            ViewBag.SoSanPham = stats.Products + stats.SecondHand;
            ViewBag.SoDanhMuc = stats.Categories;
            ViewBag.SoThuongHieu = stats.Brands;
        }
        catch (Exception exception) when (YukiGamingStore.Integrations.Admin.AdminApi.IsUnavailable(exception) && !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(exception, "CatalogService is unavailable; the About page shows 0 products.");
            ViewBag.SoSanPham = 0;
            ViewBag.SoDanhMuc = 0;
            ViewBag.SoThuongHieu = 0;
        }
        ViewBag.SoNhaPhanPhoi = await _db.NhaPhanPhois.CountAsync(x => x.DeletedAt == null && x.TrangThai == "active", cancellationToken);
        return View();
    }

    // Các trang chính sách (bảo mật dữ liệu, điều khoản, đổi trả, vận chuyển, xóa dữ liệu).
    [HttpGet("/chinh-sach-bao-mat")]
    public IActionResult BaoMat() => View();

    [HttpGet("/dieu-khoan-su-dung")]
    public IActionResult DieuKhoan() => View();

    [HttpGet("/chinh-sach-doi-tra")]
    public IActionResult DoiTra() => View();

    [HttpGet("/chinh-sach-van-chuyen")]
    public IActionResult VanChuyen() => View();

    [HttpGet("/xoa-du-lieu")]
    public IActionResult XoaDuLieu() => View();

    [HttpGet("/chinh-sach-bao-hanh")]
    public IActionResult BaoHanh() => View();

    [HttpGet("/lien-he")]
    public IActionResult Contact() => View();

    // Gửi liên hệ -> lưu vào bảng lien_hes
    [HttpPost("/lien-he")]
    [EnableRateLimiting("form")]
    public async Task<IActionResult> Contact(string? ho_ten, string? email, string? chu_de, string? noi_dung)
    {
        ho_ten = ho_ten?.Trim();
        email = email?.Trim();
        noi_dung = noi_dung?.Trim();
        if (string.IsNullOrWhiteSpace(ho_ten) || string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(noi_dung))
        {
            TempData["ContactError"] = "Vui lòng nhập đầy đủ họ tên, email và nội dung.";
            return Redirect("/lien-he");
        }
        // Cột trong DB không giới hạn độ dài nên phải chặn ở đây, tránh bị gửi cả trang văn bản rác.
        if (ho_ten.Length > 100 || email.Length > 200 || noi_dung.Length > 2000 || chu_de?.Length > 100
            || !System.Net.Mail.MailAddress.TryCreate(email, out _))
        {
            TempData["ContactError"] = "Email không hợp lệ hoặc nội dung quá dài (họ tên tối đa 100 ký tự, nội dung tối đa 2000 ký tự).";
            return Redirect("/lien-he");
        }

        var lienHe = new LienHe
        {
            HoTen = ho_ten,
            Email = email,
            ChuDe = string.IsNullOrWhiteSpace(chu_de) ? "khac" : chu_de.Trim(),
            NoiDung = noi_dung,
            DaXuLy = false,
            CreatedAt = DateTime.Now,
            UpdatedAt = DateTime.Now,
        };
        _db.LienHes.Add(lienHe);

        _db.ThongBaos.Add(new ThongBao
        {
            DoiTuong = "admin",
            Loai = "lien_he",
            TieuDe = "Liên hệ mới từ " + ho_ten,
            NoiDung = ViewHelpers.Limit(noi_dung, 120),
            Link = "/admin/lien-he",
            DaDoc = false,
            CreatedAt = DateTime.Now,
        });

        // Nếu khách đang đăng nhập, báo luôn cho họ là đã gửi thành công.
        if (User.Identity?.IsAuthenticated == true &&
            long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid))
        {
            _db.ThongBaos.Add(new ThongBao
            {
                TaiKhoanId = uid,
                DoiTuong = "customer",
                Loai = "lien_he",
                TieuDe = "Đã gửi liên hệ thành công",
                NoiDung = "Yêu cầu liên hệ của bạn đã được gửi, team YUKI sẽ phản hồi trong giờ làm việc.",
                Link = "/lien-he",
                DaDoc = false,
                CreatedAt = DateTime.Now,
            });
        }

        await _db.SaveChangesAsync();

        TempData["ContactSuccess"] = "Cảm ơn bạn! Yêu cầu đã được gửi, team YUKI sẽ phản hồi trong giờ làm việc.";
        return Redirect("/lien-he");
    }
}
