using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.Models;

namespace YukiGamingStore.Controllers;

public class AccountController : Controller
{
    private readonly YukiDbContext _db;
    public AccountController(YukiDbContext db) => _db = db;

    // GET /dang-nhap
    [HttpGet("/dang-nhap")]
    public IActionResult Login()
    {
        if (User.Identity?.IsAuthenticated == true) return Redirect("/");
        return View();
    }

    // POST /dang-nhap  (AJAX -> JSON)
    [HttpPost("/dang-nhap")]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> Login(string? email, string? password)
    {
        if (string.IsNullOrWhiteSpace(email))
            return BadRequest(new { errors = new { email = new[] { "Vui lòng nhập email." } } });
        if (string.IsNullOrWhiteSpace(password))
            return BadRequest(new { errors = new { password = new[] { "Vui lòng nhập mật khẩu." } } });

        var tk = await _db.TaiKhoans.FirstOrDefaultAsync(t => t.Email == email && t.DeletedAt == null);
        if (tk == null)
            return BadRequest(new { errors = new { email = new[] { "Email không tồn tại trong hệ thống." } } });
        if (!tk.IsActive)
            return BadRequest(new { errors = new { email = new[] { "Tài khoản đã bị khóa. Vui lòng liên hệ hỗ trợ." } } });
        if (!BCrypt.Net.BCrypt.Verify(password, tk.MatKhau))
            return BadRequest(new { errors = new { password = new[] { "Mật khẩu không chính xác." } } });

        await SignInAsync(tk);
        tk.LanDangNhapCuoi = DateTime.Now;
        await _db.SaveChangesAsync();

        var target = tk.Role == "admin" ? "/admin" : "/";
        return Json(new { success = true, redirect = target });
    }

    // POST /dang-ky  (AJAX -> JSON)
    [HttpPost("/dang-ky")]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> Register(string? ho_ten, string? email, string? password,
        string? password_confirmation, string? so_dien_thoai)
    {
        if (string.IsNullOrWhiteSpace(ho_ten))
            return BadRequest(new { errors = new { ho_ten = new[] { "Vui lòng nhập họ và tên." } } });
        if (string.IsNullOrWhiteSpace(email))
            return BadRequest(new { errors = new { email = new[] { "Vui lòng nhập email." } } });
        if (await _db.TaiKhoans.AnyAsync(t => t.Email == email))
            return BadRequest(new { errors = new { email = new[] { "Email này đã được đăng ký." } } });
        if (string.IsNullOrEmpty(password) || password.Length < 8)
            return BadRequest(new { errors = new { password = new[] { "Mật khẩu tối thiểu 8 ký tự." } } });
        if (password != password_confirmation)
            return BadRequest(new { errors = new { password = new[] { "Xác nhận mật khẩu không khớp." } } });

        var tk = new TaiKhoan
        {
            HoTen = ho_ten,
            Email = email,
            MatKhau = BCrypt.Net.BCrypt.HashPassword(password),
            SoDienThoai = so_dien_thoai,
            Role = "customer",
            HangThanhVien = "bronze",
            DiemTichLuy = 0,
            IsActive = true,
            NgayTao = DateTime.Now,
        };
        _db.TaiKhoans.Add(tk);
        await _db.SaveChangesAsync();

        await SignInAsync(tk);
        return Json(new { success = true, redirect = "/" });
    }

    // POST /quen-mat-khau (rút gọn cho đồ án — báo đã gửi)
    [HttpPost("/quen-mat-khau")]
    [IgnoreAntiforgeryToken]
    public IActionResult Forgot(string? email)
    {
        return Json(new { success = true, message = "Nếu email tồn tại, link đặt lại đã được gửi tới hộp thư của bạn." });
    }

    // POST /dang-xuat
    [HttpPost("/dang-xuat")]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return Redirect("/dang-nhap");
    }

    private async Task SignInAsync(TaiKhoan tk)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, tk.Id.ToString()),
            new(ClaimTypes.Name, tk.HoTen),
            new(ClaimTypes.Email, tk.Email),
            new(ClaimTypes.Role, tk.Role),
        };
        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(identity),
            new AuthenticationProperties { IsPersistent = true });
    }
}
