using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Extensions.Logging.Abstractions;
using YukiGamingStore.Controllers;
using YukiGamingStore.Helpers;
using YukiGamingStore.Integrations.Cart;
using YukiGamingStore.Models;

namespace YukiGamingStore.Tests;

// Trang giỏ hàng báo nguồn dữ liệu trong header X-Cart-Source (scripts/Test-Microservices.ps1 kiểm tra header này):
// CartService qua ApiGateway đã trả lời thì là "ApiGateway" kể cả khi giỏ trống; chỉ khi CartService không phản hồi
// mới là "SessionFallback".
public class CartSourceTests
{
    // CartService "chạy bình thường" và giỏ đang trống.
    private sealed class EmptyCartApiClient : ICartApiClient
    {
        private static Task<CartApiResult> Empty() => Task.FromResult(new CartApiResult { Success = true, Data = new CartStateApiModel() });

        public Task<CartApiResult> GetAsync(string cartKey, CancellationToken cancellationToken) => Empty();
        public Task<CartApiResult> AddItemAsync(string cartKey, long productId, int quantity, string? color,
            CancellationToken cancellationToken) => Empty();
        public Task<CartApiResult> UpdateItemAsync(string cartKey, int itemId, int quantity, CancellationToken cancellationToken) => Empty();
        public Task<CartApiResult> RemoveItemAsync(string cartKey, int itemId, CancellationToken cancellationToken) => Empty();
        public Task<CartApiResult> ApplyCouponAsync(string cartKey, string? code, CancellationToken cancellationToken) => Empty();
        public Task<CartApiResult> RefreshAsync(string cartKey, CancellationToken cancellationToken) => Empty();
        public Task<CartApiResult> ReplaceAsync(string cartKey, IReadOnlyList<CartItem> items, string? couponCode,
            decimal couponDiscount, bool merge, CancellationToken cancellationToken) => Empty();
        public Task<CartApiResult> ClearAsync(string cartKey, CancellationToken cancellationToken) => Empty();
        public Task<CartApiResult> MergeAsync(string cartKey, string fromKey, CancellationToken cancellationToken) => Empty();
    }

    private sealed class MemoryTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }

    private static async Task<(IActionResult Result, HttpContext Http)> OpenCartPage(ICartApiClient cartApi)
    {
        using var database = TestDatabase.InMemory();
        var http = new DefaultHttpContext { Session = new TestSession() };
        var controller = new GioHangController(database.Storefront(), cartApi, null!, NullLogger<GioHangController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = http },
            TempData = new TempDataDictionary(http, new MemoryTempDataProvider())
        };
        return (await controller.Index(CancellationToken.None), http);
    }

    [Fact]
    public async Task GioTrong_CartServiceTraLoi_NguonLaApiGateway()
    {
        var http = new DefaultHttpContext { Session = new TestSession() };
        using var database = TestDatabase.InMemory();

        var result = await CartSync.RefreshAsync(http, new EmptyCartApiClient(), database.Storefront(), NullLogger.Instance, CancellationToken.None);

        Assert.Equal(CartSync.SourceApiGateway, result.Source);
        Assert.Empty(result.Items);
        Assert.NotNull(result.Totals);
    }

    [Fact]
    public async Task TrangGioHang_GioTrong_HeaderApiGateway_VaHienGioTrong()
    {
        var (result, http) = await OpenCartPage(new EmptyCartApiClient());

        Assert.Equal("ApiGateway", http.Response.Headers["X-Cart-Source"].ToString());
        var view = Assert.IsType<ViewResult>(result);
        Assert.Equal("Cart", view.ViewName);
        Assert.Empty(Assert.IsType<List<CartItem>>(view.Model));
        Assert.Equal(0L, (long)view.ViewData["TongTien"]!);
    }

    [Fact]
    public async Task TrangGioHang_CartServiceTat_HeaderSessionFallback()
    {
        var (_, http) = await OpenCartPage(new UnavailableCartApiClient());

        Assert.Equal("SessionFallback", http.Response.Headers["X-Cart-Source"].ToString());
    }

    // CartService và CatalogService cùng tắt: giữ nguyên giỏ trong session (không xóa món nào vì không kiểm tra được),
    // báo khách giá/tồn kho chưa được cập nhật. WebMvc không đọc thẳng bảng sản phẩm.
    [Fact]
    public async Task CartVaCatalogDeuTat_GiuNguyenGio_VaBaoKhach()
    {
        var http = new DefaultHttpContext { Session = new TestSession() };
        CartHelper.SaveCart(http.Session, new List<CartItem>
        {
            new() { Id = 1, SanPhamId = 5, Ten = "Chuot", Gia = 100_000m, SoLuong = 2 },
        });

        var result = await CartSync.RefreshAsync(http, new UnavailableCartApiClient(), new UnavailableStorefrontApiClient(),
            NullLogger.Instance, CancellationToken.None);

        Assert.Equal(CartSync.SourceSessionFallback, result.Source);
        Assert.Equal(2, Assert.Single(result.Items).SoLuong);
        Assert.NotEmpty(result.Notices);
    }
}
