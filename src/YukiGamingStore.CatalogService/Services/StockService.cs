using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.CatalogService.Data;
using YukiGamingStore.CatalogService.DTOs;
using YukiGamingStore.CatalogService.Models;
using YukiGamingStore.Shared;

namespace YukiGamingStore.CatalogService.Services;

public interface IStockService
{
    Task<StockResult> ReserveAsync(ReserveStockRequest request, CancellationToken cancellationToken);
    Task<StockResult> ReleaseAsync(ReleaseStockRequest request, CancellationToken cancellationToken);
    Task<StockResult> ReceiveAsync(ReceiptStockRequest request, CancellationToken cancellationToken);
    Task<StockResult> UnreceiveAsync(ReceiptStockRequest request, CancellationToken cancellationToken);
}

// Kho do CatalogService giữ (bảng san_phams, bien_the_san_pham trong database riêng YukiGamingStore_Catalog).
// OrderService không còn UPDATE thẳng bảng sản phẩm mà gọi 2 API dưới đây — đây là 1 bước của saga đặt hàng:
//   giữ lượt mã (CartService) -> GIỮ KHO (đây) -> tạo đơn (OrderService); bước sau thất bại thì TRẢ KHO.
public sealed class StockService(CatalogDbContext db, ILogger<StockService> logger) : IStockService
{
    private const string Reserved = "giu";
    private const string Released = "tra";
    private const string Received = "nhap";
    private const string Unreceived = "huy_nhap";

