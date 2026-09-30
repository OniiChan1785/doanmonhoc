using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.Facebook;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.Helpers;
using YukiGamingStore.Integrations.Users;
using YukiGamingStore.Models;

namespace YukiGamingStore.Controllers;

public class AccountController : Controller
{
    private readonly YukiDbContext _db;
    private readonly IUserApiClient _userApi;
    private readonly IEmailSender _emailSender;
    private readonly ILogger<AccountController> _logger;

    public AccountController(
        YukiDbContext db,
        IUserApiClient userApi,
        IEmailSender emailSender,
        ILogger<AccountController> logger)
    {
        _db = db;
        _userApi = userApi;
        _emailSender = emailSender;
        _logger = logger;
    }

    // GET /dang-nhap
    [HttpGet("/dang-nhap")]
    public IActionResult Login()
    {
        if (User.Identity?.IsAuthenticated == true) return Redirect("/");
        ViewBag.RememberedEmail = Request.Cookies["remembered_email"];
        return View();
    }

    // POST /dang-nhap  (AJAX -> JSON)
    [HttpPost("/dang-nhap")]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> Login(
        string? email,
        string? password,
        bool ghi_nho,
        CancellationToken cancellationToken)
    {
        if (ghi_nho && !string.IsNullOrWhiteSpace(email))
        {
            Response.Cookies.Append("remembered_email", email, new CookieOptions
            {
                Expires = DateTimeOffset.Now.AddDays(30),
                HttpOnly = true,
                IsEssential = true,
                SameSite = SameSiteMode.Lax
            });
        }
        else
        {
            Response.Cookies.Delete("remembered_email");
        }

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

    // GET /dang-nhap/google — chuyển hướng sang màn hình đồng ý của Google
    [HttpGet("/dang-nhap/google")]
    public async Task<IActionResult> GoogleLogin(string? returnUrl)
    {
        if (!await IsSchemeRegisteredAsync(GoogleDefaults.AuthenticationScheme))
            return Redirect("/dang-nhap?social_error=" + Uri.EscapeDataString("Đăng nhập Google chưa được cấu hình."));
        return Challenge(new AuthenticationProperties { RedirectUri = returnUrl ?? "/" }, GoogleDefaults.AuthenticationScheme);
    }

    // GET /dang-nhap/facebook — chuyển hướng sang màn hình đồng ý của Facebook
    [HttpGet("/dang-nhap/facebook")]
    public async Task<IActionResult> FacebookLogin(string? returnUrl)
    {
        if (!await IsSchemeRegisteredAsync(FacebookDefaults.AuthenticationScheme))
            return Redirect("/dang-nhap?social_error=" + Uri.EscapeDataString("Đăng nhập Facebook chưa được cấu hình."));
        return Challenge(new AuthenticationProperties { RedirectUri = returnUrl ?? "/" }, FacebookDefaults.AuthenticationScheme);
    }

    private async Task<bool> IsSchemeRegisteredAsync(string scheme)
    {
        var provider = HttpContext.RequestServices.GetRequiredService<Microsoft.AspNetCore.Authentication.IAuthenticationSchemeProvider>();
        return await provider.GetSchemeAsync(scheme) != null;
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

    // POST /quen-mat-khau — gửi mã OTP 6 số qua email
    [HttpPost("/quen-mat-khau")]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> Forgot(string? email, CancellationToken cancellationToken)
    {
        const string genericMessage = "Nếu email đã đăng ký, mã OTP đã được gửi tới hộp thư của bạn.";
        if (string.IsNullOrWhiteSpace(email))
            return BadRequest(new { errors = new { email = new[] { "Vui lòng nhập email." } } });

        try
        {
            var result = await _userApi.ForgotPasswordAsync(email, cancellationToken);
            Response.Headers["X-User-Source"] = "ApiGateway";
            return Json(new { success = result.Success, message = result.Message ?? genericMessage });
        }
        catch (Exception exception) when (IsUserUnavailable(exception, cancellationToken))
        {
            _logger.LogWarning(exception,
                "User API through Gateway is unavailable. Account/Forgot is using the database fallback.");
            Response.Headers["X-User-Source"] = "DatabaseFallback";
        }

        // Fallback: tự tạo OTP + gửi email trực tiếp khi UserService/Gateway không sẵn sàng.
        var tk = await _db.TaiKhoans.FirstOrDefaultAsync(
            t => t.Email == email && t.DeletedAt == null && t.IsActive, cancellationToken);
        if (tk != null)
        {
            var otp = Random.Shared.Next(100000, 999999).ToString();
            var now = DateTime.Now;
            _db.PasswordResetTokens.Add(new PasswordResetToken
            {
                TaiKhoanId = tk.Id,
                Token = otp,
                ExpiresAt = now.AddMinutes(10),
                CreatedAt = now,
            });
            await _db.SaveChangesAsync(cancellationToken);

            try
            {
                await _emailSender.SendAsync(
                    tk.Email,
                    "Mã OTP đặt lại mật khẩu YukiGamingStore",
                    $"""
                    <p>Xin chào {tk.HoTen},</p>
                    <p>Mã OTP đặt lại mật khẩu của bạn là:</p>
                    <p style="font-size:28px;font-weight:bold;letter-spacing:4px;">{otp}</p>
                    <p>Mã có hiệu lực trong 10 phút. Nếu bạn không yêu cầu đổi mật khẩu, hãy bỏ qua email này.</p>
                    """,
                    cancellationToken);
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Could not send OTP email to {Email}.", tk.Email);
            }
        }

        return Json(new { success = true, message = genericMessage });
    }

    // POST /quen-mat-khau/xac-nhan — nhập OTP + mật khẩu mới (AJAX -> JSON)
    [HttpPost("/quen-mat-khau/xac-nhan")]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> VerifyOtpAndReset(
        string? email, string? otp, string? mat_khau, string? mat_khau_confirmation,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(email))
            return BadRequest(new { errors = new { email = new[] { "Vui lòng nhập email." } } });
        if (string.IsNullOrWhiteSpace(otp))
            return BadRequest(new { errors = new { otp = new[] { "Vui lòng nhập mã OTP." } } });
        if (string.IsNullOrEmpty(mat_khau) || mat_khau.Length < 8)
            return BadRequest(new { errors = new { password = new[] { "Mật khẩu tối thiểu 8 ký tự." } } });
        if (mat_khau != mat_khau_confirmation)
            return BadRequest(new { errors = new { password = new[] { "Xác nhận mật khẩu không khớp." } } });

        try
        {
            var result = await _userApi.ResetPasswordAsync(email, otp, mat_khau, cancellationToken);
            Response.Headers["X-User-Source"] = "ApiGateway";
            if (!result.Success)
                return BadRequest(new { errors = new { otp = new[] { result.Message ?? "Mã OTP không đúng hoặc đã hết hạn." } } });
            return Json(new { success = true, message = "Đặt lại mật khẩu thành công. Vui lòng đăng nhập lại." });
        }
        catch (Exception exception) when (IsUserUnavailable(exception, cancellationToken))
        {
            _logger.LogWarning(exception,
                "User API through Gateway is unavailable. Account/VerifyOtpAndReset is using the database fallback.");
            Response.Headers["X-User-Source"] = "DatabaseFallback";
        }

        var now = DateTime.Now;
        var tk = await _db.TaiKhoans.FirstOrDefaultAsync(
            t => t.Email == email && t.DeletedAt == null, cancellationToken);
        var resetToken = tk is null ? null : await _db.PasswordResetTokens.FirstOrDefaultAsync(
            t => t.TaiKhoanId == tk.Id && t.Token == otp && t.UsedAt == null && t.ExpiresAt > now,
            cancellationToken);
        if (tk is null || resetToken is null)
            return BadRequest(new { errors = new { otp = new[] { "Mã OTP không đúng hoặc đã hết hạn." } } });

        tk.MatKhau = BCrypt.Net.BCrypt.HashPassword(mat_khau);
        var pendingTokens = await _db.PasswordResetTokens
            .Where(t => t.TaiKhoanId == tk.Id && t.UsedAt == null)
            .ToListAsync(cancellationToken);
        foreach (var pending in pendingTokens)
            pending.UsedAt = now;
        await _db.SaveChangesAsync(cancellationToken);

        return Json(new { success = true, message = "Đặt lại mật khẩu thành công. Vui lòng đăng nhập lại." });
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
