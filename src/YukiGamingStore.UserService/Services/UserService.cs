using Microsoft.EntityFrameworkCore;
using YukiGamingStore.UserService.Data;
using YukiGamingStore.UserService.DTOs;
using YukiGamingStore.UserService.Models;

namespace YukiGamingStore.UserService.Services;

public sealed class UserService(UserDbContext db) : IUserService
{
    public async Task<UserOperationResult> LoginAsync(LoginRequest request, CancellationToken cancellationToken)
    {
        var email = request.Email?.Trim();
        if (string.IsNullOrWhiteSpace(email))
            return Failure("Vui lòng nhập email.", "email");
        if (string.IsNullOrWhiteSpace(request.Password))
            return Failure("Vui lòng nhập mật khẩu.", "password");

        var user = await db.TaiKhoans.FirstOrDefaultAsync(
            item => item.Email == email && item.DeletedAt == null,
            cancellationToken);
        if (user is null)
            return Failure("Email không tồn tại trong hệ thống.", "email");
        if (!user.IsActive)
            return Failure("Tài khoản đã bị khóa. Vui lòng liên hệ hỗ trợ.", "email");
        if (!BCrypt.Net.BCrypt.Verify(request.Password, user.MatKhau))
            return Failure("Mật khẩu không chính xác.", "password");

        user.LanDangNhapCuoi = DateTime.Now;
        await db.SaveChangesAsync(cancellationToken);
        return Success(user, "Đăng nhập thành công.");
    }

    public async Task<UserOperationResult> RegisterAsync(RegisterRequest request, CancellationToken cancellationToken)
    {
        var fullName = request.FullName?.Trim();
        var email = request.Email?.Trim();
        if (string.IsNullOrWhiteSpace(fullName))
            return Failure("Vui lòng nhập họ và tên.", "fullName");
        if (string.IsNullOrWhiteSpace(email))
            return Failure("Vui lòng nhập email.", "email");
        if (await db.TaiKhoans.AnyAsync(item => item.Email == email, cancellationToken))
            return Failure("Email này đã được đăng ký.", "email");
        if (string.IsNullOrEmpty(request.Password) || request.Password.Length < 8)
            return Failure("Mật khẩu tối thiểu 8 ký tự.", "password");

        var user = new TaiKhoan
        {
            HoTen = fullName,
            Email = email,
            MatKhau = BCrypt.Net.BCrypt.HashPassword(request.Password),
            SoDienThoai = request.Phone,
            Role = "customer",
            HangThanhVien = "bronze",
            DiemTichLuy = 0,
            IsActive = true,
            NgayTao = DateTime.Now
        };
        db.TaiKhoans.Add(user);
        await db.SaveChangesAsync(cancellationToken);
        return Success(user, "Đăng ký thành công.");
    }

    public async Task<UserDto?> GetByIdAsync(long userId, CancellationToken cancellationToken)
    {
        var user = await db.TaiKhoans.AsNoTracking().FirstOrDefaultAsync(
            item => item.Id == userId && item.DeletedAt == null,
            cancellationToken);
        return user is null ? null : Map(user);
    }

    public async Task<UserOperationResult> UpdateProfileAsync(
        long userId,
        UpdateProfileRequest request,
        CancellationToken cancellationToken)
    {
        var fullName = request.FullName?.Trim();
        var email = request.Email?.Trim();
        if (string.IsNullOrWhiteSpace(fullName))
            return Failure("Vui lòng nhập họ và tên.", "fullName");
        if (string.IsNullOrWhiteSpace(email))
            return Failure("Vui lòng nhập email.", "email");

        var user = await db.TaiKhoans.FirstOrDefaultAsync(
            item => item.Id == userId && item.DeletedAt == null,
            cancellationToken);
        if (user is null)
            return Failure("Không tìm thấy tài khoản.", "user");
        if (await db.TaiKhoans.AnyAsync(
            item => item.Id != userId && item.Email == email && item.DeletedAt == null,
            cancellationToken))
            return Failure("Email này đã được tài khoản khác sử dụng.", "email");

        user.HoTen = fullName;
        user.Email = email;
        user.SoDienThoai = request.Phone;
        user.NgaySinh = request.DateOfBirth;
        user.GioiTinh = request.Gender;
        await db.SaveChangesAsync(cancellationToken);
        return Success(user, "Đã cập nhật hồ sơ.");
    }

    public async Task<UserOperationResult> ChangePasswordAsync(
        long userId,
        ChangePasswordRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.NewPassword) || request.NewPassword.Length < 8)
            return Failure("Mật khẩu mới tối thiểu 8 ký tự.", "newPassword");

        var user = await db.TaiKhoans.FirstOrDefaultAsync(
            item => item.Id == userId && item.DeletedAt == null,
            cancellationToken);
        if (user is null)
            return Failure("Không tìm thấy tài khoản.", "user");
        if (string.IsNullOrWhiteSpace(request.CurrentPassword)
            || !BCrypt.Net.BCrypt.Verify(request.CurrentPassword, user.MatKhau))
            return Failure("Mật khẩu hiện tại không chính xác.", "currentPassword");

        user.MatKhau = BCrypt.Net.BCrypt.HashPassword(request.NewPassword);
        await db.SaveChangesAsync(cancellationToken);
        return Success(user, "Đã đổi mật khẩu.");
    }

    private static UserDto Map(TaiKhoan user) => new(
        user.Id,
        user.HoTen,
        user.Email,
        user.SoDienThoai,
        user.NgaySinh,
        user.GioiTinh,
        user.Avatar,
        user.HangThanhVien,
        user.DiemTichLuy,
        user.Role,
        user.IsActive,
        user.LanDangNhapCuoi,
        user.NgayTao);

    private static UserOperationResult Success(TaiKhoan user, string message) =>
        new(true, message, null, Map(user));

    private static UserOperationResult Failure(string message, string field) =>
        new(false, message, field, null);
}
