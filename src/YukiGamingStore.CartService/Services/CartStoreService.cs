using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.CartService.Data;
using YukiGamingStore.CartService.DTOs;
using YukiGamingStore.CartService.Integrations;
using YukiGamingStore.CartService.Models;

namespace YukiGamingStore.CartService.Services;

// Giỏ hàng lưu ở database riêng của CartService (bảng gio_hangs, gio_hang_items).
// Luật giỏ (tồn kho, giá theo màu, mã giảm giá) dùng lại nguyên CartService.cs: mỗi thao tác
//   1) hỏi CatalogService giá/tồn của các sản phẩm cần dùng TRƯỚC khi mở transaction, để không giữ khóa trong lúc chờ mạng,
//   2) khóa dòng giỏ (UPDLOCK) để 2 request cùng lúc của một khách không ghi đè nhau,
//   3) đọc lại giỏ đang lưu -> chạy luật -> lưu kết quả trong cùng transaction.
public sealed partial class CartStoreService(CartDbContext db, ICartService carts, ICatalogClient catalog) : ICartStoreService
{
    private const int MaxLines = 100;
    private const int MaxAttempts = 3;

    [GeneratedRegex("^(u-[1-9][0-9]{0,18}|g-[0-9a-f]{32})$")]
    private static partial Regex KeyPattern();

    public static bool IsValidKey(string? cartKey) => cartKey is not null && KeyPattern().IsMatch(cartKey);

    public async Task<CartOperationResult> GetAsync(string cartKey, CancellationToken cancellationToken)
    {
        var cart = await db.GioHangs.AsNoTracking().Include(item => item.Items)
            .FirstOrDefaultAsync(item => item.MaGio == cartKey, cancellationToken);
        return carts.Calculate(ToSnapshot(cart));
    }

    public Task<CartOperationResult> AddItemAsync(string cartKey, StoredAddItemRequest request, CancellationToken cancellationToken) =>
        RunWithProductsAsync(cartKey, _ => [request.ProductId], (rules, snapshot) => rules.AddItemAsync(new AddCartItemRequest
        {
            Items = snapshot.Items,
            CouponCode = snapshot.CouponCode,
            CouponDiscount = snapshot.CouponDiscount,
            ProductId = request.ProductId,
            Quantity = request.Quantity,
            Color = request.Color
        }, cancellationToken), cancellationToken);

    public Task<CartOperationResult> UpdateItemAsync(string cartKey, int itemId, int quantity, CancellationToken cancellationToken) =>
        RunWithProductsAsync(cartKey, snapshot => snapshot.Items.Where(item => item.Id == itemId).Select(item => item.ProductId),
            (rules, snapshot) => rules.UpdateItemAsync(itemId, new UpdateCartItemRequest
            {
                Items = snapshot.Items,
                CouponCode = snapshot.CouponCode,
                CouponDiscount = snapshot.CouponDiscount,
                Quantity = quantity
            }, cancellationToken), cancellationToken);

    public Task<CartOperationResult> RemoveItemAsync(string cartKey, int itemId, CancellationToken cancellationToken) =>
        RunAsync(cartKey, snapshot => Task.FromResult(carts.RemoveItem(itemId, snapshot)), cancellationToken);

    public Task<CartOperationResult> ApplyCouponAsync(string cartKey, string? code, CancellationToken cancellationToken) =>
        RunAsync(cartKey, snapshot => carts.ApplyCouponAsync(new ApplyCouponRequest
        {
            Items = snapshot.Items,
            CouponCode = snapshot.CouponCode,
            CouponDiscount = snapshot.CouponDiscount,
            Code = code
        }, cancellationToken), cancellationToken);

    // Lấy lại giá/tồn kho từ Catalog, bỏ sản phẩm ngừng bán, tính lại mã giảm giá (trang giỏ hàng, trang thanh toán).
    public Task<CartOperationResult> RefreshAsync(string cartKey, CancellationToken cancellationToken) =>
        RunWithProductsAsync(cartKey, snapshot => snapshot.Items.Select(item => item.ProductId),
            (rules, snapshot) => rules.RefreshAsync(snapshot, cancellationToken), cancellationToken);

    // Đẩy bản WebMvc giữ trong session lên: dùng khi CartService vừa tắt và khách đã sửa giỏ ở bản dự phòng.
    // merge = false: bản session vốn lấy từ đây rồi sửa tiếp -> ghi đè.
    // merge = true: bản session dựng lúc chưa lấy được giỏ đã lưu -> cộng thêm, không làm mất hàng đã lưu.
    public Task<CartOperationResult> ReplaceAsync(string cartKey, CartSnapshotRequest snapshot, bool merge, CancellationToken cancellationToken) =>
        RunAsync(cartKey, stored => Task.FromResult(carts.Calculate(
            merge ? Combine(stored, Normalize(snapshot)) : Normalize(snapshot))), cancellationToken);

