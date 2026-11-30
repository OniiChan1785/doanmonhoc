using System.Text.RegularExpressions;
using YukiGamingStore.Helpers;
using YukiGamingStore.Models;
using YukiGamingStore.Shared;

namespace YukiGamingStore.Tests;

// Kiểm thử logic đơn hàng của WebMvc: mã đơn, luồng chuyển trạng thái, giữ/hoàn kho, chặn giao đơn online chưa trả.
public class OrderLogicTests
{
    // ---------- 1. Mã đơn hàng (OrderCode) ----------

    [Fact]
    public void MaDon_DungDinhDang_SKT_ThoiGian_3SoNgauNhien()
    {
        var now = new DateTime(2026, 11, 24, 1, 30, 12, 345);

        var code = OrderCode.New(now);

        Assert.Matches(new Regex(@"^SKT\d{18}$"), code);
        Assert.StartsWith("SKT261124013012345", code);  // yyMMddHHmmssfff
        Assert.True(code.Length <= 50);                 // cột ma_don_hang là nvarchar(50)
    }

    [Fact]
    public void MaDon_CungMotMiliGiay_KhongConTrungNhau()
    {
        // Trước khi sửa: mọi đơn trong cùng một mili giây có CÙNG mã. Giờ có 3 số ngẫu nhiên (1.000 khả năng).
        var now = new DateTime(2026, 11, 24, 1, 30, 12, 345);

        var codes = Enumerable.Range(0, 20).Select(_ => OrderCode.New(now)).ToList();

        Assert.True(codes.Distinct().Count() > 1);
    }

    // ---------- 2. Luồng chuyển trạng thái đơn (OrderStock.CanChange) ----------

    [Theory]
    [InlineData("cho_xac_nhan", "dang_chuan_bi")]
    [InlineData("cho_xac_nhan", "da_giao")]       // được bỏ qua bước
    [InlineData("cho_xac_nhan", "da_huy")]
    [InlineData("dang_chuan_bi", "dang_giao")]
    [InlineData("dang_giao", "da_giao")]
    [InlineData("dang_giao", "da_huy")]
    [InlineData("da_giao", "da_hoan_tien")]
    public void ChuyenTrangThai_HopLe_DuocPhep(string from, string to)
    {
        Assert.True(OrderStock.CanChange(from, to));
    }

    [Theory]
    [InlineData("da_giao", "dang_giao")]          // không đi lùi
    [InlineData("da_giao", "da_huy")]             // đã giao chỉ còn hoàn tiền
    [InlineData("dang_giao", "cho_xac_nhan")]
    [InlineData("da_huy", "cho_xac_nhan")]        // trạng thái cuối
    [InlineData("da_hoan_tien", "da_giao")]       // trạng thái cuối
    [InlineData("cho_xac_nhan", "da_hoan_tien")]  // chưa giao thì không hoàn tiền
    public void ChuyenTrangThai_KhongHopLe_BiChan(string from, string to)
    {
        Assert.False(OrderStock.CanChange(from, to));
    }

    // ---------- 3. Đơn nào đang giữ hàng trong kho (OrderStock.HoldsStock) ----------

    [Theory]
    [InlineData("cho_xac_nhan", true)]
    [InlineData("dang_chuan_bi", true)]
    [InlineData("dang_giao", true)]
    [InlineData("da_giao", true)]
    [InlineData("da_huy", false)]        // đã hoàn kho
    [InlineData("da_hoan_tien", false)]  // đã hoàn kho
    public void GiuHang_DungTheoTrangThai(string status, bool holds)
    {
        Assert.Equal(holds, OrderStock.HoldsStock(status));
    }

    // ---------- 4. Đơn online chưa thanh toán thì không được giao ----------

    [Fact]
    public void DonQRChuaTra_KhongDuocChuyenSangGiao()
    {
        var order = new DonHang { PhuongThucThanhToan = PaymentMethods.Qr, TrangThaiThanhToan = "chua_thanh_toan", TrangThaiDonHang = "cho_xac_nhan" };

        var next = OrderStock.NextStatuses(order);

        Assert.True(OrderStock.AwaitingOnlinePayment(order));
        Assert.DoesNotContain("dang_giao", next);
        Assert.DoesNotContain("da_giao", next);
        Assert.Contains("da_huy", next);
    }

    [Fact]
    public void DonQRDaTra_DuocGiaoBinhThuong()
    {
        var order = new DonHang { PhuongThucThanhToan = PaymentMethods.Qr, TrangThaiThanhToan = "da_thanh_toan", TrangThaiDonHang = "cho_xac_nhan" };

        Assert.False(OrderStock.AwaitingOnlinePayment(order));
        Assert.Contains("da_giao", OrderStock.NextStatuses(order));
    }

    [Fact]
    public void DonCOD_ChuaTraTien_VanDuocGiao()
    {
        var order = new DonHang { PhuongThucThanhToan = PaymentMethods.Cod, TrangThaiThanhToan = "chua_thanh_toan", TrangThaiDonHang = "dang_chuan_bi" };

        Assert.False(OrderStock.AwaitingOnlinePayment(order));
        Assert.Contains("dang_giao", OrderStock.NextStatuses(order));
    }

    // ---------- 5. Câu báo đăng nhập sai dùng chung ----------

    [Fact]
    public void DangNhapSai_CauBaoChung_KhongLoEmailTonTai()
    {
        Assert.Equal("Email hoặc mật khẩu không đúng.", AccountRules.LoginFailedMessage);
        Assert.DoesNotContain("không tồn tại", AccountRules.LoginFailedMessage);
    }
}
