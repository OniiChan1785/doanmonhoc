using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.OrderService.Data;
using YukiGamingStore.OrderService.DTOs;
using YukiGamingStore.OrderService.Integrations;
using YukiGamingStore.OrderService.Models;
using YukiGamingStore.Shared;

namespace YukiGamingStore.OrderService.Services;

public sealed class OrderService(
    OrderDbContext db,
    IPaymentClient paymentClient,
    ICouponClient couponClient,
    ICatalogClient catalogClient,
    INotificationClient notifications,
    ILogger<OrderService> logger) : IOrderService
{
    public async Task<OrderOperationResult> CreateAsync(
        CreateOrderRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.OrderCode))
            return Failure("Mã đơn hàng không hợp lệ.");
        if (request.UserId <= 0)
            return Failure("Tài khoản đặt hàng không hợp lệ.");
        if (request.Items.Count == 0)
            return Failure("Giỏ hàng đang trống.");
        if (!PaymentMethods.TryNormalize(request.PaymentMethod, out var paymentMethod))
            return Failure(PaymentMethods.InvalidMessage);

        var existing = await db.DonHangs.AsNoTracking()
            .Include(order => order.ChiTiets)
            .FirstOrDefaultAsync(order => order.MaDonHang == request.OrderCode, cancellationToken);
        if (existing is not null)
            return await ExistingOrderResultAsync(existing, request.UserId, cancellationToken);

        // Không tin giá/tên do bên gọi gửi lên: kiểm tra từng sản phẩm với CatalogService (chủ dữ liệu sản phẩm)
        // trước khi ghi bất cứ thứ gì.
        // Sản phẩm phải còn bán (is_active, chưa xóa mềm) và đơn giá phải đúng giá bán hiện tại;
        // lệch giá thì từ chối để khách xem lại tổng tiền mới thay vì âm thầm tính số khác.
        if (request.Items.Any(item => item.Quantity <= 0))
            return Failure("Số lượng sản phẩm không hợp lệ.");
        var productIds = request.Items.Select(item => item.ProductId).Distinct().ToList();
        Dictionary<long, CatalogProduct> products;
        try
        {
            products = (await catalogClient.GetProductsAsync(productIds, cancellationToken)).ToDictionary(product => product.Id);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            logger.LogWarning(exception, "CatalogService unavailable while checking products of order {OrderCode}.", request.OrderCode);
            return Failure("Chưa kiểm tra được sản phẩm vì dịch vụ sản phẩm tạm thời không phản hồi. Vui lòng thử lại sau ít phút.");
        }
        var resolvedColors = new string?[request.Items.Count];
        for (var i = 0; i < request.Items.Count; i++)
        {
            var requestItem = request.Items[i];
            if (!products.TryGetValue(requestItem.ProductId, out var product))
                return Failure($"Sản phẩm \"{requestItem.ProductName}\" không tồn tại hoặc đã ngừng bán.");

            // Giá đúng = giá bán + chênh lệch theo màu (cùng quy tắc với CartService và WebMvc VariantPricing).
            var variants = product.Variants ?? new List<CatalogVariant>(); // màu đang bán, theo thứ tự Id
            var colorName = string.IsNullOrWhiteSpace(requestItem.Color) ? null : requestItem.Color.Trim();
            CatalogVariant? variant = null;
            if (colorName is not null)
            {
                variant = variants.FirstOrDefault(candidate =>
                    string.Equals(candidate.Name.Trim(), colorName, StringComparison.OrdinalIgnoreCase));
                if (variant is null)
                    return Failure($"Màu \"{colorName}\" của \"{product.Name}\" không còn bán.");
            }
            else if (variants.Count > 1)
            {
                // Không chọn màu: màu đầu tiên còn hàng (Shared/ColorStockRules.DefaultIndex), cùng quy tắc CartService/WebMvc.
                variant = variants[YukiGamingStore.Shared.ColorStockRules.DefaultIndex(variants.Select(candidate => candidate.Stock).ToList())];
            }

            var unitPrice = product.Price + (variant?.PriceDiff ?? 0);
            if (unitPrice <= 0)
                return Failure($"\"{product.Name}\" đang có giá không hợp lệ nên tạm ngừng bán.");
            if (requestItem.UnitPrice != unitPrice)
                return Failure($"Giá sản phẩm \"{product.Name}\" đã thay đổi. Vui lòng tải lại giỏ hàng để xem giá mới.");
            resolvedColors[i] = variant?.Name ?? colorName;
        }

        var now = DateTime.Now;
        var subtotal = request.Items.Sum(item => item.UnitPrice * Math.Max(item.Quantity, 1));
        // Không tin phí ship do bên gọi gửi (cùng nguyên tắc với giá và mã giảm giá ở trên): bên gọi chỉ
        // chọn giao thường hay giao nhanh, số tiền do Shared/ShippingRules quyết định theo tạm tính đã kiểm tra.
        var shippingFee = YukiGamingStore.Shared.ShippingRules.Resolve(request.ShippingFee, subtotal);

        // Không tin thẳng request.Discount từ bên gọi: mã giảm giá do CartService (chủ sở hữu dữ liệu mã) kiểm tra
        // và giữ lượt. Đây là bước 1 của saga đặt hàng — giữ lượt ở CartService TRƯỚC, rồi mới tạo đơn trong database
        // của OrderService. Mọi đường thất bại phía sau đều trả lượt lại (bước bù trừ, xem khối finally bên dưới).
        var stockLines = request.Items
            .Select((item, index) => new StockLine(item.ProductId, resolvedColors[index], Math.Max(item.Quantity, 1)))
            .ToList();
        // Bước 0: ghi sổ "đang đặt dở" (db/33). OrderService tắt từ đây tới lúc tạo xong đơn thì tác vụ nền còn biết đường trả lại.
        if (await BeginAttemptAsync(request.OrderCode, request.UserId, stockLines, cancellationToken) is { } early)
            return early;

        CouponClaimResult? claim = null;
        var discount = 0m;
        var placed = false;         // đơn đã có trong database: không trả lại gì nữa
        var claimMayBeHeld = false; // lỗi mạng giữa chừng: không biết đã giữ chưa -> vẫn chạy bù trừ cho chắc
        var stockMayBeHeld = false;
        try
        {
            if (!string.IsNullOrWhiteSpace(request.CouponCode))
            {
                var code = request.CouponCode.Trim();
                try
                {
                    claimMayBeHeld = true;
                    claim = await couponClient.ClaimAsync(code, subtotal, request.OrderCode, cancellationToken);
                }
                catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
                {
                    logger.LogWarning(exception, "CartService unavailable while claiming coupon {Code} for order {OrderCode}.", code, request.OrderCode);
                    return Failure("Chưa kiểm tra được mã giảm giá vì dịch vụ mã giảm giá tạm thời không phản hồi. Vui lòng thử lại sau hoặc bỏ mã giảm giá.");
                }
                if (!claim.Success)
                {
                    // Mã hết hạn/hết lượt/đơn chưa đủ tối thiểu ngay lúc đặt (ví dụ người khác vừa dùng lượt cuối):
                    // từ chối để khách xem lại, thay vì âm thầm bỏ giảm giá và tạo đơn với tổng tiền cao hơn số khách đã thấy.
                    claimMayBeHeld = false;
                    return Failure($"Mã giảm giá {code} không còn áp dụng được ({claim.Message}). Vui lòng tải lại trang thanh toán để xem tổng tiền mới.");
                }
                // Trần giảm giá = tạm tính (không giảm vào phí ship), CartService đã áp dụng.
                discount = Math.Min(claim.Discount, subtotal);
            }

            // Bước 2 của saga: giữ kho ở CatalogService (database riêng của nó). Mọi đường thất bại phía sau
            // đều trả kho lại (bước bù trừ trong khối finally, chỉ cộng lại nếu CatalogService đã ghi nhận lần giữ này).
            StockResult stock;
            try
            {
                stockMayBeHeld = true;
                stock = await catalogClient.ReserveAsync(request.OrderCode, stockLines, cancellationToken);
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                logger.LogWarning(exception, "CatalogService unavailable while reserving stock for order {OrderCode}.", request.OrderCode);
                return Failure("Chưa giữ được hàng vì dịch vụ sản phẩm tạm thời không phản hồi. Vui lòng thử lại sau ít phút.");
            }
            if (!stock.Success)
            {
                stockMayBeHeld = false;
                return Failure(stock.Message ?? "Sản phẩm không đủ hàng trong kho.");
            }

            // Bước 3: tạo đơn trong database riêng của OrderService.
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var total = subtotal + shippingFee - discount;

            var order = new DonHang
            {
                MaDonHang = request.OrderCode,
                TaiKhoanId = request.UserId,
                MaGiamGiaId = claim?.CouponId,
                TenNguoiNhan = request.RecipientName,
                SdtNguoiNhan = request.RecipientPhone,
                EmailNguoiNhan = request.RecipientEmail,
                DiaChiGiaoHang = request.DeliveryAddress,
                TinhThanh = request.Province,
                QuanHuyen = request.District,
                PhuongXa = request.Ward,
                TamTinh = subtotal,
                PhiShip = shippingFee,
                GiamGia = discount,
                TongTien = total,
                PhuongThucThanhToan = paymentMethod,
                TrangThaiThanhToan = "chua_thanh_toan",
                TrangThaiDonHang = "cho_xac_nhan",
                ChoHoanTatHuy = true, // tắt khi PaymentService đã có bản ghi thanh toán (FinishAsync)
                GhiChu = request.Note,
                CreatedAt = now,
                UpdatedAt = now
            };
            db.DonHangs.Add(order);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException)
            {
                // Hai request cùng mã đơn chạy song song (khách bấm đặt 2 lần, hoặc gửi lại sau khi hết thời gian chờ):
                // cả hai qua được bước kiểm tra ở trên, request sau vướng chỉ mục duy nhất UX_don_hangs_ma_don_hang.
                // Hủy phần đang làm và trả về đơn đã tạo, thay vì báo lỗi 500.
                await transaction.RollbackAsync(cancellationToken);
                db.ChangeTracker.Clear();
                var other = await db.DonHangs.AsNoTracking()
                    .Include(item => item.ChiTiets)
                    .FirstOrDefaultAsync(item => item.MaDonHang == request.OrderCode, cancellationToken);
                if (other is null)
                    throw;
                // Lượt mã và kho giữ theo mã đơn nên phần vừa "giữ" chính là của đơn đã tạo: không trả lại
                // (UndoAttemptAsync thấy đơn đã có thì chỉ xóa dòng sổ).
                return await ExistingOrderResultAsync(other, request.UserId, cancellationToken);
            }

            for (var i = 0; i < request.Items.Count; i++)
            {
                var requestItem = request.Items[i];
                var quantity = Math.Max(requestItem.Quantity, 1);
                var lineTotal = requestItem.UnitPrice * quantity;
                var detail = new ChiTietDonHang
                {
                    DonHangId = order.Id,
                    SanPhamId = requestItem.ProductId,
                    TenSanPham = products[requestItem.ProductId].Name,
                    AnhSanPham = requestItem.ProductImage,
                    MauSac = resolvedColors[i],
                    SoLuong = quantity,
                    DonGia = requestItem.UnitPrice,
                    ThanhTien = lineTotal,
                    CreatedAt = now,
                    UpdatedAt = now
                };
                // Chỉ Add một lần: DonHangId đã trỏ về order.Id nên EF Core tự "fixup" thêm
                // detail vào order.ChiTiets. Add thêm thủ công ở đây từng làm response trả về
                // mỗi dòng sản phẩm bị lặp đôi.
                db.ChiTietDonHangs.Add(detail);
            }

            await db.SaveChangesAsync(cancellationToken);
            // Có đơn thì hết "đang đặt dở". Dòng sổ không còn = lần đặt này quá lâu, tác vụ nền đã trả hàng về kho:
            // không được tạo đơn nữa (transaction tự hủy khi thoát).
            if (await db.DonHangDangTaos.Where(item => item.MaDonHang == request.OrderCode && item.TrangThai == DonHangDangTao.DangTao)
                    .ExecuteDeleteAsync(cancellationToken) == 0)
                return Failure("Đặt hàng mất quá nhiều thời gian nên hàng đã được trả lại kho. Vui lòng bấm Đặt hàng lại.");
            await transaction.CommitAsync(cancellationToken);
            placed = true;
            await NotifyAsync(new[]
            {
                new OrderNotification("admin", "don_hang", "Đơn hàng mới " + order.MaDonHang,
                    $"Khách {order.TenNguoiNhan} vừa đặt đơn {order.MaDonHang} trị giá {total.ToString("#,##0", System.Globalization.CultureInfo.GetCultureInfo("vi-VN"))}đ.",
                    "/admin/don-hang")
            });
            await FinishAsync(order, order.TrangThaiDonHang);
            return Success(MapOrder(order), "Tạo đơn hàng thành công.");
        }
        finally
        {
            // Bước bù trừ của saga: đã giữ lượt mã/kho nhưng đơn không được tạo (hết hàng, deadlock, lỗi bất ngờ) thì trả lại.
            // Trả chưa xong thì dòng sổ còn đó, CancelCleanupService làm tiếp.
            if (!placed)
            {
                try
                {
                    await UndoAttemptAsync(request.OrderCode, stockLines, claimMayBeHeld, stockMayBeHeld);
                }
                catch (Exception exception)
                {
                    logger.LogError(exception, "Could not undo checkout {OrderCode}; CancelCleanupService will retry.", request.OrderCode);
                }
            }
        }
    }

    // Hai request cùng mã đơn (khách bấm 2 lần) phải xếp hàng: request sau chờ request trước xong rồi nhận lại đúng đơn đó.
    // Dài hơn thời gian chờ của WebMvc (15 giây) để hết giờ thì WebMvc giữ nguyên mã đơn, không cấp mã mới làm khách đặt trùng.
    private static readonly TimeSpan SameCodeWait = TimeSpan.FromSeconds(20);

    // Ghi dòng sổ "đang đặt dở". Trả về null = được phép đặt tiếp; khác null = kết quả trả thẳng cho khách.
    private async Task<OrderOperationResult?> BeginAttemptAsync(
        string orderCode, long userId, IReadOnlyList<StockLine> lines, CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow + SameCodeWait;
        while (true)
        {
            db.DonHangDangTaos.Add(new DonHangDangTao
            {
                MaDonHang = orderCode,
                HangDaGiu = JsonSerializer.Serialize(lines),
                CreatedAt = DateTime.Now
            });
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                break;
            }
            catch (DbUpdateException)
            {
                db.ChangeTracker.Clear();
                var other = await db.DonHangDangTaos.AsNoTracking()
                    .FirstOrDefaultAsync(item => item.MaDonHang == orderCode, cancellationToken);
                if (other is { TrangThai: DonHangDangTao.CanTra })
                    return Failure("Lần đặt hàng trước với mã đơn này chưa thành công. Vui lòng bấm Đặt hàng lại.");
                if (DateTime.UtcNow >= deadline)
                {
                    if (other is null) throw;
                    return Failure("Đơn hàng này đang được xử lý. Vui lòng xem mục Đơn hàng của tôi sau ít phút trước khi đặt lại.");
                }
            }
            await Task.Delay(200, cancellationToken);
        }
        db.ChangeTracker.Clear();

        // Request cùng mã có thể vừa tạo xong đơn ngay trước khi dòng sổ này ghi được.
        var existing = await db.DonHangs.AsNoTracking().Include(order => order.ChiTiets)
            .FirstOrDefaultAsync(order => order.MaDonHang == orderCode, cancellationToken);
        if (existing is null)
            return null;
        await db.DonHangDangTaos.Where(item => item.MaDonHang == orderCode).ExecuteDeleteAsync(cancellationToken);
        return await ExistingOrderResultAsync(existing, userId, cancellationToken);
    }

    // Trả lại những gì lần đặt hàng dở dang đã giữ rồi xóa dòng sổ. false = còn service chưa phản hồi, dòng sổ giữ lại để làm tiếp.
    // Không dùng token của request: request vừa bị hủy vẫn phải trả được.
    private async Task<bool> UndoAttemptAsync(string orderCode, IReadOnlyList<StockLine> lines, bool coupon, bool stock)
    {
        var row = db.DonHangDangTaos.Where(item => item.MaDonHang == orderCode);
        await row.ExecuteUpdateAsync(setters => setters.SetProperty(item => item.TrangThai, DonHangDangTao.CanTra), CancellationToken.None);
        // Đơn đã có thì phần đang giữ là của đơn đó, không được trả.
        if (!await db.DonHangs.AsNoTracking().AnyAsync(order => order.MaDonHang == orderCode, CancellationToken.None))
        {
            var couponDone = !coupon || await ReleaseCouponAsync(orderCode, CancellationToken.None);
            var stockDone = !stock || await ReleaseStockAsync(orderCode, lines, requireReserved: true);
            if (!couponDone || !stockDone)
                return false;
        }
        await row.ExecuteDeleteAsync(CancellationToken.None);
        return true;
    }

    // Gọi định kỳ từ CancelCleanupService: lần đặt hàng dở dang quá lâu (OrderService tắt giữa chừng, hoặc lúc bù trừ
    // CatalogService/CartService không phản hồi). Trả về số lần đặt đã dọn xong.
    public async Task<int> ReleaseAbandonedAsync(TimeSpan minAge, CancellationToken cancellationToken)
    {
        var cutoff = DateTime.Now - minAge;
        var attempts = await db.DonHangDangTaos.AsNoTracking()
            .Where(item => item.CreatedAt < cutoff)
            .OrderBy(item => item.CreatedAt)
            .Take(50)
            .ToListAsync(cancellationToken);
        var released = 0;
        foreach (var attempt in attempts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var lines = JsonSerializer.Deserialize<List<StockLine>>(attempt.HangDaGiu) ?? [];
            if (await UndoAttemptAsync(attempt.MaDonHang, lines, coupon: true, stock: true)) released++;
        }
        return released;
    }

    // Trả kho ở CatalogService. false = CatalogService không phản hồi, CancelCleanupService gọi lại
    // (sổ giữ/trả kho theo mã đơn ở CatalogService giúp gọi lại an toàn).
    private async Task<bool> ReleaseStockAsync(string orderCode, IReadOnlyList<StockLine> lines, bool requireReserved)
    {
        try
        {
            var result = await catalogClient.ReleaseAsync(orderCode, lines, requireReserved, CancellationToken.None);
            if (!result.Success)
                logger.LogError("CatalogService refused to release stock of order {OrderCode}: {Message}", orderCode, result.Message);
            return result.Success;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            logger.LogError(exception, "Could not release stock of order {OrderCode} at CatalogService.", orderCode);
            return false;
        }
    }

    private static List<StockLine> StockLinesOf(DonHang order) =>
        order.ChiTiets.Select(detail => new StockLine(detail.SanPhamId, detail.MauSac, detail.SoLuong)).ToList();

    // Thông báo gửi sang WebMvc sau khi commit. WebMvc không phản hồi thì chỉ ghi log (đơn đã tạo/hủy đúng).
    private async Task NotifyAsync(IReadOnlyList<OrderNotification> items)
    {
        try
        {
            await notifications.SendAsync(items, CancellationToken.None);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(exception, "Could not send {Count} notification(s) to WebMvc.", items.Count);
        }
    }

    // Trả lượt mã ở CartService. false = CartService không phản hồi, CancelCleanupService gọi lại.
    private async Task<bool> ReleaseCouponAsync(string orderCode, CancellationToken cancellationToken)
    {
        try
        {
            await couponClient.ReleaseAsync(orderCode, cancellationToken);
            return true;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            logger.LogError(exception, "Could not release coupon usage of order {OrderCode} at CartService.", orderCode);
            return false;
        }
    }

    public async Task<OrderDto?> GetByCodeAsync(
        string orderCode,
        long? userId,
        CancellationToken cancellationToken)
    {
        var query = db.DonHangs.AsNoTracking()
            .Include(order => order.ChiTiets)
            .Where(order => order.MaDonHang == orderCode && order.DeletedAt == null);
        if (userId.HasValue)
            query = query.Where(order => order.TaiKhoanId == userId.Value);

        var order = await query.FirstOrDefaultAsync(cancellationToken);
        return order is null ? null : MapOrder(order);
    }

    // Mã đơn đã có trong DB: cùng khách thì đây là lần gửi lại, trả về đơn cũ (không tạo đơn thứ hai, không trừ kho lần nữa).
    // Khác khách thì từ chối: trước đây nhánh này trả luôn đơn của người khác như thể đặt thành công.
    private async Task<OrderOperationResult> ExistingOrderResultAsync(
        DonHang existing,
        long userId,
        CancellationToken cancellationToken)
    {
        if (existing.TaiKhoanId != userId)
            return Failure("Mã đơn hàng đã được sử dụng. Vui lòng tải lại trang thanh toán rồi đặt lại.");
        if (existing.ChoHoanTatHuy)
            await FinishAsync(existing, existing.TrangThaiDonHang);
        return Success(MapOrder(existing), "Đơn hàng đã được tạo trước đó.");
    }

    public async Task<IReadOnlyList<OrderDto>> GetUserOrdersAsync(
        long userId,
        string? status,
        CancellationToken cancellationToken)
    {
        var query = db.DonHangs.AsNoTracking()
            .Include(order => order.ChiTiets)
            .Where(order => order.TaiKhoanId == userId && order.DeletedAt == null);
        if (!string.IsNullOrWhiteSpace(status))
            query = query.Where(order => order.TrangThaiDonHang == status);

        var orders = await query.OrderByDescending(order => order.Id).ToListAsync(cancellationToken);
        return orders.Select(MapOrder).ToList();
    }

    public async Task<OrderOperationResult> CancelAsync(
        string orderCode,
        long userId,
        CancellationToken cancellationToken)
    {
        var order = await db.DonHangs.Include(item => item.ChiTiets).FirstOrDefaultAsync(
            item => item.MaDonHang == orderCode && item.TaiKhoanId == userId,
            cancellationToken);
        if (order is null)
            return Failure("Không tìm thấy đơn hàng.");
        if (order.TrangThaiDonHang is not ("cho_xac_nhan" or "dang_chuan_bi"))
            return Failure("Đơn hàng không thể hủy ở trạng thái hiện tại.");

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        // Đổi trạng thái có điều kiện: 2 request hủy cùng lúc thì chỉ request đầu được hoàn kho.
        var now = DateTime.Now;
        var cancelled = await db.DonHangs
            .Where(item => item.Id == order.Id && (item.TrangThaiDonHang == "cho_xac_nhan" || item.TrangThaiDonHang == "dang_chuan_bi"))
            .ExecuteUpdateAsync(setters => setters
                    .SetProperty(item => item.TrangThaiDonHang, "da_huy")
                    .SetProperty(item => item.ChoHoanTatHuy, true)
                    .SetProperty(item => item.UpdatedAt, now),
                cancellationToken);
        if (cancelled == 0)
            return Failure("Đơn hàng không thể hủy ở trạng thái hiện tại.");

        var refunded = await ReleaseCancelledOrderAsync(order, now, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        // Saga hủy đơn: đơn đã hủy xong trong database của OrderService, giờ báo các service chủ dữ liệu khác:
        // trả kho (CatalogService), trả lượt mã (CartService), cập nhật bản ghi thanh toán (PaymentService).
        await FinishAsync(order, "da_huy");
        // Báo admin biết khách tự hủy.
        await NotifyAsync(new[]
        {
            new OrderNotification("admin", "trang_thai_don", "Khách hủy đơn " + order.MaDonHang,
                $"Khách {order.TenNguoiNhan} đã tự hủy đơn {order.MaDonHang}. Tồn kho và lượt mã giảm giá đã được hoàn lại."
                + (refunded > 0 ? " Khoản đã thanh toán online (mô phỏng) đã được hoàn." : ""),
                $"/admin/don-hang/{order.Id}")
        });
        order.TrangThaiDonHang = "da_huy";
        order.UpdatedAt = now;
        return Success(MapOrder(order), refunded > 0
            ? "Đã hủy đơn hàng. Khoản đã thanh toán online (mô phỏng) đã được hoàn lại."
            : "Đã hủy đơn hàng.");
    }

    // Tự hủy đơn thanh toán online (khác COD) chưa thanh toán quá thời hạn: kho đã bị trừ lúc tạo đơn và đơn
    // chưa trả tiền thì không được giao, nên nếu để nguyên hàng sẽ bị giữ vô thời hạn. Gọi định kỳ từ
    // UnpaidOrderExpiryService. Trả về số đơn đã hủy.
    public async Task<int> ExpireUnpaidOnlineOrdersAsync(TimeSpan maxAge, CancellationToken cancellationToken)
    {
        var cutoff = DateTime.Now - maxAge;
        var candidateIds = await db.DonHangs.AsNoTracking()
            .Where(item => item.DeletedAt == null
                && item.PhuongThucThanhToan != PaymentMethods.Cod
                && item.TrangThaiThanhToan != "da_thanh_toan" && item.TrangThaiThanhToan != "da_hoan_tien"
                && (item.TrangThaiDonHang == "cho_xac_nhan" || item.TrangThaiDonHang == "dang_chuan_bi")
                && item.CreatedAt < cutoff)
            .OrderBy(item => item.Id)
            .Select(item => item.Id)
            .Take(50)
            .ToListAsync(cancellationToken);

        var expired = 0;
        foreach (var orderId in candidateIds)
        {
            var order = await db.DonHangs.Include(item => item.ChiTiets)
                .FirstOrDefaultAsync(item => item.Id == orderId, cancellationToken);
            if (order is null) continue;

            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var now = DateTime.Now;
            // Điều kiện nằm trong UPDATE: nếu khách vừa thanh toán xong (PaymentService đã ghi "da_thanh_toan")
            // hoặc đơn vừa đổi trạng thái thì không hủy. PaymentService cũng không ghi thanh toán cho đơn đã hủy,
            // nên hai bên không thể cùng thành công.
            var cancelled = await db.DonHangs
                .Where(item => item.Id == orderId
                    && (item.TrangThaiDonHang == "cho_xac_nhan" || item.TrangThaiDonHang == "dang_chuan_bi")
                    && item.TrangThaiThanhToan != "da_thanh_toan" && item.TrangThaiThanhToan != "da_hoan_tien")
                .ExecuteUpdateAsync(setters => setters
                        .SetProperty(item => item.TrangThaiDonHang, "da_huy")
                        .SetProperty(item => item.ChoHoanTatHuy, true)
                        .SetProperty(item => item.UpdatedAt, now),
                    cancellationToken);
            if (cancelled == 0)
            {
                await transaction.RollbackAsync(cancellationToken);
                continue;
            }

            await ReleaseCancelledOrderAsync(order, now, cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            var minutes = (int)maxAge.TotalMinutes;
            await FinishAsync(order, "da_huy");
            await NotifyAsync(new[]
            {
                new OrderNotification("customer", "trang_thai_don", "Đơn " + order.MaDonHang + " đã tự hủy",
                    $"Đơn {order.MaDonHang} chưa được thanh toán sau {minutes} phút nên đã tự hủy và hàng được trả về kho. Bạn có thể đặt lại nếu vẫn muốn mua.",
                    $"/don-hang/{order.MaDonHang}", order.TaiKhoanId),
                new OrderNotification("admin", "trang_thai_don", "Tự hủy đơn " + order.MaDonHang,
                    $"Đơn {order.MaDonHang} ({order.PhuongThucThanhToan}) chưa thanh toán sau {minutes} phút nên đã tự hủy. Tồn kho và lượt mã giảm giá đã được hoàn lại.",
                    $"/admin/don-hang/{order.Id}")
            });
            expired++;
            logger.LogInformation("Order {OrderCode} expired: online payment not completed within {Minutes} minutes.",
                order.MaDonHang, minutes);
        }
        return expired;
    }

    // Báo các service chủ dữ liệu theo trạng thái của đơn. Xong hết mới tắt cờ cho_hoan_tat_huy (bật cùng lúc tạo đơn/đổi trạng thái),
    // nên service tắt đúng lúc đó, hoặc chính OrderService bị dừng giữa chừng, thì đơn vẫn còn cờ để gọi lại.
    //   mọi trạng thái: có đủ bản ghi thanh toán | da_huy: trả kho, trả lượt mã, cập nhật thanh toán
    //   da_hoan_tien: trả kho, ghi hoàn tiền | da_giao: ghi đã thu tiền.
    private async Task<bool> FinishAsync(DonHang order, string status)
    {
        var stock = status is not ("da_huy" or "da_hoan_tien")
            || await ReleaseStockAsync(order.MaDonHang, StockLinesOf(order), requireReserved: false);
        var coupon = status != "da_huy" || !order.MaGiamGiaId.HasValue || await ReleaseCouponAsync(order.MaDonHang, CancellationToken.None);
        var payment = await EnsurePaymentAsync(order)
            && (status is not ("da_huy" or "da_hoan_tien" or "da_giao") || await SyncPaymentAsync(order, status));
        if (!stock || !coupon || !payment)
            return false;
        // Trạng thái vừa đổi tiếp (vd. đã giao -> hoàn tiền) thì không tắt cờ của trạng thái mới.
        await db.DonHangs.Where(item => item.Id == order.Id && item.TrangThaiDonHang == status)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.ChoHoanTatHuy, false), CancellationToken.None);
        return true;
    }

    // Gọi định kỳ từ CancelCleanupService. Trả về số đơn đã dọn xong.
    public async Task<int> RetryCancelCleanupAsync(TimeSpan minAge, CancellationToken cancellationToken)
    {
        var cutoff = DateTime.Now - minAge;
        var orders = await db.DonHangs.AsNoTracking().Include(item => item.ChiTiets)
            .Where(item => item.ChoHoanTatHuy && item.UpdatedAt < cutoff)
            .OrderBy(item => item.Id)
            .Take(50)
            .ToListAsync(cancellationToken);
        var finished = 0;
        foreach (var order in orders)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (await FinishAsync(order, order.TrangThaiDonHang)) finished++;
        }
        return finished;
    }

    // Làm ngay phần việc còn dở của 1 đơn (trang admin vừa đổi trạng thái). true = không còn gì phải làm.
    public async Task<bool> FinishPendingAsync(long orderId, CancellationToken cancellationToken)
    {
        var order = await db.DonHangs.AsNoTracking().Include(item => item.ChiTiets)
            .FirstOrDefaultAsync(item => item.Id == orderId && item.ChoHoanTatHuy, cancellationToken);
        return order is null || await FinishAsync(order, order.TrangThaiDonHang);
    }

    // Phần việc trong database đơn hàng khi một đơn chuyển sang "da_huy" (khách tự hủy hoặc tự hủy vì quá hạn thanh toán).
    // Phải gọi trong cùng transaction với câu UPDATE đổi trạng thái. Trả về số đơn đã chuyển sang hoàn tiền (0 hoặc 1).
    // Trả kho (CatalogService) làm SAU khi commit, qua API (ReleaseStockAsync).
    private async Task<int> ReleaseCancelledOrderAsync(DonHang order, DateTime now, CancellationToken cancellationToken)
    {
        // Đơn đã thanh toán online (VietQR, mô phỏng) bị hủy: chuyển "đã hoàn tiền" ngay trong database đơn hàng,
        // tránh trạng thái "đơn đã hủy nhưng vẫn đã thanh toán". Đọc trạng thái bằng UPDATE có điều kiện sau khi dòng đơn
        // đã bị khóa bởi câu đổi trạng thái hủy, nên không lệch với lần ghi nhận thanh toán chạy song song.
        // Bản ghi giao dịch nằm ở database riêng của PaymentService: bên gọi báo PaymentService sau khi commit
        // (SyncPaymentAsync). Đồ án không nối cổng thật nên "hoàn tiền" chỉ là ghi nhận.
        var refunded = await db.DonHangs
            .Where(item => item.Id == order.Id && item.TrangThaiThanhToan == "da_thanh_toan")
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.TrangThaiThanhToan, "da_hoan_tien"), cancellationToken);
        if (refunded > 0)
            order.TrangThaiThanhToan = "da_hoan_tien";
        return refunded;
    }

    // Tạo bản ghi thanh toán nếu PaymentService chưa có (gọi lại vẫn chỉ 1 bản ghi). false = chưa tạo được: đơn vẫn hợp lệ,
    // cờ cho_hoan_tat_huy còn bật nên CancelCleanupService tạo lại sau.
    private async Task<bool> EnsurePaymentAsync(DonHang order)
    {
        try
        {
            var result = await paymentClient.CreateAsync(
                order.Id,
                order.PhuongThucThanhToan,
                order.TongTien,
                CancellationToken.None);
            if (!result.Success)
                logger.LogWarning("PaymentService rejected payment creation for order {OrderCode}: {Message}",
                    order.MaDonHang, result.Message);
            return result.Success;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or JsonException)
        {
            logger.LogWarning(exception,
                "PaymentService is unavailable while creating the payment record of order {OrderCode}.",
                order.MaDonHang);
            return false;
        }
    }

    // Báo PaymentService rằng đơn đã hủy (chờ -> thất bại, đã thu -> đã hoàn tiền). Gọi SAU khi commit việc hủy.
    // false = PaymentService không phản hồi, CancelCleanupService sẽ gọi lại.
    private async Task<bool> SyncPaymentAsync(DonHang order, string status)
    {
        try
        {
            if (status == "da_giao")
                await paymentClient.MarkCollectedAsync(order.Id, CancellationToken.None);
            else if (status == "da_hoan_tien" && order.TrangThaiThanhToan == "da_hoan_tien")
                await paymentClient.RefundForOrderAsync(order.Id, CancellationToken.None);
            else
                await paymentClient.CancelForOrderAsync(order.Id, CancellationToken.None);
            return true;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            logger.LogError(exception, "Could not update the payment record of order {OrderCode} ({Status}) at PaymentService.", order.MaDonHang, status);
            return false;
        }
    }

    private static OrderDto MapOrder(DonHang order) => new(
        order.Id,
        order.MaDonHang,
        order.TaiKhoanId,
        order.TenNguoiNhan,
        order.SdtNguoiNhan,
        order.EmailNguoiNhan,
        order.DiaChiGiaoHang,
        order.TinhThanh,
        order.QuanHuyen,
        order.PhuongXa,
        order.TamTinh,
        order.PhiShip,
        order.GiamGia,
        order.TongTien,
        order.PhuongThucThanhToan,
        order.TrangThaiThanhToan,
        order.TrangThaiDonHang,
        order.GhiChu,
        order.DonViVanChuyen,
        order.MaVanDon,
        order.CreatedAt,
        order.UpdatedAt,
        order.ChiTiets.OrderBy(detail => detail.Id).Select(detail => new OrderItemDto(
            detail.Id,
            detail.SanPhamId,
            detail.TenSanPham,
            detail.AnhSanPham,
            detail.MauSac,
            detail.SoLuong,
            detail.DonGia,
            detail.ThanhTien)).ToList());

    private static OrderOperationResult Success(OrderDto order, string message) =>
        new(true, message, order);

    private static OrderOperationResult Failure(string message) =>
        new(false, message, null);
}