    public Task<CartOperationResult> ClearAsync(string cartKey, CancellationToken cancellationToken) =>
        RunAsync(cartKey, _ => Task.FromResult(carts.Calculate(new CartSnapshotRequest())), cancellationToken);

    // Khách thêm hàng lúc chưa đăng nhập rồi đăng nhập: cộng các dòng giỏ khách vào giỏ tài khoản, xóa giỏ khách.
    public async Task<CartOperationResult> MergeAsync(string cartKey, string fromKey, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var target = await LoadForUpdateAsync(cartKey, cancellationToken);
        var source = await LoadForUpdateAsync(fromKey, cancellationToken);
        if (source is null || source.Items.Count == 0)
        {
            if (source is not null)
            {
                db.GioHangs.Remove(source);
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            return carts.Calculate(ToSnapshot(target));
        }

        var merged = carts.Calculate(Combine(ToSnapshot(target), ToSnapshot(source)));
        await SaveAsync(cartKey, target, merged.Data!, cancellationToken);
        db.GioHangs.Remove(source);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return merged;
    }

    // Thao tác không cần CatalogService.
    private async Task<CartOperationResult> RunAsync(
        string cartKey,
        Func<CartSnapshotRequest, Task<CartOperationResult>> operation,
        CancellationToken cancellationToken) =>
        (await TryRunAsync(cartKey, _ => true, operation, cancellationToken))!;

    // Thao tác cần giá/tồn từ CatalogService: lấy hết sản phẩm cần dùng trước, trong transaction chỉ dùng bản đã lấy.
    // Giỏ bị request khác thêm sản phẩm lạ đúng lúc đó thì nhả khóa, lấy thêm rồi làm lại.
    private async Task<CartOperationResult> RunWithProductsAsync(
        string cartKey,
        Func<CartSnapshotRequest, IEnumerable<long>> productIds,
        Func<ICartService, CartSnapshotRequest, Task<CartOperationResult>> operation,
        CancellationToken cancellationToken)
    {
        var products = new FetchedProducts();
        var rules = new CartService(products, db);
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            var seen = ToSnapshot(await db.GioHangs.AsNoTracking().Include(item => item.Items)
                .FirstOrDefaultAsync(item => item.MaGio == cartKey, cancellationToken));
            foreach (var id in productIds(seen).Distinct().Where(id => !products.Items.ContainsKey(id)).ToList())
                products.Items[id] = await catalog.GetCartProductAsync(id, cancellationToken);

            var result = await TryRunAsync(cartKey,
                snapshot => productIds(snapshot).All(products.Items.ContainsKey),
                snapshot => operation(rules, snapshot), cancellationToken);
            if (result is not null)
                return result;
        }
        return new CartOperationResult(false, "Giỏ hàng vừa được thay đổi ở nơi khác. Vui lòng thử lại.", null);
    }

    // Sản phẩm đã lấy sẵn từ CatalogService (null = không còn bán), đưa cho CartService.cs dùng thay cho lời gọi mạng.
    private sealed class FetchedProducts : ICatalogClient
    {
        public Dictionary<long, CatalogProductDto?> Items { get; } = [];
        public Task<CatalogProductDto?> GetCartProductAsync(long productId, CancellationToken cancellationToken) =>
            Task.FromResult(Items[productId]);
    }

