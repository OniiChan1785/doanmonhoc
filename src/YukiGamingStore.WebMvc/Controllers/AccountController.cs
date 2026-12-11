using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.Facebook;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.Helpers;
using YukiGamingStore.Integrations.Users;
using YukiGamingStore.Models;
using YukiGamingStore.Shared;

namespace YukiGamingStore.Controllers;

public class AccountController : Controller
{
    private readonly YukiDbContext _db;
    private readonly IUserApiClient _userApi;
    private readonly IEmailSender _emailSender;
    private readonly ILogger<AccountController> _logger;
    private readonly IWebHostEnvironment _environment;

    public AccountController(
        YukiDbContext db,
        IUserApiClient userApi,
        IEmailSender emailSender,
        IWebHostEnvironment environment,
        ILogger<AccountController> logger)
    {
        _db = db;
        _userApi = userApi;
        _emailSender = emailSender;
        _environment = environment;
        _logger = logger;
    }

    // GET /dang-nhap
    [HttpGet("/dang-nhap")]
    public async Task<IActionResult> Login(string? returnUrl)
    {
        // ReturnUrl: trang khách đang định vào khi bị yêu cầu đăng nhập (vd. /thanh-toan). Chỉ nhận đường dẫn
        // nội bộ, tránh open-redirect; form đăng nhập và nút Google/Facebook mang theo giá trị này.
        // Đã đăng nhập thì luôn về trang chủ (không theo ReturnUrl): AccessDeniedPath cũng là /dang-nhap,
        // nên khách thường vào /admin sẽ bị đưa tới /dang-nhap?ReturnUrl=/admin; theo ReturnUrl sẽ lặp vô hạn.
        if (User.Identity?.IsAuthenticated == true) return Redirect("/");
        ViewBag.ReturnUrl = Url.IsLocalUrl(returnUrl) ? returnUrl : null;
        ViewBag.RememberedEmail = Request.Cookies["remembered_email"];
        ViewBag.SocialError = SocialLogin.ErrorMessage(Request.Query["social_error"], Request.Query["provider"]);
        ViewBag.PopupDangNhap = await _db.PopupContents.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Ma == PopupContent.DangNhap);
        return View();
    }

    // POST /dang-nhap  (AJAX -> JSON)
    [HttpPost("/dang-nhap")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> Login(
        string? email,
        string? password,
        bool ghi_nho,
        string? returnUrl,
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

        // Database per Service: tài khoản nằm ở database riêng của UserService. Kiểm tra mật khẩu, đếm lần sai,
        // tạm khóa 15 phút sau 5 lần sai đều do UserService làm; WebMvc chỉ cấp cookie và gửi thông báo.
        UserApiResult result;
        try
        {
            result = await _userApi.LoginAsync(email, password, cancellationToken);
        }
        catch (Exception exception) when (UserApi.IsUnavailable(exception, cancellationToken))
        {
            _logger.LogWarning(exception, "UserService is unavailable. Login is not possible right now.");
            return UserServiceUnavailable();
        }
        Response.Headers["X-User-Source"] = "ApiGateway";

        if (result.Field == "locked" && result.LockedUntil is { } until)
        {
            if (result.LockedAccountId is { } lockedId)
                await NotifyLoginLockedAsync(lockedId, until, cancellationToken);
            return LoginLocked(until);
        }
        if (!result.Success || result.User is null)
        {
            // Sai email hay sai mật khẩu đều báo chung một câu, để kẻ xấu không dò được email nào có tài khoản.
            if (result.Field == "password")
                return BadRequest(new { errors = new { password = new[] { AccountRules.LoginFailedMessage } } });
            return UserApiError(result);
        }

        await AccountSession.SignInAsync(HttpContext, result.User.Id);
        return Json(new { success = true, redirect = LoginRedirect(result.User.Role, returnUrl) });
    }

    // Sau đăng nhập: về trang khách định vào (ReturnUrl nội bộ), không có thì admin về /admin, nhân viên về trang đơn hàng,
    // khách về trang chủ.
    private string LoginRedirect(string? role, string? returnUrl) =>
        Url.IsLocalUrl(returnUrl) ? returnUrl! : role switch { "admin" => "/admin", StaffAccess.Role => StaffAccess.Home, _ => "/" };


    private const int MaxFailedLogins = 5;

    // Lần sai thứ 5 vừa làm tài khoản bị tạm khóa (UserService báo): báo cho chủ tài khoản.
    private async Task NotifyLoginLockedAsync(long accountId, DateTime until, CancellationToken cancellationToken)
    {
        _db.ThongBaos.Add(new ThongBao
        {
            TaiKhoanId = accountId, DoiTuong = "customer", Loai = "he_thong",
            TieuDe = "Tài khoản tạm khóa đăng nhập",
            NoiDung = $"Có người nhập sai mật khẩu tài khoản của bạn {MaxFailedLogins} lần liên tiếp nên đăng nhập bị tạm khóa tới {until:HH:mm}. Nếu không phải bạn, hãy đổi mật khẩu ngay.",
            Link = "/nguoi-dung?tab=security", DaDoc = false, CreatedAt = DateTime.Now,
        });
        await _db.SaveChangesAsync(cancellationToken);
        _logger.LogWarning("Account {AccountId} locked until {Until} after {Count} failed logins.", accountId, until, MaxFailedLogins);
    }

    // Báo cho chủ tài khoản biết mật khẩu vừa được đặt lại (nếu không phải họ làm thì còn kịp liên hệ hỗ trợ).
    // Mật khẩu đã đổi xong ở UserService: ghi thông báo lỗi thì chỉ ghi log, không báo khách là thất bại.
    private async Task NotifyPasswordResetAsync(long taiKhoanId, CancellationToken cancellationToken)
    {
        try
        {
            _db.ThongBaos.Add(new ThongBao
            {
                TaiKhoanId = taiKhoanId, DoiTuong = "customer", Loai = "he_thong",
                TieuDe = "Mật khẩu đã được đặt lại",
                NoiDung = "Mật khẩu tài khoản của bạn vừa được đặt lại bằng mã OTP. Nếu không phải bạn, hãy liên hệ hỗ trợ ngay.",
                Link = "/nguoi-dung?tab=security", DaDoc = false, CreatedAt = DateTime.Now,
            });
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(exception, "Could not create the password-reset notification.");
        }
    }

    // UserService (qua ApiGateway) không phản hồi: không còn đường đọc thẳng database tài khoản nên báo khách thử lại.
    private IActionResult UserServiceUnavailable()
    {
        Response.Headers["X-User-Source"] = "Unavailable";
        return StatusCode(StatusCodes.Status503ServiceUnavailable,
            new { errors = new { email = new[] { UserApi.UnavailableMessage } } });
    }

    private IActionResult LoginLocked(DateTime until)
    {
        var minutes = Math.Max(1, (int)Math.Ceiling((until - DateTime.Now).TotalMinutes));
        Response.Headers.RetryAfter = (minutes * 60).ToString();
        return StatusCode(StatusCodes.Status429TooManyRequests, new
        {
            errors = new { password = new[] { $"Bạn đã nhập sai mật khẩu quá {MaxFailedLogins} lần. Vui lòng thử lại sau {minutes} phút hoặc dùng \"Quên mật khẩu\"." } }
        });
    }

    // GET /dang-nhap/google — chuyển hướng sang màn hình đồng ý của Google
    [HttpGet("/dang-nhap/google")]
    public Task<IActionResult> GoogleLogin(string? returnUrl) =>
        ExternalLoginAsync(GoogleDefaults.AuthenticationScheme, "google", returnUrl);

    // GET /dang-nhap/facebook — chuyển hướng sang màn hình đồng ý của Facebook
    [HttpGet("/dang-nhap/facebook")]
    public Task<IActionResult> FacebookLogin(string? returnUrl) =>
        ExternalLoginAsync(FacebookDefaults.AuthenticationScheme, "facebook", returnUrl);

    private async Task<IActionResult> ExternalLoginAsync(string scheme, string provider, string? returnUrl)
    {
        // Chỉ quay về đường dẫn nội bộ sau khi đăng nhập, tránh open-redirect sang trang lừa đảo.
        var target = Url.IsLocalUrl(returnUrl) ? returnUrl : "/";
        if (!await IsSchemeRegisteredAsync(scheme))
            return Redirect($"/dang-nhap?social_error=not_configured&provider={provider}"
                + (target != "/" ? "&ReturnUrl=" + Uri.EscapeDataString(target!) : ""));
        return Challenge(new AuthenticationProperties { RedirectUri = target }, scheme);
    }

    private async Task<bool> IsSchemeRegisteredAsync(string scheme)
    {
        var provider = HttpContext.RequestServices.GetRequiredService<Microsoft.AspNetCore.Authentication.IAuthenticationSchemeProvider>();
        return await provider.GetSchemeAsync(scheme) != null;
    }

    // POST /dang-ky  (AJAX -> JSON)
    [HttpPost("/dang-ky")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> Register(string? ho_ten, string? email, string? password,
        string? password_confirmation, string? so_dien_thoai,
        CancellationToken cancellationToken)
    {
        ho_ten = ho_ten?.Trim();
        if (AccountRules.ValidateFullName(ho_ten) is { } nameError)
            return BadRequest(new { errors = new { ho_ten = new[] { nameError } } });
        if (!AccountRules.TryNormalizePhone(so_dien_thoai, out so_dien_thoai))
            return BadRequest(new { errors = new { so_dien_thoai = new[] { AccountRules.InvalidPhoneMessage } } });
        if (AccountRules.ValidateEmail(email) is { } emailError)
            return BadRequest(new { errors = new { email = new[] { emailError } } });
        email = email!.Trim();
        if (PasswordPolicy.Validate(password) is { } passwordError)
            return BadRequest(new { errors = new { password = new[] { passwordError } } });
        if (password != password_confirmation)
            return BadRequest(new { errors = new { password = new[] { "Xác nhận mật khẩu không khớp." } } });

        // Bước 1: chưa tạo tài khoản, chỉ gửi mã OTP tới email để chắc email là của người đăng ký.
        try
        {
            if (await _userApi.EmailExistsAsync(email, cancellationToken))
                return BadRequest(new { errors = new { email = new[] { "Email này đã được đăng ký." } } });
        }
        catch (Exception exception) when (UserApi.IsUnavailable(exception, cancellationToken))
        {
            _logger.LogWarning(exception, "UserService is unavailable. Registration is not possible right now.");
            return UserServiceUnavailable();
        }

        var pending = new PendingRegistration(ho_ten!, email, RegistrationProtector.Protect(password!), so_dien_thoai,
            "", DateTime.MinValue, DateTime.MinValue, 0);
        return await SendRegistrationOtpAsync(pending, cancellationToken);
    }

    // POST /dang-ky/gui-lai — gửi lại mã xác minh (cách lần trước ít nhất 60 giây)
    [HttpPost("/dang-ky/gui-lai")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> ResendRegisterOtp(CancellationToken cancellationToken)
    {
        if (ReadPendingRegistration() is not { } pending)
            return BadRequest(new { errors = new { otp = new[] { "Phiên đăng ký đã hết hạn. Vui lòng điền lại form đăng ký." } } });
        var wait = RegistrationOtp.ResendSeconds - (int)(DateTime.Now - pending.SentAt).TotalSeconds;
        if (wait > 0)
            return BadRequest(new { errors = new { otp = new[] { $"Vui lòng đợi {wait} giây rồi gửi lại." } } });
        return await SendRegistrationOtpAsync(pending, cancellationToken);
    }

    // POST /dang-ky/xac-nhan — nhập đúng mã thì mới tạo tài khoản (email đã xác minh) và đăng nhập
    [HttpPost("/dang-ky/xac-nhan")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> VerifyRegister(string? otp, CancellationToken cancellationToken)
    {
        if (ReadPendingRegistration() is not { } pending)
            return BadRequest(new { errors = new { otp = new[] { "Phiên đăng ký đã hết hạn. Vui lòng điền lại form đăng ký." } } });
        var check = RegistrationOtp.Check(pending, otp, DateTime.Now);
        if (check != RegistrationOtpResult.Ok)
        {
            if (check == RegistrationOtpResult.Wrong) pending = pending with { Attempts = pending.Attempts + 1 };
            SavePendingRegistration(pending);
            return BadRequest(new { errors = new { otp = new[] { RegistrationOtp.Message(check, RegistrationOtp.MaxAttempts - pending.Attempts) } } });
        }

        string password;
        try { password = RegistrationProtector.Unprotect(pending.ProtectedPassword); }
        catch (CryptographicException)
        {
            HttpContext.Session.Remove(RegistrationOtp.SessionKey);
            return BadRequest(new { errors = new { otp = new[] { "Phiên đăng ký đã hết hạn. Vui lòng điền lại form đăng ký." } } });
        }
        HttpContext.Session.Remove(RegistrationOtp.SessionKey);
        var (ho_ten, email, so_dien_thoai) = (pending.HoTen, pending.Email, pending.Phone);

        // Khách đã nhập đúng mã OTP gửi tới email: tạo tài khoản ở UserService với email đã xác minh.
        UserApiResult result;
        try
        {
            result = await _userApi.RegisterAsync(ho_ten, email, password, so_dien_thoai, emailVerified: true, cancellationToken);
        }
        catch (Exception exception) when (UserApi.IsUnavailable(exception, cancellationToken))
        {
            _logger.LogWarning(exception, "UserService is unavailable. Registration is not possible right now.");
            SavePendingRegistration(pending); // giữ phiên đăng ký để khách bấm xác nhận lại khi UserService chạy lại
            return UserServiceUnavailable();
        }
        Response.Headers["X-User-Source"] = "ApiGateway";
        if (!result.Success || result.User is null)
            return UserApiError(result);

        await AccountSession.SignInAsync(HttpContext, result.User.Id);
        return Json(new { success = true, redirect = "/" });
    }

    private IDataProtector RegistrationProtector =>
        HttpContext.RequestServices.GetRequiredService<IDataProtectionProvider>().CreateProtector("YukiGamingStore.PendingRegistration");

    private PendingRegistration? ReadPendingRegistration()
    {
        var json = HttpContext.Session.GetString(RegistrationOtp.SessionKey);
        if (string.IsNullOrEmpty(json)) return null;
        try { return JsonSerializer.Deserialize<PendingRegistration>(json); }
        catch (JsonException) { return null; }
    }

    private void SavePendingRegistration(PendingRegistration pending) =>
        HttpContext.Session.SetString(RegistrationOtp.SessionKey, JsonSerializer.Serialize(pending));

    private async Task<IActionResult> SendRegistrationOtpAsync(PendingRegistration pending, CancellationToken cancellationToken)
    {
        var code = RegistrationOtp.NewCode();
        var now = DateTime.Now;
        pending = pending with
        {
            OtpHash = RegistrationOtp.Hash(code, pending.Email),
            ExpiresAt = now.AddMinutes(RegistrationOtp.ValidMinutes),
            SentAt = now,
            Attempts = 0,
        };

        EmailSendResult sent;
        try
        {
            sent = await _emailSender.SendAsync(pending.Email, "Mã xác minh đăng ký YukiGamingStore",
                EmailTemplates.RegisterOtp(pending.HoTen, code), cancellationToken);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Could not send registration OTP to {Email}.", EmailTemplates.MaskEmail(pending.Email));
            return StatusCode(503, new { errors = new { email = new[] { "Không gửi được email xác minh. Vui lòng kiểm tra lại email hoặc thử lại sau." } } });
        }

        SavePendingRegistration(pending);
        var masked = EmailTemplates.MaskEmail(pending.Email);
        if (sent == EmailSendResult.SavedToDevMailbox)
            return Json(new
            {
                success = true, verify = true,
                message = $"Chưa gửi được email thật nên mã xác minh cho {masked} được lưu vào Hộp thư thử nghiệm (chỉ có khi chạy ở chế độ phát triển).",
                devMailbox = "/dev/mailbox",
            });
        return Json(new { success = true, verify = true, message = $"Đã gửi mã 6 số tới {masked}. Mã có hiệu lực {RegistrationOtp.ValidMinutes} phút (nhớ xem cả thư mục Spam)." });
    }

    // POST /quen-mat-khau — gửi mã OTP 6 số qua email
    [HttpPost("/quen-mat-khau")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> Forgot(string? email, CancellationToken cancellationToken)
    {
        email = email?.Trim();
        if (string.IsNullOrWhiteSpace(email))
            return BadRequest(new { errors = new { email = new[] { "Vui lòng nhập email." } } });

        try
        {
            var result = await _userApi.ForgotPasswordAsync(email, cancellationToken);
            Response.Headers["X-User-Source"] = "ApiGateway";
            if (!result.Success) return UserApiError(result);
            return Json(new { success = true, message = result.Message });
        }
        catch (Exception exception) when (UserApi.IsUnavailable(exception, cancellationToken))
        {
            _logger.LogWarning(exception, "UserService is unavailable. Forgot-password is not possible right now.");
            return UserServiceUnavailable();
        }
    }

    // POST /quen-mat-khau/xac-nhan — nhập OTP + mật khẩu mới (AJAX -> JSON)
    [HttpPost("/quen-mat-khau/xac-nhan")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> VerifyOtpAndReset(
        string? email, string? otp, string? mat_khau, string? mat_khau_confirmation,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(email))
            return BadRequest(new { errors = new { email = new[] { "Vui lòng nhập email." } } });
        if (string.IsNullOrWhiteSpace(otp))
            return BadRequest(new { errors = new { otp = new[] { "Vui lòng nhập mã OTP." } } });
        if (PasswordPolicy.Validate(mat_khau) is { } passwordError)
            return BadRequest(new { errors = new { password = new[] { passwordError } } });
        if (mat_khau != mat_khau_confirmation)
            return BadRequest(new { errors = new { password = new[] { "Xác nhận mật khẩu không khớp." } } });

        try
        {
            var result = await _userApi.ResetPasswordAsync(email, otp, mat_khau, cancellationToken);
            Response.Headers["X-User-Source"] = "ApiGateway";
            if (!result.Success)
                return BadRequest(new { errors = new { otp = new[] { result.Message ?? "Mã OTP không đúng hoặc đã hết hạn." } } });
            // UserService đã đổi mật khẩu và mở khóa đăng nhập; ở đây chỉ gửi thông báo.
            if (result.User != null)
                await NotifyPasswordResetAsync(result.User.Id, cancellationToken);
            return Json(new { success = true, message = "Đặt lại mật khẩu thành công. Vui lòng đăng nhập lại." });
        }
        catch (Exception exception) when (UserApi.IsUnavailable(exception, cancellationToken))
        {
            _logger.LogWarning(exception, "UserService is unavailable. Password reset is not possible right now.");
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { errors = new { otp = new[] { UserApi.UnavailableMessage } } });
        }
    }

    // POST /dang-xuat
    [HttpPost("/dang-xuat")]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        // Giỏ hàng, mã giảm giá, mã đơn đang thanh toán nằm trong Session: xóa luôn để máy dùng chung
        // không để người sau thấy (hay đặt hàng bằng) giỏ của người trước.
        HttpContext.Session.Clear();
        Response.Cookies.Delete(".AspNetCore.Session");
        return Redirect("/dang-nhap");
    }

    private IActionResult UserApiError(UserApiResult result) => result.Field switch
    {
        "password" or "currentPassword" or "newPassword" =>
            BadRequest(new { errors = new { password = new[] { result.Message ?? "Mật khẩu không hợp lệ." } } }),
        "fullName" =>
            BadRequest(new { errors = new { ho_ten = new[] { result.Message ?? "Họ tên không hợp lệ." } } }),
        _ => BadRequest(new { errors = new { email = new[] { result.Message ?? "Thông tin tài khoản không hợp lệ." } } })
    };
}
