using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.Integrations.Users;
using YukiGamingStore.Models;

namespace YukiGamingStore.Controllers;

[Authorize]
public class NguoiDungController : Controller
{
    private readonly YukiDbContext _db;
    private readonly IUserApiClient _userApi;
    private readonly ILogger<NguoiDungController> _logger;

    public NguoiDungController(
        YukiDbContext db,
        IUserApiClient userApi,
        ILogger<NguoiDungController> logger)
    {
        _db = db;
        _userApi = userApi;
        _logger = logger;
    }

    [HttpGet("/nguoi-dung")]
    public async Task<IActionResult> Index(
        string tab = "overview",
        CancellationToken cancellationToken = default)
    {
        var uid = CurrentUserId();
        TaiKhoan? user = null;
        try
        {
            var apiUser = await _userApi.GetByIdAsync(uid, cancellationToken);
            Response.Headers["X-User-Source"] = "ApiGateway";
            user = apiUser?.ToModel();
        }
        catch (Exception exception) when (IsUserUnavailable(exception, cancellationToken))
        {
            _logger.LogWarning(exception,
                "User API through Gateway is unavailable. User/Index is using the database fallback.");
            Response.Headers["X-User-Source"] = "DatabaseFallback";
        }

        user ??= await _db.TaiKhoans.FirstOrDefaultAsync(
            x => x.Id == uid && x.DeletedAt == null,
            cancellationToken);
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
    public async Task<IActionResult> Update(
        string hoTen,
        string email,
        string? soDienThoai,
        DateTime? ngaySinh,
        string? gioiTinh,
        CancellationToken cancellationToken)
    {
        var uid = CurrentUserId();

        if (string.IsNullOrWhiteSpace(hoTen) || string.IsNullOrWhiteSpace(email))
        {
            TempData["Error"] = "Vui lòng nhập đầy đủ họ tên và email.";
            return Redirect("/nguoi-dung?tab=profile");
        }

        try
        {
            var result = await _userApi.UpdateProfileAsync(
                uid, hoTen, email, soDienThoai, ngaySinh, gioiTinh, cancellationToken);
            Response.Headers["X-User-Source"] = "ApiGateway";
            TempData[result.Success ? "Success" : "Error"] = result.Message
                ?? (result.Success ? "Đã cập nhật hồ sơ." : "Không cập nhật được hồ sơ.");
            return Redirect("/nguoi-dung?tab=profile");
        }
        catch (Exception exception) when (IsUserUnavailable(exception, cancellationToken))
        {
            _logger.LogWarning(exception,
                "User API through Gateway is unavailable. User/Update is using the database fallback.");
            Response.Headers["X-User-Source"] = "DatabaseFallback";
        }

        var user = await _db.TaiKhoans.FirstOrDefaultAsync(
            x => x.Id == uid && x.DeletedAt == null,
            cancellationToken);
        if (user == null) return Redirect("/dang-nhap");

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
    public async Task<IActionResult> UpdatePassword(
        string currentPassword,
        string password,
        string confirmPassword,
        CancellationToken cancellationToken)
    {
        var uid = CurrentUserId();
        if (string.IsNullOrWhiteSpace(password) || password.Length < 8 || password != confirmPassword)
        {
            TempData["Error"] = "Mật khẩu mới tối thiểu 8 ký tự và xác nhận phải khớp.";
            return Redirect("/nguoi-dung?tab=security");
        }

        try
        {
            var result = await _userApi.ChangePasswordAsync(
                uid, currentPassword, password, cancellationToken);
            Response.Headers["X-User-Source"] = "ApiGateway";
            TempData[result.Success ? "Success" : "Error"] = result.Message
                ?? (result.Success ? "Đã đổi mật khẩu." : "Không đổi được mật khẩu.");
            return Redirect("/nguoi-dung?tab=security");
        }
        catch (Exception exception) when (IsUserUnavailable(exception, cancellationToken))
        {
            _logger.LogWarning(exception,
                "User API through Gateway is unavailable. User/Password is using the database fallback.");
            Response.Headers["X-User-Source"] = "DatabaseFallback";
        }

        var user = await _db.TaiKhoans.FirstOrDefaultAsync(
            x => x.Id == uid && x.DeletedAt == null,
            cancellationToken);
        if (user == null) return Redirect("/dang-nhap");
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

    private static bool IsUserUnavailable(Exception exception, CancellationToken cancellationToken) =>
        exception is HttpRequestException
        || exception is JsonException
        || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested);
}
