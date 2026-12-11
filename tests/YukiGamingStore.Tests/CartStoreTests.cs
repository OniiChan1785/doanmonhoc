using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using YukiGamingStore.Helpers;
using YukiGamingStore.Integrations.Cart;
using YukiGamingStore.Models;

namespace YukiGamingStore.Tests;

// Giỏ hàng lưu ở CartService, session của WebMvc chỉ giữ bản sao (Helpers/CartStore.cs).
// CartService giả lập trong bộ nhớ: có thể "tắt" để thử nhánh dự phòng.
public class CartStoreTests
{
    private const string GuestToken = "0123456789abcdef0123456789abcdef";

    [Fact]
    public async Task KhachThemHangRoiDangNhap_GioKhachDuocGopVaoGioTaiKhoan()
    {
        var api = new FakeCartApi();
        api.Carts["g-" + GuestToken] = new() { Item(1, 10, 2) };
        api.Carts["u-5"] = new() { Item(1, 20, 1) };
        var session = new TestSession();

        var guest = Http(session, userId: null);
        await CartStore.SyncAsync(guest, api, CancellationToken.None);
        Assert.Equal(2, CartHelper.Count(session));

        var user = Http(session, userId: 5);
        await CartStore.SyncAsync(user, api, CancellationToken.None);

        Assert.Contains("merge u-5 <- g-" + GuestToken, api.Calls);
        Assert.False(api.Carts.ContainsKey("g-" + GuestToken));
        Assert.Equal(3, CartHelper.Count(session));
        Assert.Equal(new long[] { 20, 10 }, CartHelper.GetCart(session).Select(i => i.SanPhamId));
    }

    [Fact]
    public async Task SuaGioLucCartServiceTat_ChayLaiThiGhiDeBanDaLuu()
    {
        var api = new FakeCartApi();
        api.Carts["u-5"] = new() { Item(1, 20, 1) };
        var session = new TestSession();
        await CartStore.SyncAsync(Http(session, 5), api, CancellationToken.None);

        // CartService tắt: khách đổi số lượng trên bản sao.
        api.Down = true;
        var items = CartHelper.GetCart(session);
        items[0].SoLuong = 4;
        CartHelper.SaveCart(session, items);
        CartStore.MarkDirty(Http(session, 5));
        await Assert.ThrowsAsync<HttpRequestException>(() => CartStore.SyncAsync(Http(session, 5), api, CancellationToken.None));

        api.Down = false;
        await CartStore.SyncAsync(Http(session, 5), api, CancellationToken.None);

        Assert.Contains("replace u-5 merge=False", api.Calls);
        Assert.Equal(4, api.Carts["u-5"].Single().SoLuong);
    }

    [Fact]
    public async Task ChuaLayDuocGioDaLuuMaDaThemHang_ChayLaiThiCongThemKhongLamMatHang()
    {
        var api = new FakeCartApi { Down = true };
        api.Carts["u-5"] = new() { Item(1, 20, 1) };
        var session = new TestSession();

        // Phiên mới, CartService tắt ngay từ đầu: thêm hàng ở bản dự phòng.
        CartHelper.SaveCart(session, new List<CartItem> { Item(1, 30, 1) });
        CartStore.MarkDirty(Http(session, 5));

        api.Down = false;
        await CartStore.SyncAsync(Http(session, 5), api, CancellationToken.None);

        Assert.Contains("replace u-5 merge=True", api.Calls);
        Assert.Equal(new long[] { 20, 30 }, api.Carts["u-5"].Select(i => i.SanPhamId));
    }

    [Fact]
    public async Task DatHangXongLucCartServiceTat_ChayLaiThiGioDaLuuDuocXoa()
    {
        var api = new FakeCartApi();
        api.Carts["u-5"] = new() { Item(1, 20, 1) };
        var session = new TestSession();
        await CartStore.SyncAsync(Http(session, 5), api, CancellationToken.None);

        api.Down = true;
        await CartStore.ClearAsync(Http(session, 5), api, NullLogger.Instance, CancellationToken.None);
        Assert.Equal(0, CartHelper.Count(session));
        Assert.Single(api.Carts["u-5"]);

        api.Down = false;
        var items = await CartStore.LoadAsync(Http(session, 5), api, NullLogger.Instance, CancellationToken.None);

        Assert.Empty(items);
        Assert.Empty(api.Carts["u-5"]);
    }

