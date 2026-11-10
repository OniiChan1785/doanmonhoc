using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using YukiGamingStore.Helpers;
using YukiGamingStore.Models;

namespace YukiGamingStore.Controllers;

// Các trang tĩnh: Giới thiệu, Liên hệ
public class TrangTinhController : Controller
{
    private readonly YukiDbContext _db;
    public TrangTinhController(YukiDbContext db) => _db = db;

    [HttpGet("/gioi-thieu")]
    public IActionResult About() => View();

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
