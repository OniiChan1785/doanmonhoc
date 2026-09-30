using Microsoft.AspNetCore.Mvc;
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

    [HttpGet("/lien-he")]
    public IActionResult Contact() => View();

    // Gửi liên hệ -> lưu vào bảng lien_hes
    [HttpPost("/lien-he")]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> Contact(string? ho_ten, string? email, string? chu_de, string? noi_dung)
    {
        if (string.IsNullOrWhiteSpace(ho_ten) || string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(noi_dung))
        {
            TempData["ContactError"] = "Vui lòng nhập đầy đủ họ tên, email và nội dung.";
            return Redirect("/lien-he");
        }

        var lienHe = new LienHe
        {
            HoTen = ho_ten,
            Email = email,
            ChuDe = string.IsNullOrWhiteSpace(chu_de) ? "khac" : chu_de,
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

        await _db.SaveChangesAsync();

        TempData["ContactSuccess"] = "Cảm ơn bạn! Yêu cầu đã được gửi, team YUKI sẽ phản hồi trong giờ làm việc.";
        return Redirect("/lien-he");
    }
}
