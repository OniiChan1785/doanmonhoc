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
    private const int MaxOtpAttempts = 5;
    private const int OtpResendSeconds = 60;

    private readonly YukiDbContext _db;
    private readonly IUserApiClient _userApi;
    private readonly IEmailSender _emailSender;
    private readonly ILogger<AccountController> _logger;
    private readonly IWebHostEnvironment _environment;

    // Email không có tài khoản và tài khoản chưa yêu cầu mã nhận cùng một câu (giống UserService).
    private const string OtpExpiredMessage = "Mã OTP đã hết hạn hoặc chưa được yêu cầu. Hãy bấm gửi lại mã.";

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

        // Tài khoản đang bị tạm khóa vì nhập sai nhiều lần thì không kiểm tra mật khẩu nữa.
        var account = await _db.TaiKhoans.AsNoTracking()
            .FirstOrDefaultAsync(t => t.Email == email.Trim() && t.DeletedAt == null, cancellationToken);
        if (account?.KhoaDangNhapDen > DateTime.Now)
            return LoginLocked(account.KhoaDangNhapDen.Value);

        try
        {
            var result = await _userApi.LoginAsync(email, password, cancellationToken);
            Response.Headers["X-User-Source"] = "ApiGateway";
            if (!result.Success || result.User is null)
            {
                // Sai email hay sai mật khẩu đều báo chung một câu, để kẻ xấu không dò được email nào có tài khoản.
                if (account == null || result.Field == "password")
                    return await LoginFailedAsync(account, cancellationToken);
                return UserApiError(result);
            }

            await LoginSucceededAsync(result.User.Id, cancellationToken);
            return Json(new { success = true, redirect = LoginRedirect(result.User.Role, returnUrl) });
        }
        catch (Exception exception) when (IsUserUnavailable(exception, cancellationToken))
        {
            _logger.LogWarning(exception,
                "User API through Gateway is unavailable. Account/Login is using the database fallback.");
            Response.Headers["X-User-Source"] = "DatabaseFallback";
        }

        if (account == null)
            return await LoginFailedAsync(null, cancellationToken);
        // Cùng thứ tự với UserService.LoginAsync: kiểm tra mật khẩu trước, chỉ người biết đúng mật khẩu
        // mới thấy thông báo "tài khoản bị khóa".
        if (!BCrypt.Net.BCrypt.Verify(password, account.MatKhau))
            return await LoginFailedAsync(account, cancellationToken);
        if (!account.IsActive)
            return BadRequest(new { errors = new { email = new[] { "Tài khoản đã bị khóa. Vui lòng liên hệ hỗ trợ." } } });

        await _db.TaiKhoans.Where(t => t.Id == account.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.LanDangNhapCuoi, DateTime.Now), cancellationToken);
        await LoginSucceededAsync(account.Id, cancellationToken);

        return Json(new { success = true, redirect = LoginRedirect(account.Role, returnUrl) });
    }

    // Sau đăng nhập: về trang khách định vào (ReturnUrl nội bộ), không có thì admin về /admin, nhân viên về trang đơn hàng,
    // khách về trang chủ.
    private string LoginRedirect(string? role, string? returnUrl) =>
        Url.IsLocalUrl(returnUrl) ? returnUrl! : role switch { "admin" => "/admin", StaffAccess.Role => StaffAccess.Home, _ => "/" };

    private const int MaxFailedLogins = 5;
    private static readonly TimeSpan LoginLockDuration = TimeSpan.FromMinutes(15);

    private async Task LoginSucceededAsync(long accountId, CancellationToken cancellationToken)
    {
        await _db.TaiKhoans.Where(t => t.Id == accountId && (t.SoLanDangNhapSai > 0 || t.KhoaDangNhapDen != null))
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.SoLanDangNhapSai, 0)
                .SetProperty(t => t.KhoaDangNhapDen, (DateTime?)null), cancellationToken);
        await AccountSession.SignInAsync(HttpContext, _db, accountId);
    }

    // Đếm lần sai; đủ 5 lần liên tiếp thì khóa đăng nhập 15 phút và báo cho chủ tài khoản.
    private async Task<IActionResult> LoginFailedAsync(TaiKhoan? account, CancellationToken cancellationToken)
    {
        var wrong = BadRequest(new { errors = new { password = new[] { AccountRules.LoginFailedMessage } } });
        if (account == null) return wrong;

        if (account.SoLanDangNhapSai + 1 < MaxFailedLogins)
        {
            await _db.TaiKhoans.Where(t => t.Id == account.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.SoLanDangNhapSai, t => t.SoLanDangNhapSai + 1), cancellationToken);
            return wrong;
        }

        var until = DateTime.Now.Add(LoginLockDuration);
        await _db.TaiKhoans.Where(t => t.Id == account.Id)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.SoLanDangNhapSai, 0)
                .SetProperty(t => t.KhoaDangNhapDen, until), cancellationToken);
        _db.ThongBaos.Add(new ThongBao
        {
            TaiKhoanId = account.Id, DoiTuong = "customer", Loai = "he_thong",
            TieuDe = "Tài khoản tạm khóa đăng nhập",
            NoiDung = $"Có người nhập sai mật khẩu tài khoản của bạn {MaxFailedLogins} lần liên tiếp nên đăng nhập bị tạm khóa tới {until:HH:mm}. Nếu không phải bạn, hãy đổi mật khẩu ngay.",
            Link = "/nguoi-dung?tab=security", DaDoc = false, CreatedAt = DateTime.Now,
        });
        await _db.SaveChangesAsync(cancellationToken);
        _logger.LogWarning("Account {AccountId} locked until {Until} after {Count} failed logins.",
            account.Id, until, MaxFailedLogins);
        return LoginLocked(until);
    }

    // Đặt lại mật khẩu bằng OTP thành công thì mở khóa đăng nhập luôn (đã chứng minh là chủ email).
    private Task ClearLoginLockAsync(string email, CancellationToken cancellationToken) =>
        _db.TaiKhoans.Where(t => t.Email == email.Trim() && (t.SoLanDangNhapSai > 0 || t.KhoaDangNhapDen != null))
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.SoLanDangNhapSai, 0)
                .SetProperty(t => t.KhoaDangNhapDen, (DateTime?)null), cancellationToken);

    // Báo cho chủ tài khoản biết mật khẩu vừa được đặt lại (nếu không phải họ làm thì còn kịp liên hệ hỗ trợ).
    // Dùng chung cho cả nhánh qua UserService lẫn nhánh dự phòng đọc thẳng database.
    private void AddPasswordResetNotice(long taiKhoanId, DateTime now) =>
        _db.ThongBaos.Add(new ThongBao
        {
            TaiKhoanId = taiKhoanId, DoiTuong = "customer", Loai = "he_thong",
            TieuDe = "Mật khẩu đã được đặt lại",
            NoiDung = "Mật khẩu tài khoản của bạn vừa được đặt lại bằng mã OTP. Nếu không phải bạn, hãy liên hệ hỗ trợ ngay.",
            Link = "/nguoi-dung?tab=security", DaDoc = false, CreatedAt = now,
        });

    // Nhánh qua UserService: mật khẩu đã đổi xong ở UserService, ở đây chỉ ghi thêm thông báo.
    // Ghi thông báo lỗi thì chỉ ghi log, không báo khách là đặt lại mật khẩu thất bại (thực tế đã thành công).
    private async Task NotifyPasswordResetAsync(string email, CancellationToken cancellationToken)
    {
        try
        {
            var normalized = email.Trim();
            var taiKhoanId = await _db.TaiKhoans
                .Where(t => t.Email == normalized && t.DeletedAt == null)
                .Select(t => (long?)t.Id)
                .FirstOrDefaultAsync(cancellationToken);
            if (taiKhoanId is null) return;
            AddPasswordResetNotice(taiKhoanId.Value, DateTime.Now);
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(exception, "Could not create the password-reset notification.");
        }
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
        if (await _db.TaiKhoans.AnyAsync(t => t.Email == email, cancellationToken))
            return BadRequest(new { errors = new { email = new[] { "Email này đã được đăng ký." } } });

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

        try
        {
            var result = await _userApi.RegisterAsync(
                ho_ten, email, password, so_dien_thoai, cancellationToken);
            Response.Headers["X-User-Source"] = "ApiGateway";
            if (!result.Success || result.User is null)
                return UserApiError(result);

            await MarkEmailVerifiedAsync(result.User.Id, cancellationToken);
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
            HoTen = ho_ten!,
            Email = email,
            MatKhau = BCrypt.Net.BCrypt.HashPassword(password),
            SoDienThoai = so_dien_thoai,
            Role = "customer",
            HangThanhVien = "bronze",
            DiemTichLuy = 0,
            IsActive = true,
            EmailVerifiedAt = DateTime.Now,
            NgayTao = DateTime.Now,
        };
        _db.TaiKhoans.Add(tk);
        await _db.SaveChangesAsync();

        await SignInAsync(tk);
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

    // Đánh dấu email đã xác minh cho tài khoản vừa tạo qua UserService (khách đã nhập đúng mã OTP).
    private Task<int> MarkEmailVerifiedAsync(long accountId, CancellationToken cancellationToken)
    {
        var now = DateTime.Now;
        return _db.TaiKhoans.Where(t => t.Id == accountId && t.EmailVerifiedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.EmailVerifiedAt, now), cancellationToken);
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
        catch (Exception exception) when (IsUserUnavailable(exception, cancellationToken))
        {
            _logger.LogWarning(exception,
                "User API through Gateway is unavailable. Account/Forgot is using the database fallback.");
            Response.Headers["X-User-Source"] = "DatabaseFallback";
        }

        // Fallback: tự tạo OTP + gửi email trực tiếp khi UserService/Gateway không sẵn sàng.
        // Cùng luật với UserService.ForgotPasswordAsync: email chưa đăng ký, tài khoản bị khóa hay vừa gửi mã
        // đều trả cùng một câu như khi gửi thành công, để không lộ email nào có tài khoản.
        var generic = Json(new { success = true, message = AccountRules.ForgotPasswordGenericMessage });

        var tk = await _db.TaiKhoans.FirstOrDefaultAsync(t => t.Email == email && t.DeletedAt == null, cancellationToken);
        if (tk == null || !tk.IsActive)
            return generic;

        var now = DateTime.Now;
        var last = await _db.PasswordResetTokens
            .Where(t => t.TaiKhoanId == tk.Id)
            .OrderByDescending(t => t.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (last != null && (now - last.CreatedAt).TotalSeconds < OtpResendSeconds)
            return generic;

        var otp = RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
        var token = new PasswordResetToken
        {
            TaiKhoanId = tk.Id,
            Token = otp,
            ExpiresAt = now.AddMinutes(10),
            CreatedAt = now,
        };
        _db.PasswordResetTokens.Add(token);
        await _db.SaveChangesAsync(cancellationToken);

        EmailSendResult sent;
        try
        {
            sent = await _emailSender.SendAsync(
                tk.Email, "Mã OTP đặt lại mật khẩu YukiGamingStore", EmailTemplates.Otp(tk.HoTen, otp), cancellationToken);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Could not send OTP email to {Email}.", tk.Email);
            _db.PasswordResetTokens.Remove(token);
            await _db.SaveChangesAsync(CancellationToken.None); // vẫn xóa mã khi khách đóng trang giữa chừng

            // Như UserService: chỉ báo lỗi rõ khi chạy Development; môi trường khác trả câu chung để
            // không lộ email nào có tài khoản (lỗi đã ghi log mức Error ở trên).
            if (!_environment.IsDevelopment())
                return generic;
            return StatusCode(503, new
            {
                errors = new { email = new[] { "Không gửi được email OTP: máy chủ email chưa được cấu hình đúng hoặc từ chối đăng nhập (thông báo này chỉ hiện khi chạy Development)." } }
            });
        }

        if (sent == EmailSendResult.SavedToDevMailbox)
        {
            return Json(new
            {
                success = true,
                message = "Chưa gửi được email thật (cấu hình SMTP còn thiếu hoặc bị từ chối đăng nhập), nên mã OTP được lưu vào Hộp thư thử nghiệm của website (chỉ có khi chạy ở chế độ phát triển).",
                devMailbox = "/dev/mailbox"
            });
        }

        return generic;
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
            await ClearLoginLockAsync(email, cancellationToken);
            await NotifyPasswordResetAsync(email, cancellationToken);
            return Json(new { success = true, message = "Đặt lại mật khẩu thành công. Vui lòng đăng nhập lại." });
        }
        catch (Exception exception) when (IsUserUnavailable(exception, cancellationToken))
        {
            _logger.LogWarning(exception,
                "User API through Gateway is unavailable. Account/VerifyOtpAndReset is using the database fallback.");
            Response.Headers["X-User-Source"] = "DatabaseFallback";
        }

        var now = DateTime.Now;
        email = email.Trim();
        var tk = await _db.TaiKhoans.FirstOrDefaultAsync(
            t => t.Email == email && t.DeletedAt == null, cancellationToken);
        if (tk is null)
            return BadRequest(new { errors = new { otp = new[] { OtpExpiredMessage } } });

        // Chỉ mã được gửi gần nhất còn hiệu lực mới dùng được.
        var active = await _db.PasswordResetTokens
            .Where(t => t.TaiKhoanId == tk.Id && t.UsedAt == null && t.ExpiresAt > now)
            .OrderByDescending(t => t.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (active is null)
            return BadRequest(new { errors = new { otp = new[] { OtpExpiredMessage } } });

        var tokenId = active.Id;
        if (active.Token != otp.Trim())
        {
            // Đếm lần sai bằng 1 câu UPDATE có điều kiện (cùng cách với UserService): request đoán mã song song
            // không thể vượt quá 5 lần. Lần thứ 5 hủy luôn mã.
            var counted = await _db.PasswordResetTokens
                .Where(t => t.Id == tokenId && t.UsedAt == null && t.Attempts < MaxOtpAttempts)
                .ExecuteUpdateAsync(setters => setters
                        .SetProperty(t => t.Attempts, t => t.Attempts + 1)
                        .SetProperty(t => t.UsedAt, t => t.Attempts + 1 >= MaxOtpAttempts ? now : t.UsedAt),
                    cancellationToken);
            var attempts = counted == 0
                ? MaxOtpAttempts
                : await _db.PasswordResetTokens.AsNoTracking()
                    .Where(t => t.Id == tokenId)
                    .Select(t => t.Attempts)
                    .FirstAsync(cancellationToken);
            var message = attempts >= MaxOtpAttempts
                ? $"Bạn đã nhập sai {MaxOtpAttempts} lần, mã này đã bị hủy. Hãy gửi lại mã mới."
                : $"Mã OTP không đúng. Bạn còn {MaxOtpAttempts - attempts} lần thử.";
            return BadRequest(new { errors = new { otp = new[] { message } } });
        }

        // Mã đúng: giữ mã bằng UPDATE có điều kiện trước khi đổi mật khẩu (mã có thể vừa bị hủy/dùng ở request khác).
        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
        var claimed = await _db.PasswordResetTokens
            .Where(t => t.Id == tokenId && t.UsedAt == null && t.Attempts < MaxOtpAttempts && t.ExpiresAt > now)
            .ExecuteUpdateAsync(setters => setters.SetProperty(t => t.UsedAt, now), cancellationToken);
        if (claimed == 0)
            return BadRequest(new { errors = new { otp = new[] { OtpExpiredMessage } } });

        tk.MatKhau = BCrypt.Net.BCrypt.HashPassword(mat_khau);
        tk.SoLanDangNhapSai = 0;
        tk.KhoaDangNhapDen = null;
        var pendingTokens = await _db.PasswordResetTokens
            .Where(t => t.TaiKhoanId == tk.Id && t.UsedAt == null)
            .ToListAsync(cancellationToken);
        foreach (var pending in pendingTokens)
            pending.UsedAt = now;
        AddPasswordResetNotice(tk.Id, now);
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Json(new { success = true, message = "Đặt lại mật khẩu thành công. Vui lòng đăng nhập lại." });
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

    private Task SignInAsync(TaiKhoan tk) => AccountSession.SignInAsync(HttpContext, _db, tk.Id);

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
