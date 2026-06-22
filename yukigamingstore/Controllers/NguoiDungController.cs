using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.Models;

namespace YukiGamingStore.Controllers;

[Authorize]
public class NguoiDungController : Controller
{
    private readonly YukiDbContext _db;
    public NguoiDungController(YukiDbContext db) => _db = db;

    [HttpGet("/nguoi-dung")]
    public async Task<IActionResult> Index(string tab = "overview")
    {
        var uid = CurrentUserId();
        var user = await _db.TaiKhoans.FirstOrDefaultAsync(x => x.Id == uid && x.DeletedAt == null);
        if (user == null) return Redirect("/dang-nhap");

        ViewBag.ActiveTab = string.IsNullOrWhiteSpace(tab) ? "overview" : tab;
        ViewBag.Addresses = await _db.DiaChis
            .Where(x => x.TaiKhoanId == uid && x.DeletedAt == null)
            .OrderByDescending(x => x.IsMacDinh)
            .ThenByDescending(x => x.Id)
            .ToListAsync();
        ViewBag.Wishlist = await _db.Wishlists
            .Include(x => x.SanPham)
            .ThenInclude(x => x!.HinhAnhs)
            .Where(x => x.TaiKhoanId == uid)
            .OrderByDescending(x => x.NgayTao)
            .ToListAsync();
        ViewBag.Orders = await _db.DonHangs
            .Include(x => x.ChiTiets)
            .Where(x => x.TaiKhoanId == uid && x.DeletedAt == null)
            .OrderByDescending(x => x.CreatedAt)
            .Take(10)
            .ToListAsync();
        ViewBag.Reviews = await _db.DanhGiaSanPhams
            .Include(x => x.SanPham)
            .Where(x => x.TaiKhoanId == uid)
            .OrderByDescending(x => x.NgayTao)
            .Take(10)
            .ToListAsync();

        return View(user);
    }

    [HttpPost("/nguoi-dung/ho-so")]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> Update(string hoTen, string email, string? soDienThoai, DateTime? ngaySinh, string? gioiTinh)
    {
        var uid = CurrentUserId();
        var user = await _db.TaiKhoans.FirstOrDefaultAsync(x => x.Id == uid && x.DeletedAt == null);
        if (user == null) return Redirect("/dang-nhap");

        if (string.IsNullOrWhiteSpace(hoTen) || string.IsNullOrWhiteSpace(email))
        {
            TempData["Error"] = "Vui lòng nhập đầy đủ họ tên và email.";
            return Redirect("/nguoi-dung?tab=profile");
        }

        var emailUsed = await _db.TaiKhoans.AnyAsync(x => x.Id != uid && x.Email == email && x.DeletedAt == null);
        if (emailUsed)
        {
            TempData["Error"] = "Email này đã được tài khoản khác sử dụng.";
            return Redirect("/nguoi-dung?tab=profile");
        }

        user.HoTen = hoTen.Trim();
        user.Email = email.Trim();
        user.SoDienThoai = soDienThoai;
        user.NgaySinh = ngaySinh;
        user.GioiTinh = gioiTinh;
        await _db.SaveChangesAsync();

        TempData["Success"] = "Đã cập nhật hồ sơ.";
        return Redirect("/nguoi-dung?tab=profile");
    }

    [HttpPost("/nguoi-dung/mat-khau")]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> UpdatePassword(string currentPassword, string password, string confirmPassword)
    {
        var uid = CurrentUserId();
        var user = await _db.TaiKhoans.FirstOrDefaultAsync(x => x.Id == uid && x.DeletedAt == null);
        if (user == null) return Redirect("/dang-nhap");

        if (string.IsNullOrWhiteSpace(password) || password.Length < 8 || password != confirmPassword)
        {
            TempData["Error"] = "Mật khẩu mới tối thiểu 8 ký tự và xác nhận phải khớp.";
            return Redirect("/nguoi-dung?tab=security");
        }
        if (!BCrypt.Net.BCrypt.Verify(currentPassword, user.MatKhau))
        {
            TempData["Error"] = "Mật khẩu hiện tại không chính xác.";
            return Redirect("/nguoi-dung?tab=security");
        }

        user.MatKhau = BCrypt.Net.BCrypt.HashPassword(password);
        await _db.SaveChangesAsync();
        TempData["Success"] = "Đã đổi mật khẩu.";
        return Redirect("/nguoi-dung?tab=security");
    }

    private long CurrentUserId() =>
        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;
}
