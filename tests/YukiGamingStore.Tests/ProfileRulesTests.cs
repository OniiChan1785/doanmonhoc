using YukiGamingStore.Shared;

namespace YukiGamingStore.Tests;

// Kiểm tra hồ sơ khách (họ tên, SĐT, ngày sinh, giới tính): trước đây "abc" hay ngày sinh 2099 vẫn lưu được.
public class ProfileRulesTests
{
    [Theory]
    [InlineData(null, null)]
    [InlineData("  ", null)]
    [InlineData("0901234567", "0901234567")]
    [InlineData("+84 901.234-567", "0901234567")]
    [InlineData("02838123456", "02838123456")]
    public void SoDienThoaiHopLe_DuocChuanHoa(string? input, string? expected)
    {
        Assert.True(AccountRules.TryNormalizePhone(input, out var phone));
        Assert.Equal(expected, phone);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("12345")]
    [InlineData("1901234567")]
    [InlineData("090123456789")]
    public void SoDienThoaiSai_BiTuChoi(string input) => Assert.False(AccountRules.TryNormalizePhone(input, out _));

    [Fact]
    public void HoSo_HopLe() =>
        Assert.Null(AccountRules.ValidateProfile("Nguyễn Văn A", null, new DateTime(2003, 5, 1), "nam"));

    [Fact]
    public void HoSo_Sai_BiTuChoi()
    {
        Assert.NotNull(AccountRules.ValidateProfile(" ", null, null, null));
        Assert.NotNull(AccountRules.ValidateProfile(new string('x', 101), null, null, null));
        Assert.NotNull(AccountRules.ValidateProfile("A", "abc", null, null));
        Assert.NotNull(AccountRules.ValidateProfile("A", null, DateTime.Today.AddDays(1), null));
        Assert.NotNull(AccountRules.ValidateProfile("A", null, new DateTime(1800, 1, 1), null));
        Assert.NotNull(AccountRules.ValidateProfile("A", null, null, "khac nhau"));
    }
}