    [Fact]
    public async Task CartServiceTat_NganKeoVanHienBanSao()
    {
        var api = new FakeCartApi();
        api.Carts["u-5"] = new() { Item(1, 20, 3) };
        var session = new TestSession();
        await CartStore.SyncAsync(Http(session, 5), api, CancellationToken.None);

        api.Down = true;
        var items = await CartStore.LoadAsync(Http(session, 5), api, NullLogger.Instance, CancellationToken.None);

        Assert.Equal(3, items.Sum(i => i.SoLuong));
    }

    [Fact]
    public void KhachMoi_DuocCapMaGioNgauNhienTrongCookie()
    {
        var http = new DefaultHttpContext { Session = new TestSession() };

        var key = CartStore.Key(http);

        Assert.Matches("^g-[0-9a-f]{32}$", key);
        Assert.Equal(key, CartStore.Key(http));
        Assert.Contains(CartStore.GuestCookie + "=" + key[2..], http.Response.Headers.SetCookie.ToString());
    }

    private static DefaultHttpContext Http(ISession session, long? userId)
    {
        var http = new DefaultHttpContext { Session = session };
        http.Request.Headers.Cookie = CartStore.GuestCookie + "=" + GuestToken;
        if (userId is not null)
            http.User = new ClaimsPrincipal(new ClaimsIdentity(
                new[] { new Claim(ClaimTypes.NameIdentifier, userId.Value.ToString()) }, "test"));
        return http;
    }

    private static CartItem Item(int id, long productId, int quantity) => new()
    {
        Id = id, SanPhamId = productId, Ten = $"SP {productId}", Slug = $"sp-{productId}", Gia = 100_000m, SoLuong = quantity
    };

    private sealed class FakeCartApi : ICartApiClient
    {
        public Dictionary<string, List<CartItem>> Carts { get; } = new();
        public List<string> Calls { get; } = new();
        public bool Down { get; set; }

        public Task<CartApiResult> GetAsync(string cartKey, CancellationToken cancellationToken) => Run(() => State(cartKey));

        public Task<CartApiResult> ReplaceAsync(string cartKey, IReadOnlyList<CartItem> items, string? couponCode,
            decimal couponDiscount, bool merge, CancellationToken cancellationToken) => Run(() =>
        {
            Calls.Add($"replace {cartKey} merge={merge}");
            Carts[cartKey] = merge ? Combine(Carts.GetValueOrDefault(cartKey), items) : items.ToList();
            return State(cartKey);
        });

        public Task<CartApiResult> MergeAsync(string cartKey, string fromKey, CancellationToken cancellationToken) => Run(() =>
        {
            Calls.Add($"merge {cartKey} <- {fromKey}");
            if (Carts.Remove(fromKey, out var guest))
                Carts[cartKey] = Combine(Carts.GetValueOrDefault(cartKey), guest);
            return State(cartKey);
        });

        public Task<CartApiResult> ClearAsync(string cartKey, CancellationToken cancellationToken) =>
            Run(() => { Carts[cartKey] = new(); return State(cartKey); });

        public Task<CartApiResult> AddItemAsync(string cartKey, long productId, int quantity, string? color, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<CartApiResult> UpdateItemAsync(string cartKey, int itemId, int quantity, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<CartApiResult> RemoveItemAsync(string cartKey, int itemId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<CartApiResult> ApplyCouponAsync(string cartKey, string? code, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<CartApiResult> RefreshAsync(string cartKey, CancellationToken cancellationToken) => throw new NotSupportedException();

        private Task<CartApiResult> Run(Func<CartApiResult> action) =>
            Down ? throw new HttpRequestException("CartService down (test)") : Task.FromResult(action());

        private static List<CartItem> Combine(List<CartItem>? target, IEnumerable<CartItem> extra)
        {
            var items = target?.ToList() ?? new();
            foreach (var item in extra)
                items.Add(new CartItem { Id = items.Count + 1, SanPhamId = item.SanPhamId, Ten = item.Ten, Slug = item.Slug, Gia = item.Gia, SoLuong = item.SoLuong });
            return items;
        }

        private CartApiResult State(string cartKey)
        {
            var items = Carts.GetValueOrDefault(cartKey) ?? new();
            return new CartApiResult
            {
                Success = true,
                Data = new CartStateApiModel
                {
                    Items = items.Select(i => new CartItemApiModel
                    {
                        Id = i.Id, ProductId = i.SanPhamId, Name = i.Ten, Slug = i.Slug, Price = i.Gia, Quantity = i.SoLuong
                    }).ToList(),
                    CartCount = items.Sum(i => i.SoLuong)
                }
            };
        }
    }
}
