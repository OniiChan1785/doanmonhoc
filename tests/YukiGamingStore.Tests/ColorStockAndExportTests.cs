using System.Text;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using YukiGamingStore.Helpers;
using YukiGamingStore.Models;
using YukiGamingStore.Shared;

namespace YukiGamingStore.Tests;

// Tồn kho theo màu (Shared/ColorStockRules.cs, Helpers/ColorStock.cs), xuất Excel và hóa đơn PDF.
public class ColorStockAndExportTests
{
    // ---------- Quy tắc chung ----------

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(5, true)]
    public void ChiSanPhamTu2Mau_MoiGiuTonTheoMau(int activeColors, bool tracked) =>
        Assert.Equal(tracked, ColorStockRules.IsTracked(activeColors));

    [Fact]
    public void MauMacDinh_LaMauDauTienConHang()
    {
        Assert.Equal(0, ColorStockRules.DefaultIndex(new[] { 3, 0, 5 }));
        Assert.Equal(1, ColorStockRules.DefaultIndex(new[] { 0, 2, 5 }));
        Assert.Equal(0, ColorStockRules.DefaultIndex(new[] { 0, 0 })); // hết cả: màu đầu (giỏ sẽ báo hết hàng)
    }

    [Fact]
    public void ChonNhanh_KhongChonMau_LayMauConHang()
    {
        var product = new SanPham { Ten = "Chuột", GiaBan = 1_000_000m };
        product.BienThes.Add(new BienTheSanPham { Id = 1, TenBienThe = "Đen", SoLuongTon = 0, IsActive = true });
        product.BienThes.Add(new BienTheSanPham { Id = 2, TenBienThe = "Trắng", GiaChenhLech = 50_000m, SoLuongTon = 4, IsActive = true });

        var choice = VariantPricing.Resolve(product, null);

        Assert.True(choice.Ok);
        Assert.Equal("Trắng", choice.MauSac);
        Assert.Equal(1_050_000m, choice.Gia);
    }

    // ---------- Giỏ hàng (nhánh dự phòng đọc database) ----------

    private static async Task<CartSync.Result> RefreshAsync(TestDatabase database, List<CartItem> cart)
    {
        var http = new DefaultHttpContext { Session = new TestSession() };
        CartHelper.SaveCart(http.Session, cart);
        await using var db = database.CreateContext();
        return await CartSync.RefreshAsync(http, new UnavailableCartApiClient(), db, NullLogger.Instance, CancellationToken.None);
    }

    [Fact]
    public async Task GioHang_SoLuongMotMauVuotTonCuaMau_BiGiamVeTonCuaMau()
    {
        using var database = TestDatabase.InMemory();
        var id = database.SeedProduct("Tai Nghe", 700_000m, stock: 10, ("Đen", 0m), ("Trắng", 0m));
        database.SetColorStock(id, "Đen", 2);
        database.SetColorStock(id, "Trắng", 8);

        var result = await RefreshAsync(database, new List<CartItem>
        {
            new() { Id = 1, SanPhamId = id, Ten = "Tai Nghe", Gia = 700_000m, SoLuong = 5, MauSac = "Đen" },
        });

        Assert.Equal(2, Assert.Single(result.Items).SoLuong);
        Assert.Contains(result.Notices, n => n.Contains("màu Đen") && n.Contains("chỉ còn 2"));
    }

    [Fact]
    public async Task GioHang_MauHetHang_BiBoKhoiGio_MauKhacGiuNguyen()
    {
        using var database = TestDatabase.InMemory();
        var id = database.SeedProduct("Tai Nghe", 700_000m, stock: 6, ("Đen", 0m), ("Trắng", 0m));
        database.SetColorStock(id, "Đen", 0);
        database.SetColorStock(id, "Trắng", 6);

        var result = await RefreshAsync(database, new List<CartItem>
        {
            new() { Id = 1, SanPhamId = id, Ten = "Tai Nghe", Gia = 700_000m, SoLuong = 1, MauSac = "Đen" },
            new() { Id = 2, SanPhamId = id, Ten = "Tai Nghe", Gia = 700_000m, SoLuong = 2, MauSac = "Trắng" },
        });

        var line = Assert.Single(result.Items);
        Assert.Equal("Trắng", line.MauSac);
        Assert.Equal(2, line.SoLuong);
        Assert.Contains(result.Notices, n => n.Contains("màu Đen đã hết hàng"));
    }

    [Fact]
    public void KiemTraGio_BaoLoiKhiVuotTonCuaMau()
    {
        var product = new SanPham { Ten = "Bàn phím", GiaBan = 1m };
        product.BienThes.Add(new BienTheSanPham { Id = 1, TenBienThe = "Đen", SoLuongTon = 3, IsActive = true });
        product.BienThes.Add(new BienTheSanPham { Id = 2, TenBienThe = "Trắng", SoLuongTon = 0, IsActive = true });

        Assert.Null(ColorStock.CartError(product, "Đen", 3));
        Assert.Contains("Chỉ còn 3", ColorStock.CartError(product, "đen", 4)); // không phân biệt hoa thường
        Assert.Contains("đã hết hàng", ColorStock.CartError(product, "Trắng", 1));
    }

    [Fact]
    public void SanPhamMotMau_KhongKiemTonTheoMau()
    {
        var product = new SanPham { Ten = "Lót chuột", GiaBan = 1m };
        product.BienThes.Add(new BienTheSanPham { Id = 1, TenBienThe = "Đen", SoLuongTon = 0, IsActive = true });

        Assert.Null(ColorStock.CartError(product, "Đen", 50)); // 0-1 màu: chỉ dùng tồn của sản phẩm
    }

    // ---------- Trừ / hoàn tồn của màu ----------

    [Fact]
    public async Task DatHang_TruTonCuaMau_KhongDuThiTuChoi()
    {
        using var database = TestDatabase.InMemory();
        var id = database.SeedProduct("Chuột", 500_000m, stock: 5, ("Đen", 0m), ("Trắng", 0m));
        database.SetColorStock(id, "Đen", 2);
        database.SetColorStock(id, "Trắng", 3);
        await using var db = database.CreateContext();

        Assert.True(await ColorStock.TryReserveAsync(db, id, "Đen", 2));
        Assert.False(await ColorStock.TryReserveAsync(db, id, "Đen", 1));   // hết màu Đen
        Assert.False(await ColorStock.TryReserveAsync(db, id, "Xanh", 1));  // màu không tồn tại
        Assert.Equal(0, database.ColorStockOf(id, "Đen"));
        Assert.Equal(3, database.ColorStockOf(id, "Trắng"));
    }

    [Fact]
    public async Task HuyDon_HoanLaiCaTonSanPhamLanTonCuaMau()
    {
        using var database = TestDatabase.InMemory();
        var id = database.SeedProduct("Chuột", 500_000m, stock: 3, ("Đen", 0m), ("Trắng", 0m));
        database.SetColorStock(id, "Đen", 1);
        database.SetColorStock(id, "Trắng", 2);
        await using var db = database.CreateContext();

        await OrderStock.ReleaseAsync(db, new[]
        {
            new ChiTietDonHang { SanPhamId = id, MauSac = "Đen", SoLuong = 2 },
        });

        Assert.Equal(3, database.ColorStockOf(id, "Đen"));
        Assert.Equal(2, database.ColorStockOf(id, "Trắng"));
        Assert.Equal(5, (await db.SanPhams.AsNoTracking().SingleAsync(p => p.Id == id)).SoLuongTon);
    }

    // ---------- Excel và PDF ----------

    private static DonHang SampleOrder() => new()
    {
        Id = 7, MaDonHang = "SKT20261206001", TenNguoiNhan = "=HYPERLINK(\"x\")", SdtNguoiNhan = "0900000000",
        DiaChiGiaoHang = "12 Lê Lợi", PhuongXa = "Phường Bến Thành", TinhThanh = "TP. Hồ Chí Minh",
        TamTinh = 1_400_000m, PhiShip = 0m, GiamGia = 100_000m, TongTien = 1_300_000m,
        PhuongThucThanhToan = "cod", TrangThaiThanhToan = "chua_thanh_toan", TrangThaiDonHang = "da_giao",
        CreatedAt = new DateTime(2026, 12, 6, 10, 30, 0),
        ChiTiets = new List<ChiTietDonHang>
        {
            new() { Id = 1, TenSanPham = "Chuột Gaming Đen", MauSac = "Đen", SoLuong = 2, DonGia = 700_000m, ThanhTien = 1_400_000m },
        },
    };

    [Fact]
    public void ExcelDonHang_DungCotVaSoLieu_ChuKhongThanhCongThuc()
    {
        var bytes = ExcelExport.Orders(new[] { SampleOrder() }, "Danh sách đơn hàng");

        using var book = new XLWorkbook(new MemoryStream(bytes));
        var sheet = book.Worksheet("Don hang");
        Assert.Equal("Mã đơn", sheet.Cell(3, 1).GetString());
        Assert.Equal("SKT20261206001", sheet.Cell(4, 1).GetString());
        Assert.Equal(1_300_000m, sheet.Cell(4, 11).GetValue<decimal>());
        Assert.False(sheet.Cell(4, 3).HasFormula); // tên khách bắt đầu bằng "=" vẫn chỉ là chữ
        Assert.Equal("Đen", book.Worksheet("Chi tiet").Cell(4, 4).GetString());
    }

    [Fact]
    public void ExcelDoanhThu_Du12ThangVaDongCaNam()
    {
        var bytes = ExcelExport.Revenue(2026, new[] { SampleOrder() });

        using var book = new XLWorkbook(new MemoryStream(bytes));
        var sheet = book.Worksheet("Doanh thu 2026");
        Assert.Equal("Tháng 12", sheet.Cell(15, 1).GetString());
        Assert.Equal(1_300_000m, sheet.Cell(15, 3).GetValue<decimal>());
        Assert.Equal("Cả năm", sheet.Cell(16, 1).GetString());
        Assert.Equal(1, sheet.Cell(16, 2).GetValue<int>());
    }

    [Fact]
    public void HoaDonPdf_TaoDuocFilePdf()
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;

        var bytes = InvoicePdf.Build(SampleOrder(), logoPath: null);

        Assert.True(bytes.Length > 1000);
        Assert.Equal("%PDF", Encoding.ASCII.GetString(bytes, 0, 4));
        Assert.Equal("hoa-don-SKT20261206001.pdf", InvoicePdf.FileName(SampleOrder()));
    }
}
