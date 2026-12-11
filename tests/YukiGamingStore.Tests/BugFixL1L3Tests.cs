using System.Net;
using System.Text.Json;
using YukiGamingStore.Helpers;
using YukiGamingStore.Shared;

namespace YukiGamingStore.Tests;

// Sửa lỗi từ báo cáo kiểm thử toàn bộ 24/11/2026: L1 (form thanh toán thiếu dữ liệu làm lỗi 500)
// và L3 (đánh giá thật đầu tiên xóa điểm mẫu "4.5 (90 đánh giá)"). L2 (trang 404) được kiểm khi chạy thật.
public class BugFixL1L3Tests
{
    private static string? Check(string? name = "Nguyễn Văn A", string? phone = "0901234567", string? email = null,
        string? province = "Thành phố Hà Nội", string? ward = "Phường Ba Đình", string? address = "1 Kim Mã") =>
        CheckoutInput.Validate(name, phone, email, province, null, ward, address, null, out _);

    // ---------- L1: kiểm tra thông tin giao hàng ở máy chủ ----------

    [Theory]
    [InlineData(null, "0901234567", "Hà Nội", "Ba Đình", "1 Kim Mã", "họ và tên")]
    [InlineData("   ", "0901234567", "Hà Nội", "Ba Đình", "1 Kim Mã", "họ và tên")]
    [InlineData("A", null, "Hà Nội", "Ba Đình", "1 Kim Mã", "số điện thoại")]
    [InlineData("A", "12345", "Hà Nội", "Ba Đình", "1 Kim Mã", "Số điện thoại không hợp lệ")]
    [InlineData("A", "0901234567", "", "Ba Đình", "1 Kim Mã", "Tỉnh")]
    [InlineData("A", "0901234567", "Hà Nội", null, "1 Kim Mã", "Phường")]
    [InlineData("A", "0901234567", "Hà Nội", "Ba Đình", " ", "địa chỉ cụ thể")]
    public void ThieuHoacSaiThongTin_BiTuChoi(string? name, string? phone, string? province, string? ward, string? address, string expected)
    {
        var error = Check(name, phone, province: province, ward: ward, address: address);
        Assert.NotNull(error);
        Assert.Contains(expected, error);
    }

    [Fact]
    public void EmailSai_BiTuChoi()
    {
        Assert.NotNull(Check(email: "abc@"));
    }

    [Fact]
    public void ThongTinHopLe_DuocChuanHoa()
    {
        var error = CheckoutInput.Validate("  Nguyễn Văn A ", "+84 901.234-567", " ", " Hà Nội ", " ", " Phường Ba Đình ", " 1 Kim Mã ", "  ", out var clean);

        Assert.Null(error);
        Assert.Equal(new CheckoutAddress("Nguyễn Văn A", "0901234567", null, "Hà Nội", null, "Phường Ba Đình", "1 Kim Mã", null), clean);
    }

    [Theory]
    [InlineData("0901 234 567", "0901234567")]
    [InlineData("0901.234.567", "0901234567")]
    [InlineData("+84901234567", "0901234567")]
    [InlineData("02838123456", "02838123456")]
    public void SoDienThoai_ChuanHoa(string input, string expected)
    {
        Assert.Equal(expected, CheckoutInput.NormalizePhone(input));
    }

    [Fact]
    public void DiaChiQuaDai_BiTuChoi()
    {
        Assert.Contains("tối đa", Check(address: new string('x', CheckoutInput.AddressMax + 1)));
    }

    // ---------- L1: lỗi 4xx của service không bị coi là "service tắt" ----------

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Unauthorized)]
    public void Loi4xx_LaTuChoi_KhongChuyenSangDuPhong(HttpStatusCode status)
    {
        var exception = new HttpRequestException("x", null, status);
        Assert.True(ServiceErrors.IsRejected(exception));
        Assert.False(ServiceErrors.IsUnavailable(exception, CancellationToken.None));
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.RequestTimeout)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public void Loi5xx_408_429_LaServiceKhongPhanHoi(HttpStatusCode status)
    {
        var exception = new HttpRequestException("x", null, status);
        Assert.False(ServiceErrors.IsRejected(exception));
        Assert.True(ServiceErrors.IsUnavailable(exception, CancellationToken.None));
    }

    [Fact]
    public void LoiKetNoi_HetGio_JsonHong_LaServiceKhongPhanHoi()
    {
        Assert.True(ServiceErrors.IsUnavailable(new HttpRequestException("connection refused"), CancellationToken.None));
        Assert.True(ServiceErrors.IsUnavailable(new TaskCanceledException(), CancellationToken.None));
        Assert.True(ServiceErrors.IsUnavailable(new JsonException(), CancellationToken.None));
        Assert.False(ServiceErrors.IsUnavailable(new TaskCanceledException(), new CancellationToken(canceled: true)));
    }

    // ---------- L3: cộng dồn điểm đánh giá ----------

    [Fact]
    public void DanhGiaDauTien_KhongXoaDiemMau()
    {
        // Ví dụ trong báo cáo: sản phẩm 39 "4.5 (90 đánh giá)", khách đánh giá 1 sao.
        Assert.Equal((4.46m, 91), ReviewStats.Add(4.50m, 90, 1));
        Assert.Equal((4.51m, 91), ReviewStats.Add(4.50m, 90, 5));
    }

    [Fact]
    public void SuaSoSao_SoLuotGiuNguyen()
    {
        Assert.Equal((4.50m, 91), ReviewStats.Replace(4.46m, 91, 1, 5));
    }

    [Fact]
    public void ChuaCoDanhGia_DanhGiaDauTienLaDiem()
    {
        Assert.Equal((5m, 1), ReviewStats.Add(0m, 0, 5));
        Assert.Equal((3m, 1), ReviewStats.Replace(0m, 0, 5, 3));
    }

    [Fact]
    public void Diem_LuonTrongKhoang0Den5()
    {
        Assert.Equal(5m, ReviewStats.Replace(5m, 1, 1, 5).Average);
        Assert.Equal(0m, ReviewStats.Replace(0.5m, 1, 5, 1).Average);
    }
}
