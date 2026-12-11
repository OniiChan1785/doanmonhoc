using System.Security.Claims;
using YukiGamingStore.Helpers;

namespace YukiGamingStore.Tests;

// Vai trò nhân viên: chỉ mở được trang vận hành (đơn hàng, hoàn trả, nhập hàng, liên hệ, thông báo).
public class StaffAccessTests
{
    private static ClaimsPrincipal User(params string[] roles) =>
        new(new ClaimsIdentity(roles.Select(r => new Claim(ClaimTypes.Role, r)), "test"));

    [Theory]
    [InlineData("/admin/don-hang", true)]
    [InlineData("/admin/don-hang/15", true)]
    [InlineData("/admin/don-hang/15/trang-thai", true)]
    [InlineData("/admin/hoan-tra/3/duyet", true)]
    [InlineData("/admin/nhap-hang/tao", true)]
    [InlineData("/admin/lien-he", true)]
    [InlineData("/admin/thong-bao/9", true)]
    [InlineData("/admin", false)]
    [InlineData("/admin/doanh-thu", false)]
    [InlineData("/admin/tai-khoan", false)]
    [InlineData("/admin/san-pham/3/sua", false)]
    [InlineData("/admin/ma-giam-gia", false)]
    [InlineData("/admin/don-hang-gia", false)]
    [InlineData("/admin/tim-kiem", false)]
    public void NhanVien_ChiMoDuocTrangChoPhep(string path, bool expected) =>
        Assert.Equal(expected, StaffAccess.CanOpen(path));

    [Fact]
    public void ChiTaiKhoanNhanVienMoiBiGioiHan()
    {
        Assert.True(StaffAccess.IsStaffOnly(User("staff")));
        Assert.False(StaffAccess.IsStaffOnly(User("admin")));
        Assert.False(StaffAccess.IsStaffOnly(User("customer")));
    }
}
