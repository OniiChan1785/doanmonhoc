using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using YukiGamingStore.Controllers;
using YukiGamingStore.Helpers;
using YukiGamingStore.Integrations.Catalog;
using YukiGamingStore.Models;
using YukiGamingStore.Shared;
using YukiGamingStore.Web.Models;

namespace YukiGamingStore.Tests;

// Giá theo màu (giá bán + phụ thu): chặn giá ≤ 0 (P0) và lọc/hiển thị giá theo màu (P1-2), rà soát 24/11/2026.
public class VariantPriceTests
{
    private static SanPham Product(decimal price, params (string Color, decimal Extra, bool Active)[] variants)
    {
        var product = new SanPham { Id = 1, Ten = "SP thử", GiaBan = price, IsActive = true };
        long id = 1;
        foreach (var (color, extra, active) in variants)
            product.BienThes.Add(new BienTheSanPham { Id = id++, TenBienThe = color, GiaChenhLech = extra, IsActive = active });
        return product;
    }

    // ---------- Khoảng giá mua được (Shared/VariantPriceRules) ----------

    [Fact]
    public void Range_KhongCoMau_LaGiaBan()
    {
        Assert.Equal((1_200_000m, 1_200_000m), VariantPriceRules.Range(1_200_000m, []));
    }

    [Fact]
    public void Range_TuHaiMau_LayGiaCacMau_KhongTinhGiaGocRieng()
    {
        // Gốc 1,2 triệu; Đen +100k, Trắng -300k: khách chỉ mua được 1,3 triệu hoặc 900k.
        Assert.Equal((900_000m, 1_300_000m), VariantPriceRules.Range(1_200_000m, [100_000m, -300_000m]));
    }

    [Theory]
    [InlineData(-300_000, 900_000, 1_200_000)]
    [InlineData(200_000, 1_200_000, 1_400_000)]
    public void Range_MotMau_GomCaGiaGocVaGiaMau(long extra, long low, long high)
    {
        // 1 màu: nút "Chọn nhanh" không gửi màu nên tính giá gốc; trang chi tiết chọn màu thì tính giá màu.
        Assert.Equal(((decimal)low, (decimal)high), VariantPriceRules.Range(1_200_000m, [extra]));
    }

    [Fact]
    public void CardPrice_CacMauKhacGia_HienTu()
    {
        var product = Product(1_200_000m, ("Đen", 0, true), ("Trắng", -300_000m, true));
        Assert.Equal("Từ 900.000đ", product.CardPrice());
        Assert.Equal(900_000m, product.PriceRange().Low);
    }

    [Fact]
    public void CardPrice_MauDangTat_KhongTinh()
    {
        var product = Product(1_200_000m, ("Đen", 0, true), ("Trắng", -300_000m, false));
        Assert.Equal("1.200.000đ", product.CardPrice());
    }

    [Fact]
    public void CardPrice_UuTienSoCatalogServiceGuiSang()
    {
        var product = Product(1_200_000m);
        product.GiaTu = 900_000m;
        product.GiaDen = 1_300_000m;
        Assert.Equal("Từ 900.000đ", product.CardPrice());
    }

    // ---------- Chặn giá màu ≤ 0 (Helpers/VariantPricing, nhánh dự phòng giỏ hàng/đặt hàng) ----------

    [Theory]
    [InlineData(-100_000)]
    [InlineData(-200_000)]
    public void Resolve_GiaSauPhuThuKhongDuong_BiTuChoi(long extra)
    {
        var product = Product(100_000m, ("Đen", 0, true), ("Trắng", extra, true));

        var choice = VariantPricing.Resolve(product, "Trắng");

        Assert.False(choice.Ok);
        Assert.Contains("giá không hợp lệ", choice.Error);
    }

    [Fact]
    public void Resolve_GiaSauPhuThuDuong_VanBanDuoc()
    {
        var product = Product(100_000m, ("Đen", 0, true), ("Trắng", -99_000m, true));

        var choice = VariantPricing.Resolve(product, "Trắng");

        Assert.True(choice.Ok);
        Assert.Equal(1_000m, choice.Gia);
    }

