using YukiGamingStore.Helpers;

namespace YukiGamingStore.Tests;

// Mã xác minh email khi đăng ký: đúng mã, sai mã, hết hạn, sai quá nhiều lần, mã của email khác.
public class RegistrationOtpTests
{
    private static PendingRegistration Pending(string code, DateTime now, int attempts = 0, string email = "khach@gmail.com") =>
        new("Khách", email, "protected", null, RegistrationOtp.Hash(code, email), now.AddMinutes(RegistrationOtp.ValidMinutes), now, attempts);

    [Fact]
    public void MaGom6ChuSo()
    {
        for (var i = 0; i < 50; i++) Assert.Matches("^[0-9]{6}$", RegistrationOtp.NewCode());
    }

    [Fact]
    public void DungMa_ThanhCong()
    {
        var now = DateTime.Now;
        Assert.Equal(RegistrationOtpResult.Ok, RegistrationOtp.Check(Pending("123456", now), " 123456 ", now));
    }

    [Fact]
    public void SaiMa_BaoSai()
    {
        var now = DateTime.Now;
        Assert.Equal(RegistrationOtpResult.Wrong, RegistrationOtp.Check(Pending("123456", now), "654321", now));
        Assert.Equal(RegistrationOtpResult.Wrong, RegistrationOtp.Check(Pending("123456", now), null, now));
    }

    [Fact]
    public void QuaHan_BaoHetHan()
    {
        var now = DateTime.Now;
        Assert.Equal(RegistrationOtpResult.Expired, RegistrationOtp.Check(Pending("123456", now), "123456", now.AddMinutes(11)));
    }

    [Fact]
    public void SaiQuaNhieuLan_KhongNhanCaMaDung()
    {
        var now = DateTime.Now;
        Assert.Equal(RegistrationOtpResult.TooManyAttempts,
            RegistrationOtp.Check(Pending("123456", now, attempts: RegistrationOtp.MaxAttempts), "123456", now));
    }

    [Fact]
    public void MaCuaEmailKhac_KhongDungDuoc()
    {
        var now = DateTime.Now;
        var other = Pending("123456", now) with { Email = "nguoikhac@gmail.com" };
        Assert.Equal(RegistrationOtpResult.Wrong, RegistrationOtp.Check(other, "123456", now));
    }
}
