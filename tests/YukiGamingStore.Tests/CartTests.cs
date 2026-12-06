using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using YukiGamingStore.Helpers;
using YukiGamingStore.Models;
using YukiGamingStore.Shared;

namespace YukiGamingStore.Tests;

// Kiểm thử logic giỏ hàng của WebMvc: tính tổng tiền, miễn phí vận chuyển từ 500.000đ, chặn vượt tồn kho.
public class CartTests
{
    private static CartItem Item(long productId, decimal price, int quantity, string? color = null) =>
        new() { Id = (int)productId, SanPhamId = productId, Ten = $"SP {productId}", Gia = price, SoLuong = quantity, MauSac = color };

    // CartHelper.Totals trả về object ẩn danh (tam_tinh, phi_ship, giam_gia, tong_tien) cho JavaScript,
    // nên đọc bằng reflection.
    private static long Read(object totals, string name) =>
        (long)totals.GetType().GetProperty(name)!.GetValue(totals)!;

    // ---------- 1. Tính tổng tiền ----------

    [Fact]
    public void ThanhTien_BangDonGiaNhanSoLuong()
    {
        Assert.Equal(450_000m, Item(1, 150_000m, 3).ThanhTien);
    }

    [Fact]
    public void Totals_CongDungTamTinh_PhiShip_VaTongTien()
    {
        var session = new TestSession();
        var items = new List<CartItem> { Item(1, 150_000m, 2), Item(2, 100_000m, 1) };

        var totals = CartHelper.Totals(session, items);

        Assert.Equal(400_000, Read(totals, "tam_tinh"));
        Assert.Equal(30_000, Read(totals, "phi_ship"));
        Assert.Equal(0, Read(totals, "giam_gia"));
        Assert.Equal(430_000, Read(totals, "tong_tien"));
    }

    [Fact]
    public void Totals_TruMaGiamGia_KhoiTongTien()
    {
        var session = new TestSession();
        CartHelper.SetCoupon(session, "GIAM50K", 50_000m);
        var items = new List<CartItem> { Item(1, 300_000m, 2) };

        var totals = CartHelper.Totals(session, items);

        Assert.Equal(600_000, Read(totals, "tam_tinh"));
        Assert.Equal(0, Read(totals, "phi_ship"));
        Assert.Equal(50_000, Read(totals, "giam_gia"));
        Assert.Equal(550_000, Read(totals, "tong_tien"));
    }

    [Fact]
    public void Totals_GiamGiaKhongVuotQuaTamTinh()
    {
        var session = new TestSession();
        CartHelper.SetCoupon(session, "SALE", 200_000m);
        var items = new List<CartItem> { Item(1, 100_000m, 1) };

        var totals = CartHelper.Totals(session, items);

        Assert.Equal(100_000, Read(totals, "giam_gia"));
        Assert.Equal(30_000, Read(totals, "tong_tien")); // chỉ còn phí ship, không bao giờ âm
    }

    [Fact]
    public void Totals_GioRong_TatCaBangKhong()
    {
        var totals = CartHelper.Totals(new TestSession(), new List<CartItem>());

        Assert.Equal(0, Read(totals, "tam_tinh"));
        Assert.Equal(0, Read(totals, "phi_ship"));
        Assert.Equal(0, Read(totals, "tong_tien"));
    }

    [Fact]
    public void Totals_DocGioTuSession_KhiKhongTruyenDanhSach()
    {
        var session = new TestSession();
        CartHelper.SaveCart(session, new List<CartItem> { Item(1, 250_000m, 1) });

        var totals = CartHelper.Totals(session);

        Assert.Equal(250_000, Read(totals, "tam_tinh"));
        Assert.Equal(280_000, Read(totals, "tong_tien"));
    }

    // ---------- 2. Miễn phí vận chuyển từ 500.000đ ----------

    [Theory]
    [InlineData(100_000, 30_000)]
    [InlineData(499_999, 30_000)]   // sát ngưỡng: vẫn tính phí
    [InlineData(500_000, 0)]        // đúng ngưỡng: miễn phí
    [InlineData(500_001, 0)]
    [InlineData(2_000_000, 0)]
    [InlineData(0, 0)]              // giỏ rỗng không tính phí
    public void PhiShipTieuChuan_MienPhiTu500k(long subtotal, long expectedFee)
    {
        Assert.Equal(expectedFee, CartHelper.StandardShippingFee(subtotal));
        Assert.Equal(expectedFee, ShippingRules.Standard(subtotal));
    }

    [Fact]
    public void Totals_DonTu500k_KhongCongPhiShip()
    {
        var items = new List<CartItem> { Item(1, 250_000m, 2) }; // đúng 500.000đ

        var totals = CartHelper.Totals(new TestSession(), items);

        Assert.Equal(0, Read(totals, "phi_ship"));
        Assert.Equal(500_000, Read(totals, "tong_tien"));
    }

    [Fact]
    public void MienPhiShip_TinhTrenTamTinhTruocGiamGia()
    {
        // 520.000đ - mã 50.000đ = 470.000đ nhưng vẫn miễn phí ship vì ngưỡng xét trên tạm tính.
        var session = new TestSession();
        CartHelper.SetCoupon(session, "GIAM50K", 50_000m);

        var totals = CartHelper.Totals(session, new List<CartItem> { Item(1, 520_000m, 1) });

        Assert.Equal(0, Read(totals, "phi_ship"));
        Assert.Equal(470_000, Read(totals, "tong_tien"));
    }

