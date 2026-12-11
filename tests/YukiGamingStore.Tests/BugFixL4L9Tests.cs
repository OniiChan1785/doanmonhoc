using YukiGamingStore.Controllers;
using YukiGamingStore.Helpers;

namespace YukiGamingStore.Tests;

// Sửa lỗi L5 (vai trò tài khoản) và L9 (chatbot gợi ý khi AI lỗi) trong báo cáo kiểm thử 24/11/2026.
// L4, L6, L7, L8 là thay đổi ở controller/giao diện, được kiểm khi chạy thật.
public class BugFixL4L9Tests
{
    // ---------- L5 ----------

    [Theory]
    [InlineData("customer", true)]
    [InlineData("admin", true)]
    [InlineData("superadmin", false)]
    [InlineData("Admin", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void VaiTro_ChiNhanKhachHangVaQuanTri(string? role, bool expected)
    {
        Assert.Equal(expected, AdminController.IsValidRole(role));
    }

    // ---------- L9 ----------

    private static readonly ChatCandidate[] Catalog =
    {
        new(1, "Chuột Logitech G Pro", "Chuột gaming", "Logitech", 1_500_000m, 4.8m, 10),
        new(2, "Chuột Finalmouse ULX", "Chuột gaming", "Finalmouse", 5_390_000m, 4.9m, 3),
        new(3, "Chuột Razer Viper hết hàng", "Chuột gaming", "Razer", 1_200_000m, 5.0m, 0),
        new(4, "Lót chuột Artisan", "Lót chuột", "Artisan", 1_800_000m, 4.9m, 7),
        new(5, "Bàn phím Wooting 60HE", "Bàn phím cơ", "Wooting", 4_990_000m, 4.7m, 5),
        new(6, "Bàn phím Realforce", "Bàn phím cơ", "Realforce", 6_290_000m, 4.6m, 5),
        new(7, "Feet chuột Black Fox", "Phụ kiện", "Unusual Way", 186_000m, 4.5m, 28),
    };

    [Fact]
    public void ChuotDuoi2Trieu_UuTienConHang_KhongLanLotChuot()
    {
        // Razer 5 sao nhưng hết hàng nên xếp sau; lót chuột không được tính là chuột.
        Assert.Equal(new long[] { 1, 3 }, ChatFallback.Suggest("Tư vấn chuột gaming dưới 2 triệu", Catalog));
    }

    [Fact]
    public void LotChuot_DungDanhMuc()
    {
        Assert.Equal(new long[] { 4 }, ChatFallback.Suggest("có lót chuột nào đẹp không", Catalog));
    }

    [Fact]
    public void BanPhimTheoHang()
    {
        Assert.Equal(new long[] { 5 }, ChatFallback.Suggest("bàn phím wooting giá bao nhiêu", Catalog));
    }

    [Fact]
    public void NganSachKhongCoSanPham_VanGoiYCungLoai()
    {
        Assert.Equal(new long[] { 5, 6 }, ChatFallback.Suggest("bàn phím dưới 500k", Catalog));
    }

    [Fact]
    public void KhongCoTuKhoa_GoiYDanhGiaCaoConHang()
    {
        // Còn hàng trước, rồi điểm cao, cùng điểm thì rẻ hơn trước (lót chuột 1,8tr trước chuột 5,39tr).
        Assert.Equal(new long[] { 4, 2, 1 }, ChatFallback.Suggest("shop có gì hay", Catalog));
    }

    [Theory]
    [InlineData("duoi 2 trieu", -1, 2_000_000)]
    [InlineData("toi da 1.5tr", -1, 1_500_000)]
    [InlineData("khong qua 800k", -1, 800_000)]
    [InlineData("tu 1 den 3 trieu", 1_000_000, 3_000_000)]
    [InlineData("tren 5 trieu", 5_000_000, -1)]
    [InlineData("tu van chuot", -1, -1)]
    public void DocNganSach(string text, int min, int max) // -1 = không giới hạn
    {
        var (lo, hi) = ChatFallback.Budget(text);
        Assert.Equal(min < 0 ? null : min, lo);
        Assert.Equal(max < 0 ? null : max, hi);
    }

    [Fact]
    public void BoDauTiengViet()
    {
        Assert.Equal("ban phim co duoi 2 trieu", ChatFallback.Normalize("  Bàn phím  CƠ dưới 2 triệu "));
    }
}
