using YukiGamingStore.Shared;

namespace YukiGamingStore.Tests;

// Kiểm thử quy tắc phí vận chuyển (ShippingRules) và phương thức thanh toán (PaymentMethods).
public class ShippingAndPricingTests
{
    // ---------- 1. Kiểm thử quy tắc phí vận chuyển chuẩn (Standard) ----------

    [Fact]
    public void Standard_MienPhiVanChuyen_KhiTamTinhBang0()
    {
        // Khi giỏ hàng trống hoặc 0đ, không tính phí ship
        Assert.Equal(0, ShippingRules.Standard(0));
    }

    [Theory]
    [InlineData(100_000, 30_000)]
    [InlineData(250_000, 30_000)]
    [InlineData(499_999, 30_000)]
    public void Standard_TinhPhi30k_KhiDonHangDuoi500k(decimal subtotal, long expectedFee)
    {
        Assert.Equal(expectedFee, ShippingRules.Standard(subtotal));
    }

    [Theory]
    [InlineData(500_000, 0)]
    [InlineData(500_001, 0)]
    [InlineData(1_500_000, 0)]
    [InlineData(20_000_000, 0)]
    public void Standard_MienPhiVanChuyen_KhiDonHangTu500kTroLen(decimal subtotal, long expectedFee)
    {
        Assert.Equal(expectedFee, ShippingRules.Standard(subtotal));
    }

    // ---------- 2. Kiểm thử phân giải phí giao hàng (Resolve) ----------

    [Fact]
    public void Resolve_LuonTraVePhiGiaoNhanh40k_NeuChonGiaoNhanh()
    {
        // Giao nhanh luôn là 40.000đ dù tạm tính là bao nhiêu
        Assert.Equal(40_000, ShippingRules.Resolve(40_000, 100_000));
        Assert.Equal(40_000, ShippingRules.Resolve(40_000, 1_000_000));
    }

    [Theory]
    [InlineData(0, 300_000, 30_000)]      // Gửi 0đ nhưng đơn < 500k -> tính 30k
    [InlineData(-50_000, 300_000, 30_000)] // Cố tình hack gửi số âm -> tính 30k
    [InlineData(10_000, 600_000, 0)]       // Gửi 10k nhưng đơn >= 500k -> miễn phí
    [InlineData(99_999, 300_000, 30_000)]  // Gửi số tùy ý -> fallback về tiêu chuẩn
    public void Resolve_TroVePhiTieuChuan_KhiPhiYeuCauKhongPhaiGiaoNhanh(decimal requestedFee, decimal subtotal, long expectedFee)
    {
        Assert.Equal(expectedFee, ShippingRules.Resolve(requestedFee, subtotal));
    }

    // ---------- 3. Kiểm thử chuẩn hóa phương thức thanh toán (PaymentMethods) ----------

    [Theory]
    [InlineData(null, "cod")]
    [InlineData("", "cod")]
    [InlineData("   ", "cod")]
    public void TryNormalize_MacDinhLaCOD_KhiDauVaoRong(string? input, string expected)
    {
        var valid = PaymentMethods.TryNormalize(input, out var method);
        Assert.True(valid);
        Assert.Equal(expected, method);
    }

    [Theory]
    [InlineData("cod", "cod")]
    [InlineData("COD", "cod")]
    [InlineData("momo", "momo")]
    [InlineData(" MoMo ", "momo")]
    [InlineData("qr", "qr")]
    [InlineData("QR", "qr")]
    [InlineData("vnpay", "vnpay")]
    [InlineData("VNPAY", "vnpay")]
    public void TryNormalize_ThanhCong_VoiCacPhuongThucHopLe(string input, string expected)
    {
        var valid = PaymentMethods.TryNormalize(input, out var method);
        Assert.True(valid);
        Assert.Equal(expected, method);
    }

    [Theory]
    [InlineData("bitcoin")]
    [InlineData("paypal")]
    [InlineData("zalopay_chua_ho_tro")]
    [InlineData("random_string")]
    public void TryNormalize_TraVeFalse_VoiPhuongThucKhongHopLe(string input)
    {
        var valid = PaymentMethods.TryNormalize(input, out var method);
        Assert.False(valid);
    }

    [Fact]
    public void UnpaidOnlineOrderTimeout_ChinhXacLa30Phut()
    {
        Assert.Equal(30, PaymentMethods.UnpaidOnlineOrderTimeoutMinutes);
    }
}