    [Theory]
    [InlineData(40_000, 300_000, 40_000)]  // chọn giao nhanh: 40.000đ
    [InlineData(40_000, 900_000, 40_000)]  // giao nhanh không được miễn phí
    [InlineData(30_000, 300_000, 30_000)]
    [InlineData(0, 300_000, 30_000)]       // client gửi phí 0 cho đơn dưới ngưỡng -> server tính lại 30.000đ
    [InlineData(-50_000, 300_000, 30_000)] // phí âm bị sửa tay -> bỏ qua
    [InlineData(1, 300_000, 30_000)]
    [InlineData(30_000, 600_000, 0)]       // đơn từ 500.000đ -> miễn phí dù client gửi 30.000đ
    public void PhiShip_ServerTinhLai_KhongTinGiaTriTuTrinhDuyet(long requested, long subtotal, long expected)
    {
        Assert.Equal(expected, ShippingRules.Resolve(requested, subtotal));
    }

    // ---------- 3. Chặn vượt số lượng tồn kho ----------
    // Gọi CartSync.RefreshAsync thật của WebMvc. CartService giả lập bị tắt nên WebMvc dùng nhánh dự phòng
    // đọc tồn kho từ database (SQLite tạm), đúng luật "không cho số lượng trong giỏ vượt tồn kho".

    private static async Task<CartSync.Result> RefreshAsync(TestDatabase database, List<CartItem> cart)
    {
        var http = new DefaultHttpContext { Session = new TestSession() };
        CartHelper.SaveCart(http.Session, cart);
        await using var db = database.CreateContext();
        return await CartSync.RefreshAsync(http, new UnavailableCartApiClient(), db, NullLogger.Instance, CancellationToken.None);
    }

    [Fact]
    public async Task SoLuongTrongGio_VuotTonKho_BiGiamVeDungTonKho()
    {
        using var database = TestDatabase.InMemory();
        var id = database.SeedProduct("Chuot Gaming", 500_000m, stock: 3);

        var result = await RefreshAsync(database, new List<CartItem> { Item(id, 500_000m, 5) });

        Assert.Equal("DatabaseFallback", result.Source);
        var line = Assert.Single(result.Items);
        Assert.Equal(3, line.SoLuong);
        Assert.Contains(result.Notices, n => n.Contains("chỉ còn 3"));
    }

    [Fact]
    public async Task SanPhamHetHang_BiBoKhoiGio()
    {
        using var database = TestDatabase.InMemory();
        var id = database.SeedProduct("Ban Phim", 900_000m, stock: 0);

        var result = await RefreshAsync(database, new List<CartItem> { Item(id, 900_000m, 1) });

        Assert.Empty(result.Items);
        Assert.Contains(result.Notices, n => n.Contains("hết hàng"));
    }

    [Fact]
    public async Task HaiMauCungSanPham_DungChungTonKho_TongKhongVuotTon()
    {
        // Tồn sản phẩm là trần chung của mọi màu: sản phẩm còn 5 cái, giỏ có Đen 3 + Trắng 4 = 7 > 5 (mỗi màu tự còn đủ).
        using var database = TestDatabase.InMemory();
        var id = database.SeedProduct("Tai Nghe", 700_000m, stock: 5, ("Đen", 0m), ("Trắng", 0m));
        var cart = new List<CartItem>
        {
            new() { Id = 1, SanPhamId = id, Ten = "Tai Nghe", Gia = 700_000m, SoLuong = 3, MauSac = "Đen" },
            new() { Id = 2, SanPhamId = id, Ten = "Tai Nghe", Gia = 700_000m, SoLuong = 4, MauSac = "Trắng" },
        };

        var result = await RefreshAsync(database, cart);

        Assert.Equal(2, result.Items.Count);
        Assert.Equal(3, result.Items[0].SoLuong);
        Assert.Equal(2, result.Items[1].SoLuong);
        Assert.Equal(5, result.Items.Sum(i => i.SoLuong));
    }

    [Fact]
    public async Task SoLuongTrongPhamViTonKho_GiuNguyen()
    {
        using var database = TestDatabase.InMemory();
        var id = database.SeedProduct("Lot Chuot", 200_000m, stock: 10);

        var result = await RefreshAsync(database, new List<CartItem> { Item(id, 200_000m, 2) });

        Assert.Equal(2, Assert.Single(result.Items).SoLuong);
        Assert.DoesNotContain(result.Notices, n => n.Contains("chỉ còn") || n.Contains("hết hàng"));
    }

    [Fact]
    public async Task GioSauKhiDongBo_DuocLuuLaiVaoSession()
    {
        using var database = TestDatabase.InMemory();
        var id = database.SeedProduct("Ghe Gaming", 3_000_000m, stock: 1);
        var http = new DefaultHttpContext { Session = new TestSession() };
        CartHelper.SaveCart(http.Session, new List<CartItem> { Item(id, 3_000_000m, 4) });

        await using (var db = database.CreateContext())
            await CartSync.RefreshAsync(http, new UnavailableCartApiClient(), db, NullLogger.Instance, CancellationToken.None);

        Assert.Equal(1, CartHelper.Count(http.Session));
    }
}
