using YukiGamingStore.Models;

namespace YukiGamingStore.Integrations.Users;

public static class UserApiMapper
{
    public static TaiKhoan ToModel(this UserApiModel user) => new()
    {
        Id = user.Id,
        HoTen = user.FullName,
        Email = user.Email,
        SoDienThoai = user.Phone,
        NgaySinh = user.DateOfBirth,
        GioiTinh = user.Gender,
        Avatar = user.Avatar,
        HangThanhVien = user.MembershipLevel,
        DiemTichLuy = user.LoyaltyPoints,
        Role = user.Role,
        IsActive = user.IsActive,
        LanDangNhapCuoi = user.LastLoginAt,
        NgayTao = user.CreatedAt,
        EmailVerifiedAt = user.EmailVerifiedAt,
        DeletedAt = user.DeletedAt
    };
}
