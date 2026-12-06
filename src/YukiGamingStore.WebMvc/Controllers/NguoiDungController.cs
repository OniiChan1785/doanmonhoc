using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.Helpers;
using YukiGamingStore.Integrations.Users;
using YukiGamingStore.Models;
using YukiGamingStore.Shared;

namespace YukiGamingStore.Controllers;

[Authorize]
public class NguoiDungController : Controller
{
    private readonly YukiDbContext _db;
    private readonly IUserApiClient _userApi;
    private readonly IWebHostEnvironment _env;
    private readonly ILogger<NguoiDungController> _logger;

    public NguoiDungController(
        YukiDbContext db,
        IUserApiClient userApi,
        IWebHostEnvironment env,
        ILogger<NguoiDungController> logger)
    {
        _db = db;
        _userApi = userApi;
        _env = env;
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
    public async Task<IActionResult> Update(
        string hoTen,
        string email,
        string? soDienThoai,
        DateTime? ngaySinh,
        string? gioiTinh,
        IFormFile? avatar,
        CancellationToken cancellationToken)
    {
        var uid = CurrentUserId();

        if (string.IsNullOrWhiteSpace(hoTen) || string.IsNullOrWhiteSpace(email))
        {
            TempData["Error"] = "Vui lòng nhập đầy đủ họ tên và email.";
            return Redirect("/nguoi-dung?tab=profile");
        }
        if (AccountRules.ValidateEmail(email) is { } emailError)
        {
            TempData["Error"] = emailError;
            return Redirect("/nguoi-dung?tab=profile");
        }
        email = email.Trim();
        if (AccountRules.ValidateProfile(hoTen, soDienThoai, ngaySinh, gioiTinh) is { } profileError)
        {
            TempData["Error"] = profileError;
            return Redirect("/nguoi-dung?tab=profile");
        }
        AccountRules.TryNormalizePhone(soDienThoai, out soDienThoai);
        if (avatar is { Length: > 0 } && !UploadHelper.TryGetImageExtension(avatar, out _))
        {
            TempData["Error"] = "Ảnh đại diện phải là JPG, PNG, WEBP hoặc GIF và nhỏ hơn 8MB.";
            return Redirect("/nguoi-dung?tab=profile");
        }

        var avatarPath = await StoreAvatarAsync(avatar);

        try
        {
            var result = await _userApi.UpdateProfileAsync(
                uid, hoTen, email, soDienThoai, ngaySinh, gioiTinh, cancellationToken);
            Response.Headers["X-User-Source"] = "ApiGateway";
            TempData[result.Success ? "Success" : "Error"] = result.Message
                ?? (result.Success ? "Đã cập nhật hồ sơ." : "Không cập nhật được hồ sơ.");
            if (result.Success)
            {
                var apiUser = await _db.TaiKhoans.FirstOrDefaultAsync(x => x.Id == uid, cancellationToken);
                if (apiUser != null)
                {
                    if (avatarPath != null) apiUser.Avatar = avatarPath;
                    await _db.SaveChangesAsync(cancellationToken);
                    await RefreshSignInAsync(apiUser.Id);
                }
                await NotifyAsync(uid, "Hồ sơ đã được cập nhật", "Thông tin cá nhân của bạn vừa được thay đổi.", "/nguoi-dung?tab=profile");
            }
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
        if (avatarPath != null) user.Avatar = avatarPath;
        await _db.SaveChangesAsync();

        await RefreshSignInAsync(user.Id);
        await NotifyAsync(uid, "Hồ sơ đã được cập nhật", "Thông tin cá nhân của bạn vừa được thay đổi.", "/nguoi-dung?tab=profile");

        TempData["Success"] = "Đã cập nhật hồ sơ.";
        return Redirect("/nguoi-dung?tab=profile");
    }

    // Lưu ảnh đại diện khách tự tải lên, trả về đường dẫn tương đối (null nếu không có file mới).
    private async Task<string?> StoreAvatarAsync(IFormFile? avatar)
    {
        if (!UploadHelper.TryGetImageExtension(avatar, out var ext)) return null;

        var uploadDir = Path.Combine(_env.WebRootPath, "uploads", "avatars");
        Directory.CreateDirectory(uploadDir);
        var fileName = $"{DateTime.Now:yyyyMMddHHmmssfff}_{Guid.NewGuid():N}{ext}";
        await using (var stream = System.IO.File.Create(Path.Combine(uploadDir, fileName)))
        {
            await avatar!.CopyToAsync(stream);
        }
        return $"uploads/avatars/{fileName}";
    }

    // Cập nhật lại cookie đăng nhập để tên/avatar mới hiển thị ngay, không cần đăng nhập lại.
    // Sau khi đổi mật khẩu cũng phải gọi: cookie mới mang "dấu" mật khẩu mới, còn phiên ở thiết bị khác bị đăng xuất.
    private Task RefreshSignInAsync(long accountId) => AccountSession.SignInAsync(HttpContext, _db, accountId);

    [HttpPost("/nguoi-dung/mat-khau")]
    public async Task<IActionResult> UpdatePassword(
        string currentPassword,
        string password,
        string confirmPassword,
        CancellationToken cancellationToken)
    {
        var uid = CurrentUserId();
        var passwordError = PasswordPolicy.Validate(password)
            ?? (password != confirmPassword ? "Xác nhận mật khẩu mới không khớp." : null);
        if (passwordError != null)
        {
            TempData["Error"] = passwordError;
            return Redirect("/nguoi-dung?tab=security");
        }

        try
        {
            var result = await _userApi.ChangePasswordAsync(
                uid, currentPassword, password, cancellationToken);
            Response.Headers["X-User-Source"] = "ApiGateway";
            TempData[result.Success ? "Success" : "Error"] = result.Message
                ?? (result.Success ? "Đã đổi mật khẩu." : "Không đổi được mật khẩu.");
            if (result.Success)
            {
                await RefreshSignInAsync(uid);
                await NotifyAsync(uid, "Mật khẩu đã được đổi", "Mật khẩu tài khoản của bạn vừa được thay đổi, các thiết bị khác đã bị đăng xuất. Nếu không phải bạn, hãy liên hệ hỗ trợ ngay.", "/nguoi-dung?tab=security");
            }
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
        await RefreshSignInAsync(user.Id);
        await NotifyAsync(uid, "Mật khẩu đã được đổi", "Mật khẩu tài khoản của bạn vừa được thay đổi, các thiết bị khác đã bị đăng xuất. Nếu không phải bạn, hãy liên hệ hỗ trợ ngay.", "/nguoi-dung?tab=security");
        TempData["Success"] = "Đã đổi mật khẩu.";
        return Redirect("/nguoi-dung?tab=security");
    }

    private static readonly System.Text.RegularExpressions.Regex PhonePattern = new(@"^0\d{9,10}$");

    // POST /nguoi-dung/dia-chi — khách tự thêm địa chỉ vào sổ địa chỉ (trước đây chỉ lưu được khi đặt hàng).
    [HttpPost("/nguoi-dung/dia-chi")]
    public async Task<IActionResult> AddAddress(
        string? tenNguoiNhan,
        string? soDienThoai,
        string? tinhThanh,
        string? quanHuyen,
        string? phuongXa,
        string? diaChiCuThe,
        bool isMacDinh,
        CancellationToken cancellationToken)
    {
        var uid = CurrentUserId();
        tenNguoiNhan = tenNguoiNhan?.Trim();
        soDienThoai = soDienThoai?.Trim();
        tinhThanh = tinhThanh?.Trim();
        quanHuyen = string.IsNullOrWhiteSpace(quanHuyen) ? "" : quanHuyen.Trim(); // địa chỉ 2 cấp: không còn Quận/Huyện
        phuongXa = string.IsNullOrWhiteSpace(phuongXa) ? null : phuongXa.Trim();
        diaChiCuThe = diaChiCuThe?.Trim();

        var error = string.IsNullOrWhiteSpace(tenNguoiNhan) || tenNguoiNhan.Length > 100 ? "Vui lòng nhập tên người nhận (tối đa 100 ký tự)."
            : string.IsNullOrWhiteSpace(soDienThoai) || !PhonePattern.IsMatch(soDienThoai) ? "Số điện thoại phải gồm 10-11 chữ số và bắt đầu bằng 0."
            : string.IsNullOrWhiteSpace(tinhThanh) || tinhThanh.Length > 100 ? "Vui lòng chọn Tỉnh/Thành phố."
            : quanHuyen.Length > 100 ? "Quận/Huyện tối đa 100 ký tự."
            : string.IsNullOrWhiteSpace(phuongXa) || phuongXa.Length > 100 ? "Vui lòng chọn Phường/Xã."
            : string.IsNullOrWhiteSpace(diaChiCuThe) || diaChiCuThe.Length > 255 ? "Vui lòng nhập địa chỉ cụ thể (tối đa 255 ký tự)."
            : null;
        if (error != null)
        {
            TempData["Error"] = error;
            TempData["AddressFormOpen"] = true;
            return Redirect("/nguoi-dung?tab=addresses");
        }

        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
        var hasAny = await _db.DiaChis.AnyAsync(x => x.TaiKhoanId == uid && x.DeletedAt == null, cancellationToken);
        var makeDefault = isMacDinh || !hasAny; // địa chỉ đầu tiên luôn là mặc định
        if (makeDefault && hasAny)
        {
            await _db.DiaChis.Where(x => x.TaiKhoanId == uid && x.IsMacDinh && x.DeletedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.IsMacDinh, false), cancellationToken);
        }

        var now = DateTime.Now;
        _db.DiaChis.Add(new DiaChi
        {
            TaiKhoanId = uid,
            TenNguoiNhan = tenNguoiNhan!,
            SoDienThoai = soDienThoai!,
            TinhThanh = tinhThanh!,
            QuanHuyen = quanHuyen,
            PhuongXa = phuongXa,
            DiaChiCuThe = diaChiCuThe!,
            IsMacDinh = makeDefault,
            NgayTao = now,
            NgayCapNhat = now,
        });
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        TempData["Success"] = "Đã thêm địa chỉ mới.";
        return Redirect("/nguoi-dung?tab=addresses");
    }

    // GET /thong-bao/{id} — mở 1 thông báo của khách hàng, đánh dấu đã đọc rồi chuyển tới trang liên quan
    [HttpGet("/thong-bao/{id:long}")]
    public async Task<IActionResult> ThongBaoOpen(long id)
    {
        var uid = CurrentUserId();
        var item = await _db.ThongBaos.FirstOrDefaultAsync(x =>
            x.Id == id && x.DoiTuong == "customer" && (x.TaiKhoanId == uid || x.TaiKhoanId == null));
        if (item == null) return Redirect("/nguoi-dung");
        if (!item.DaDoc)
        {
            item.DaDoc = true;
            await _db.SaveChangesAsync();
        }
        return Redirect(string.IsNullOrWhiteSpace(item.Link) ? "/nguoi-dung" : item.Link);
    }

    // Tạo 1 thông báo cho chính khách hàng khi có hành động của họ tác động vào DB.
    internal async Task NotifyAsync(long uid, string tieuDe, string noiDung, string? link, string? hinhAnh = null)
    {
        _db.ThongBaos.Add(new ThongBao
        {
            TaiKhoanId = uid, DoiTuong = "customer", Loai = "he_thong",
            TieuDe = tieuDe, NoiDung = noiDung, HinhAnh = hinhAnh,
            Link = link, DaDoc = false, CreatedAt = DateTime.Now,
        });
        await _db.SaveChangesAsync();
    }

    private long CurrentUserId() =>
        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;

    private static bool IsUserUnavailable(Exception exception, CancellationToken cancellationToken) =>
        exception is HttpRequestException
        || exception is JsonException
        || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested);
}
