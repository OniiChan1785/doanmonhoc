using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.Integrations.Users;
using YukiGamingStore.Models;

namespace YukiGamingStore.Controllers;

public class AccountController : Controller
{
    private readonly YukiDbContext _db;
    private readonly IUserApiClient _userApi;
    private readonly ILogger<AccountController> _logger;

    public AccountController(
        YukiDbContext db,
        IUserApiClient userApi,
        ILogger<AccountController> logger)
    {
        _db = db;
        _userApi = userApi;
        _logger = logger;
    }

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
    public async Task<IActionResult> Login(
        string? email,
        string? password,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(email))
            return BadRequest(new { errors = new { email = new[] { "Vui lòng nhập email." } } });
        if (string.IsNullOrWhiteSpace(password))
            return BadRequest(new { errors = new { password = new[] { "Vui lòng nhập mật khẩu." } } });

        try
        {
            var result = await _userApi.LoginAsync(email, password, cancellationToken);
            Response.Headers["X-User-Source"] = "ApiGateway";
            if (!result.Success || result.User is null)
                return UserApiError(result);

            var apiUser = result.User.ToModel();
            await SignInAsync(apiUser);
            return Json(new { success = true, redirect = apiUser.Role == "admin" ? "/admin" : "/" });
        }
        catch (Exception exception) when (IsUserUnavailable(exception, cancellationToken))
        {
            _logger.LogWarning(exception,
                "User API through Gateway is unavailable. Account/Login is using the database fallback.");
            Response.Headers["X-User-Source"] = "DatabaseFallback";
        }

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
        string? password_confirmation, string? so_dien_thoai,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(ho_ten))
            return BadRequest(new { errors = new { ho_ten = new[] { "Vui lòng nhập họ và tên." } } });
        if (string.IsNullOrWhiteSpace(email))
            return BadRequest(new { errors = new { email = new[] { "Vui lòng nhập email." } } });
        if (string.IsNullOrEmpty(password) || password.Length < 8)
            return BadRequest(new { errors = new { password = new[] { "Mật khẩu tối thiểu 8 ký tự." } } });
        if (password != password_confirmation)
            return BadRequest(new { errors = new { password = new[] { "Xác nhận mật khẩu không khớp." } } });

        try
        {
            var result = await _userApi.RegisterAsync(
                ho_ten, email, password, so_dien_thoai, cancellationToken);
            Response.Headers["X-User-Source"] = "ApiGateway";
            if (!result.Success || result.User is null)
                return UserApiError(result);

            await SignInAsync(result.User.ToModel());
            return Json(new { success = true, redirect = "/" });
        }
        catch (Exception exception) when (IsUserUnavailable(exception, cancellationToken))
        {
            _logger.LogWarning(exception,
                "User API through Gateway is unavailable. Account/Register is using the database fallback.");
            Response.Headers["X-User-Source"] = "DatabaseFallback";
        }

        if (await _db.TaiKhoans.AnyAsync(t => t.Email == email, cancellationToken))
            return BadRequest(new { errors = new { email = new[] { "Email này đã được đăng ký." } } });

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

    private IActionResult UserApiError(UserApiResult result) => result.Field switch
    {
        "password" or "currentPassword" or "newPassword" =>
            BadRequest(new { errors = new { password = new[] { result.Message ?? "Mật khẩu không hợp lệ." } } }),
        "fullName" =>
            BadRequest(new { errors = new { ho_ten = new[] { result.Message ?? "Họ tên không hợp lệ." } } }),
        _ => BadRequest(new { errors = new { email = new[] { result.Message ?? "Thông tin tài khoản không hợp lệ." } } })
    };

    private static bool IsUserUnavailable(Exception exception, CancellationToken cancellationToken) =>
        exception is HttpRequestException
        || exception is JsonException
        || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested);
}