    // null = giỏ đã đổi so với lúc chuẩn bị (ready trả về false), chưa ghi gì.
    private async Task<CartOperationResult?> TryRunAsync(
        string cartKey,
        Func<CartSnapshotRequest, bool> ready,
        Func<CartSnapshotRequest, Task<CartOperationResult>> operation,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var cart = await LoadForUpdateAsync(cartKey, cancellationToken);
        var snapshot = ToSnapshot(cart);
        if (!ready(snapshot))
        {
            await transaction.RollbackAsync(cancellationToken);
            db.ChangeTracker.Clear();
            return null;
        }
        var result = await operation(snapshot);
        if (result.Success && result.Data is not null)
        {
            await SaveAsync(cartKey, cart, result.Data, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        return result;
    }

    // UPDLOCK giữ dòng giỏ tới hết transaction; HOLDLOCK để 2 request cùng tạo giỏ mới cũng phải xếp hàng.
    private Task<GioHang?> LoadForUpdateAsync(string cartKey, CancellationToken cancellationToken) =>
        db.GioHangs
            .FromSqlInterpolated($"SELECT * FROM gio_hangs WITH (UPDLOCK, HOLDLOCK) WHERE ma_gio = {cartKey}")
            .Include(item => item.Items)
            .FirstOrDefaultAsync(cancellationToken);

    private Task SaveAsync(string cartKey, GioHang? cart, CartStateDto state, CancellationToken cancellationToken)
    {
        if (state.Items.Count == 0)
        {
            // Giỏ trống thì xóa luôn dòng giỏ (kèm mã giảm giá), lần thêm sau tạo lại.
            if (cart is not null)
                db.GioHangs.Remove(cart);
            return Task.CompletedTask;
        }

        var now = DateTime.Now;
        if (cart is null)
        {
            cart = new GioHang
            {
                MaGio = cartKey,
                TaiKhoanId = cartKey.StartsWith("u-", StringComparison.Ordinal) ? long.Parse(cartKey[2..]) : null,
                SessionId = cartKey.StartsWith("g-", StringComparison.Ordinal) ? cartKey[2..] : null,
                CreatedAt = now
            };
            db.GioHangs.Add(cart);
        }

        var rows = cart.Items.ToDictionary(item => item.SoThuTu);
        var kept = new HashSet<int>();
        foreach (var item in state.Items)
        {
            if (!rows.TryGetValue(item.Id, out var row))
            {
                row = new GioHangItem { SoThuTu = item.Id, CreatedAt = now };
                cart.Items.Add(row);
                rows[item.Id] = row;
            }
            kept.Add(item.Id);
            row.SanPhamId = item.ProductId;
            row.Ten = item.Name;
            row.Slug = item.Slug;
            row.Anh = item.Image;
            row.ThuongHieu = item.Brand;
            row.GiaTaiThoiDiem = item.Price;
            row.SoLuong = item.Quantity;
            row.MauSac = item.Color;
            row.UpdatedAt = now;
        }
        foreach (var row in cart.Items.Where(item => !kept.Contains(item.SoThuTu)).ToList())
        {
            cart.Items.Remove(row);
            db.GioHangItems.Remove(row);
        }

        cart.MaGiamGia = state.CouponCode;
        cart.GiamGia = state.CouponDiscount;
        cart.UpdatedAt = now;
        return Task.CompletedTask;
    }

    private static CartSnapshotRequest ToSnapshot(GioHang? cart) => cart is null
        ? new CartSnapshotRequest()
        : new CartSnapshotRequest
        {
            Items = cart.Items.OrderBy(item => item.SoThuTu).Select(item => new CartItemDto
            {
                Id = item.SoThuTu,
                ProductId = item.SanPhamId,
                Name = item.Ten,
                Slug = item.Slug ?? "",
                Image = item.Anh,
                Brand = item.ThuongHieu,
                Price = item.GiaTaiThoiDiem,
                Quantity = item.SoLuong,
                Color = item.MauSac
            }).ToList(),
            CouponCode = cart.MaGiamGia,
            CouponDiscount = cart.GiamGia
        };

    // Bản gửi từ WebMvc: bỏ dòng số lượng không hợp lệ, đánh lại số dòng nếu trùng, tối đa MaxLines dòng.
    private static CartSnapshotRequest Normalize(CartSnapshotRequest snapshot)
    {
        var items = snapshot.Items.Where(item => item.Quantity > 0 && item.ProductId > 0).Take(MaxLines).ToList();
        var renumber = items.Any(item => item.Id < 1) || items.Select(item => item.Id).Distinct().Count() != items.Count;
        return new CartSnapshotRequest
        {
            Items = items.Select((item, index) => Copy(item, renumber ? index + 1 : item.Id)).ToList(),
            CouponCode = items.Count == 0 ? null : snapshot.CouponCode,
            CouponDiscount = items.Count == 0 ? 0 : snapshot.CouponDiscount
        };
    }

    // Cộng giỏ "thêm" vào giỏ "gốc": cùng sản phẩm + cùng màu thì cộng số lượng, khác thì thêm dòng mới.
    // Số lượng vượt tồn kho sẽ được giảm lại lần mở giỏ/thanh toán kế tiếp (RefreshAsync) và báo cho khách.
    // Mã giảm giá: giữ mã của giỏ gốc, giỏ gốc chưa có mã thì lấy mã của giỏ thêm.
    private static CartSnapshotRequest Combine(CartSnapshotRequest target, CartSnapshotRequest extra)
    {
        var items = target.Items.Select(item => Copy(item, item.Id)).ToList();
        foreach (var added in extra.Items)
        {
            var same = items.FirstOrDefault(item => item.ProductId == added.ProductId
                && string.Equals(item.Color?.Trim(), added.Color?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (same is not null)
            {
                same.Quantity += added.Quantity;
                continue;
            }
            if (items.Count >= MaxLines)
                break;
            items.Add(Copy(added, items.Count == 0 ? 1 : items.Max(item => item.Id) + 1));
        }

        var keepTarget = !string.IsNullOrWhiteSpace(target.CouponCode);
        return new CartSnapshotRequest
        {
            Items = items,
            CouponCode = keepTarget ? target.CouponCode : extra.CouponCode,
            CouponDiscount = keepTarget ? target.CouponDiscount : extra.CouponDiscount
        };
    }

    private static CartItemDto Copy(CartItemDto item, int id) => new()
    {
        Id = id,
        ProductId = item.ProductId,
        Name = item.Name,
        Slug = item.Slug,
        Image = item.Image,
        Brand = item.Brand,
        Price = item.Price,
        Quantity = item.Quantity,
        Color = item.Color
    };
}
