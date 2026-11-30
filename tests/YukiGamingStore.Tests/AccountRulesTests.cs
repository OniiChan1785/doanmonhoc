using BCrypt.Net;
using YukiGamingStore.Shared;

namespace YukiGamingStore.Tests;

// Kiểm thử các quy tắc tài khoản (AccountRules): độ dài mật khẩu, ký tự số/chữ, định dạng email, mã hóa BCrypt.
public class AccountRulesTests
{
    // ---------- 1. Kiểm tra tính hợp lệ của Mật khẩu ----------

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("short")]
    [InlineData("1234567")]
    [InlineData("abcdefg")]
    public void ValidatePassword_TraVeLoi_KhiMatKhauQuaNganHoacRong(string? password)
    {
        var error = AccountRules.ValidatePassword(password);
        Assert.NotNull(error);
        Assert.Contains("tối thiểu", error, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("onlyletters")]
    [InlineData("CHUTOANBO")]
    public void ValidatePassword_TraVeLoi_KhiThieuSo(string password)
    {
        var error = AccountRules.ValidatePassword(password);
        Assert.NotNull(error);
        Assert.Contains("phải có cả chữ và số", error, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("1234567890")]
    [InlineData("987654321")]
    public void ValidatePassword_TraVeLoi_KhiThieuChu(string password)
    {
        var error = AccountRules.ValidatePassword(password);
        Assert.NotNull(error);
        Assert.Contains("phải có cả chữ và số", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ValidatePassword_TraVeLoi_KhiMatKhauVuotQua72Bytes()
    {
        // 74 ký tự không dấu = 74 byte UTF-8, vượt giới hạn 72 byte của BCrypt
        var longPassword = new string('a', 70) + "1234";
        var error = AccountRules.ValidatePassword(longPassword);
        Assert.NotNull(error);
        Assert.Contains("quá dài", error, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("Admin@12345")]
    [InlineData("User@12345")]
    [InlineData("password123")]
    [InlineData("P@ssw0rd2026!")]
    public void ValidatePassword_ThanhCong_KhiMatKhauDungChuan(string password)
    {
        var error = AccountRules.ValidatePassword(password);
        Assert.Null(error);
    }

    // ---------- 2. Kiểm tra tính hợp lệ của Email ----------

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ValidateEmail_TraVeLoi_KhiEmailRong(string? email)
    {
        var error = AccountRules.ValidateEmail(email);
        Assert.NotNull(error);
        Assert.Contains("nhập email", error, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("khongphaidangemail")]
    [InlineData("user@")]
    [InlineData("@domain.com")]
    [InlineData("user@localhost")] // Không có dấu chấm trong domain
    [InlineData("user@domain..com")]
    [InlineData("user name@domain.com")]
    public void ValidateEmail_TraVeLoi_KhiEmailKhongDungDinhDang(string email)
    {
        var error = AccountRules.ValidateEmail(email);
        Assert.NotNull(error);
        Assert.Contains("không hợp lệ", error, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("admin@skt.test")]
    [InlineData("khach@skt.test")]
    [InlineData("khoa.d23@uef.edu.vn")]
    [InlineData("truong_vu@gmail.com")]
    [InlineData("support+gaming@yuki-store.vn")]
    public void ValidateEmail_ThanhCong_KhiEmailHopLe(string email)
    {
        var error = AccountRules.ValidateEmail(email);
        Assert.Null(error);
    }

    [Fact]
    public void ValidateEmail_TraVeLoi_KhiEmailVuotQua254KyTu()
    {
        var longEmail = new string('a', 250) + "@domain.com";
        var error = AccountRules.ValidateEmail(longEmail);
        Assert.NotNull(error);
        Assert.Contains("quá dài", error, StringComparison.OrdinalIgnoreCase);
    }

    // ---------- 3. Kiểm thử mã hóa và xác thực mật khẩu BCrypt ----------

    [Fact]
    public void BCrypt_HashVaVerify_DungMatKhau_ThanhCong()
    {
        const string rawPassword = "Admin@12345";
        var hash = BCrypt.Net.BCrypt.HashPassword(rawPassword);

        Assert.NotEmpty(hash);
        Assert.NotEqual(rawPassword, hash);
        Assert.True(BCrypt.Net.BCrypt.Verify(rawPassword, hash));
        Assert.False(BCrypt.Net.BCrypt.Verify("SaiMatKhau@999", hash));
    }
}