    [Fact]
    public void Resolve_GiaBanBang0_KhongMau_BiTuChoi()
    {
        Assert.False(VariantPricing.Resolve(Product(0m), null).Ok);
    }

    // ---------- Lọc giá theo màu ở nhánh dự phòng /products (đọc thẳng DB, ở đây là SQLite tạm) ----------

    private static async Task<List<string>> FilterAsync(TestDatabase database, long? min, long? max)
    {
        using var db = database.CreateContext();
        var controller = new ProductsController(db, new UnavailableCatalogApiClient(), NullLogger<ProductsController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

        var result = await controller.Index(null, null, null, min, max, null, null);

        var view = Assert.IsType<ViewResult>(result);
        Assert.Equal("DatabaseFallback", controller.Response.Headers["X-Catalog-Source"].ToString());
        return Assert.IsType<ProductListViewModel>(view.Model).Products.Items.Select(p => p.Ten).OrderBy(n => n).ToList();
    }

    [Fact]
    public async Task LocGia_TimThayMauReHon_KhiGiaGocNamNgoaiKhoang()
    {
        using var database = TestDatabase.InMemory();
        database.SeedProduct("Ban phim A", 1_200_000m, 5, ("Den", 0m), ("Trang", -300_000m));
        database.SeedProduct("Ban phim B", 2_000_000m, 5);
        database.SeedProduct("Ban phim C", 800_000m, 5);

        // Ví dụ trong báo cáo rà soát: gốc 1,2 triệu, màu trắng 900k, lọc 500k–1 triệu.
        Assert.Equal(["Ban phim A", "Ban phim C"], await FilterAsync(database, 500_000, 1_000_000));
    }

    [Fact]
    public async Task LocGia_KhongTraVeSanPham_KhiKhongMauNaoTrongKhoang()
    {
        using var database = TestDatabase.InMemory();
        // Từ 2 màu: giá gốc 1,2 triệu không tự đứng một mình, các màu là 1,4 và 1,5 triệu.
        database.SeedProduct("Ban phim A", 1_200_000m, 5, ("Den", 200_000m), ("Trang", 300_000m));

        Assert.Empty(await FilterAsync(database, 1_000_000, 1_300_000));
        Assert.Equal(["Ban phim A"], await FilterAsync(database, 1_450_000, null));
    }

    [Fact]
    public async Task LocGia_ChiCoGiaToiDa_VanDung()
    {
        using var database = TestDatabase.InMemory();
        database.SeedProduct("Chuot A", 500_000m, 5);
        database.SeedProduct("Chuot B", 900_000m, 5);

        Assert.Equal(["Chuot A"], await FilterAsync(database, null, 600_000));
    }
}

// CatalogService "không phản hồi": WebMvc /products đi vào nhánh đọc thẳng database.
public sealed class UnavailableCatalogApiClient : ICatalogApiClient
{
    private static Exception Down() => new HttpRequestException("CatalogService unavailable (test)");

    public Task<PagedCatalogResponse<ProductApiItem>> GetProductsAsync(CatalogQuery query, CancellationToken cancellationToken) => throw Down();
    public Task<ProductApiDetail?> GetProductAsync(string slug, CancellationToken cancellationToken) => throw Down();
    public Task<PagedCatalogResponse<SecondHandProductApiItem>> GetSecondHandProductsAsync(CatalogQuery query, CancellationToken cancellationToken) => throw Down();
    public Task<SecondHandPageApiResponse> GetSecondHandPageAsync(CatalogQuery query, CancellationToken cancellationToken) => throw Down();
    public Task<SecondHandProductApiDetail?> GetSecondHandProductAsync(string slug, CancellationToken cancellationToken) => throw Down();
    public Task<IReadOnlyList<CategoryApiItem>> GetCategoriesAsync(CancellationToken cancellationToken) => throw Down();
    public Task<IReadOnlyList<BrandApiItem>> GetBrandsAsync(CancellationToken cancellationToken) => throw Down();
}