    public async Task<StockResult> ReserveAsync(ReserveStockRequest request, CancellationToken cancellationToken)
    {
        var code = request.OrderCode?.Trim() ?? "";
        if (code.Length is 0 or > 50 || request.Items is not { Count: > 0 } || request.Items.Any(line => line.Quantity <= 0))
            return new StockResult(false, "Yêu cầu giữ kho không hợp lệ.");

        var ids = request.Items.Select(line => line.ProductId).Distinct().ToList();
        var products = await db.SanPhams.AsNoTracking()
            .Where(product => ids.Contains(product.Id))
            .ToDictionaryAsync(product => product.Id, product => product.Ten, cancellationToken);

        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            // Đơn đã được trả kho (bước bù trừ chạy trước vì lần giữ này đến muộn): không giữ nữa.
            if (await db.KhoTheoDons.AnyAsync(item => item.MaDonHang == code && item.Loai == Released, cancellationToken))
                return new StockResult(false, "Lần đặt hàng trước với mã đơn này chưa thành công. Vui lòng bấm Đặt hàng lại.");
            if (!await TryLogAsync(code, Reserved, cancellationToken))
                return new StockResult(true, "Đơn hàng đã được giữ kho trước đó."); // gọi lại: không trừ lần hai

            // Gộp theo sản phẩm, khóa theo Id tăng dần (2 đơn tranh cùng sản phẩm không deadlock).
            // Điều kiện "đủ hàng" nằm trong WHERE của UPDATE nên SQL Server tự khóa dòng, không đọc-rồi-ghi đè nhau.
            foreach (var group in request.Items.GroupBy(line => line.ProductId).OrderBy(group => group.Key))
            {
                var productId = group.Key;
                var quantity = group.Sum(line => line.Quantity);
                var name = products.GetValueOrDefault(productId) ?? $"#{productId}";
                var rows = await db.SanPhams
                    .Where(item => item.Id == productId && item.IsActive && item.DeletedAt == null && item.SoLuongTon >= quantity)
                    .ExecuteUpdateAsync(setters => setters
                            .SetProperty(item => item.SoLuongTon, item => item.SoLuongTon - quantity)
                            .SetProperty(item => item.LuotBan, item => item.LuotBan + quantity),
                        cancellationToken);
                if (rows == 0)
                    return await FailAsync(transaction, $"Sản phẩm \"{name}\" không đủ hàng trong kho.", cancellationToken);

                // Sản phẩm có từ 2 màu: trừ thêm tồn của từng màu (Shared/ColorStockRules.cs).
                var variants = await db.BienTheSanPhams.AsNoTracking()
                    .Where(item => item.SanPhamId == productId && item.IsActive)
                    .OrderBy(item => item.Id)
                    .ToListAsync(cancellationToken);
                if (!ColorStockRules.IsTracked(variants.Count))
                    continue;
                foreach (var colorGroup in group.GroupBy(line => line.Color?.Trim().ToLowerInvariant()))
                {
                    var variant = variants.FirstOrDefault(item => ColorStockRules.SameColor(item.TenBienThe, colorGroup.First().Color));
                    if (variant is null)
                        return await FailAsync(transaction, $"Màu \"{colorGroup.First().Color}\" của \"{name}\" không còn bán.", cancellationToken);
                    var colorQuantity = colorGroup.Sum(line => line.Quantity);
                    var colorRows = await db.BienTheSanPhams
                        .Where(item => item.Id == variant.Id && item.SoLuongTon >= colorQuantity)
                        .ExecuteUpdateAsync(setters => setters
                            .SetProperty(item => item.SoLuongTon, item => item.SoLuongTon - colorQuantity), cancellationToken);
                    if (colorRows == 0)
                        return await FailAsync(transaction, $"Sản phẩm \"{name}\" màu {variant.TenBienThe} không đủ hàng trong kho.", cancellationToken);
                }
            }

            await transaction.CommitAsync(cancellationToken);
            return new StockResult(true, "Đã giữ kho.");
        }
        catch (Exception exception) when (IsDeadlock(exception))
        {
            // SQL Server đã tự rollback: không có gì được ghi, đặt lại là được.
            logger.LogWarning(exception, "Deadlock while reserving stock for order {OrderCode}.", code);
            return new StockResult(false, "Hệ thống đang xử lý nhiều đơn cùng lúc nên chưa giữ được hàng cho bạn. Vui lòng bấm Đặt hàng lại.");
        }
    }

    public async Task<StockResult> ReleaseAsync(ReleaseStockRequest request, CancellationToken cancellationToken)
    {
        var code = request.OrderCode?.Trim() ?? "";
        if (code.Length is 0 or > 50 || request.Items is null || request.Items.Any(line => line.Quantity <= 0))
            return new StockResult(false, "Yêu cầu trả kho không hợp lệ.");

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await TryLogAsync(code, Released, cancellationToken))
            return new StockResult(true, "Đơn hàng đã được trả kho trước đó."); // gọi lại: không cộng lần hai

        var reserved = await db.KhoTheoDons.AnyAsync(item => item.MaDonHang == code && item.Loai == Reserved, cancellationToken);
        if (!reserved && request.RequireReserved)
        {
            // Bước bù trừ nhưng đơn chưa từng giữ kho ở đây: không có gì để cộng. Dòng "tra" vẫn được ghi
            // để nếu lần giữ kho bị chậm tới sau thì cũng bị từ chối (ReserveAsync).
            await transaction.CommitAsync(cancellationToken);
            return new StockResult(true, "Đơn hàng chưa giữ kho, không có gì để trả.");
        }

        foreach (var line in request.Items.OrderBy(line => line.ProductId))
        {
            var place = await FindPlaceAsync(line, cancellationToken);
            var added = place.InTotal ? line.Quantity : 0;
            await db.SanPhams.Where(item => item.Id == line.ProductId)
                .ExecuteUpdateAsync(setters => setters
                        .SetProperty(item => item.SoLuongTon, item => item.SoLuongTon + added)
                        .SetProperty(item => item.LuotBan, item => item.LuotBan > line.Quantity ? item.LuotBan - line.Quantity : 0),
                    cancellationToken);
            await AddColorAsync(place.VariantId, line.Quantity, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return new StockResult(true, "Đã trả kho.");
    }

    // Nhập kho theo phiếu: cộng tồn sản phẩm (và tồn của màu). Không đổi lượt bán. Gọi lại cùng mã phiếu không cộng lần hai.
    public async Task<StockResult> ReceiveAsync(ReceiptStockRequest request, CancellationToken cancellationToken)
    {
        var code = request.ReceiptCode?.Trim() ?? "";
        if (code.Length is 0 or > 50 || request.Items is not { Count: > 0 } || request.Items.Any(line => line.Quantity <= 0))
            return new StockResult(false, "Yêu cầu nhập kho không hợp lệ.");

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        // Ghi sổ trước rồi mới xem phiếu đã bị hủy chưa: bước hủy chạy song song thì hai bên chờ nhau, không bên nào bỏ sót.
        var first = await TryLogAsync(code, Received, cancellationToken);
        if (await db.KhoTheoDons.AnyAsync(item => item.MaDonHang == code && item.Loai == Unreceived, cancellationToken))
            return await FailAsync(transaction, "Phiếu nhập này đã bị hủy.", cancellationToken);
        if (!first)
            return new StockResult(true, "Phiếu đã được nhập kho trước đó.");

        var ids = request.Items.Select(line => line.ProductId).Distinct().ToList();
        if (await db.SanPhams.CountAsync(item => ids.Contains(item.Id) && item.DeletedAt == null, cancellationToken) != ids.Count)
            return await FailAsync(transaction, "Có sản phẩm trong phiếu không còn tồn tại hoặc đã bị xóa.", cancellationToken);

        var now = DateTime.Now;
        foreach (var line in request.Items.OrderBy(line => line.ProductId))
        {
            var place = await FindPlaceAsync(line, cancellationToken);
            var added = place.InTotal ? line.Quantity : 0;
            await db.SanPhams.Where(item => item.Id == line.ProductId)
                .ExecuteUpdateAsync(setters => setters
                        .SetProperty(item => item.SoLuongTon, item => item.SoLuongTon + added)
                        .SetProperty(item => item.NgayCapNhat, now),
                    cancellationToken);
            await AddColorAsync(place.VariantId, line.Quantity, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return new StockResult(true, "Đã nhập kho.");
    }

    // Hủy phiếu nhập: trừ lại số đã nhập. Hàng đã bán bớt (tồn không đủ để trừ) thì không cho hủy, không trừ gì cả.
    public async Task<StockResult> UnreceiveAsync(ReceiptStockRequest request, CancellationToken cancellationToken)
    {
        var code = request.ReceiptCode?.Trim() ?? "";
        if (code.Length is 0 or > 50 || request.Items is not { Count: > 0 } || request.Items.Any(line => line.Quantity <= 0))
            return new StockResult(false, "Yêu cầu hủy nhập kho không hợp lệ.");

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await TryLogAsync(code, Unreceived, cancellationToken))
            return new StockResult(true, "Phiếu đã được hủy nhập kho trước đó.");
        if (request.RequireReceived
            && !await db.KhoTheoDons.AnyAsync(item => item.MaDonHang == code && item.Loai == Received, cancellationToken))
        {
            // Phiếu chưa từng được cộng kho: không có gì để trừ. Dòng "huy_nhap" vẫn được ghi để lần nhập đến muộn bị từ chối.
            await transaction.CommitAsync(cancellationToken);
            return new StockResult(true, "Phiếu chưa được nhập kho, không có gì để trừ.");
        }

        var now = DateTime.Now;
        foreach (var line in request.Items.OrderBy(line => line.ProductId))
        {
            var place = await FindPlaceAsync(line, cancellationToken);
            var taken = place.InTotal ? line.Quantity : 0;
            var rows = await db.SanPhams.Where(item => item.Id == line.ProductId && item.SoLuongTon >= taken)
                .ExecuteUpdateAsync(setters => setters
                        .SetProperty(item => item.SoLuongTon, item => item.SoLuongTon - taken)
                        .SetProperty(item => item.NgayCapNhat, now),
                    cancellationToken);
            if (rows == 0)
            {
                var product = await db.SanPhams.AsNoTracking().Where(item => item.Id == line.ProductId)
                    .Select(item => new { item.Ten, item.SoLuongTon }).FirstOrDefaultAsync(cancellationToken);
                return await FailAsync(transaction, product is null
                    ? $"Sản phẩm #{line.ProductId} không còn tồn tại."
                    : $"Không thể hủy phiếu: \"{product.Ten}\" chỉ còn {product.SoLuongTon} trong kho (cần trừ {line.Quantity}) vì đã bán bớt.",
                    cancellationToken);
            }
            if (place.VariantId is { } variantId && await db.BienTheSanPhams
                    .Where(item => item.Id == variantId && item.SoLuongTon >= line.Quantity)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(item => item.SoLuongTon, item => item.SoLuongTon - line.Quantity), cancellationToken) == 0)
                return await FailAsync(transaction,
                    $"Không thể hủy phiếu: sản phẩm #{line.ProductId} màu {line.Color} không còn đủ {line.Quantity} cái trong kho vì đã bán bớt.",
                    cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return new StockResult(true, "Đã trừ lại tồn kho của phiếu.");
    }

    // Số hàng của 1 dòng được cộng/trừ ở đâu. Luật (Shared/ColorStockRules.cs): từ 2 màu đang bán thì tồn sản phẩm = tổng tồn
    // các màu ĐANG BÁN, nên hàng của màu đang ẩn chỉ nằm ở màu đó, bật màu lại và lưu sản phẩm thì mới tính vào tổng.
    // Màu đã bị xóa thì không còn chỗ ghi: ghi log để admin nhập lại vào màu khác nếu hàng còn bán được.
    private async Task<(bool InTotal, long? VariantId)> FindPlaceAsync(StockLineDto line, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(line.Color))
            return (true, null);
        var variants = await db.BienTheSanPhams.AsNoTracking()
            .Where(item => item.SanPhamId == line.ProductId)
            .OrderByDescending(item => item.IsActive).ThenBy(item => item.Id)
            .ToListAsync(cancellationToken);
        if (!ColorStockRules.IsTracked(variants.Count(item => item.IsActive)))
            return (true, null);
        var variant = variants.FirstOrDefault(item => ColorStockRules.SameColor(item.TenBienThe, line.Color));
        if (variant is null)
            logger.LogWarning("Color {Color} of product {ProductId} no longer exists; {Quantity} item(s) were not counted in stock.",
                line.Color, line.ProductId, line.Quantity);
        return (variant is { IsActive: true }, variant?.Id);
    }

    private async Task AddColorAsync(long? variantId, int quantity, CancellationToken cancellationToken)
    {
        if (variantId is { } id)
            await db.BienTheSanPhams.Where(item => item.Id == id)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(item => item.SoLuongTon, item => item.SoLuongTon + quantity), cancellationToken);
    }

    // Ghi 1 dòng vào sổ. Trùng (ma_don_hang, loai) nghĩa là thao tác này đã làm rồi: trả false.
    // Hai request cùng đơn chạy song song: request sau phải chờ request trước xong (khóa của chỉ mục duy nhất).
    private async Task<bool> TryLogAsync(string orderCode, string kind, CancellationToken cancellationToken)
    {
        var entry = new KhoTheoDon { MaDonHang = orderCode, Loai = kind, CreatedAt = DateTime.Now };
        db.KhoTheoDons.Add(entry);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            db.Entry(entry).State = EntityState.Detached;
            return false;
        }
    }

    private static async Task<StockResult> FailAsync(
        Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction, string message, CancellationToken cancellationToken)
    {
        await transaction.RollbackAsync(cancellationToken);
        return new StockResult(false, message);
    }

    private static bool IsDeadlock(Exception exception) =>
        exception is SqlException { Number: 1205 }
        || exception.InnerException is SqlException { Number: 1205 };
}
