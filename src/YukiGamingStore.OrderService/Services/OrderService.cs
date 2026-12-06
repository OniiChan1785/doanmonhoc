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

        // Không tin giá/tên do bên gọi gửi lên: kiểm tra từng sản phẩm với database trước khi ghi bất cứ thứ gì.
        // Sản phẩm phải còn bán (is_active, chưa xóa mềm) và đơn giá phải đúng giá bán hiện tại;
        // lệch giá thì từ chối để khách xem lại tổng tiền mới thay vì âm thầm tính số khác.
        if (request.Items.Any(item => item.Quantity <= 0))
            return Failure("Số lượng sản phẩm không hợp lệ.");
        var productIds = request.Items.Select(item => item.ProductId).Distinct().ToList();
        var products = await db.SanPhams.AsNoTracking()
            .Where(product => productIds.Contains(product.Id) && product.IsActive && product.DeletedAt == null)
            .ToDictionaryAsync(product => product.Id, cancellationToken);
        var variantsByProduct = (await db.BienTheSanPhams.AsNoTracking()
                .Where(variant => productIds.Contains(variant.SanPhamId) && variant.IsActive)
                .OrderBy(variant => variant.Id)
                .ToListAsync(cancellationToken))
            .GroupBy(variant => variant.SanPhamId)
            .ToDictionary(group => group.Key, group => group.ToList());
        var resolvedColors = new string?[request.Items.Count];
        for (var i = 0; i < request.Items.Count; i++)
        {
            var requestItem = request.Items[i];
            if (!products.TryGetValue(requestItem.ProductId, out var product))
                return Failure($"Sản phẩm \"{requestItem.ProductName}\" không tồn tại hoặc đã ngừng bán.");

            // Giá đúng = giá bán + chênh lệch theo màu (cùng quy tắc với CartService và WebMvc VariantPricing).
            var variants = variantsByProduct.GetValueOrDefault(product.Id) ?? new List<BienTheSanPham>();
            var colorName = string.IsNullOrWhiteSpace(requestItem.Color) ? null : requestItem.Color.Trim();
            BienTheSanPham? variant = null;
            if (colorName is not null)
            {
                variant = variants.FirstOrDefault(candidate =>
                    string.Equals(candidate.TenBienThe.Trim(), colorName, StringComparison.OrdinalIgnoreCase));
                if (variant is null)
                    return Failure($"Màu \"{colorName}\" của \"{product.Ten}\" không còn bán.");
            }
            else if (variants.Count > 1)
            {
                // Không chọn màu: màu đầu tiên còn hàng (Shared/ColorStockRules.DefaultIndex), cùng quy tắc CartService/WebMvc.
                variant = variants[YukiGamingStore.Shared.ColorStockRules.DefaultIndex(variants.Select(candidate => candidate.SoLuongTon).ToList())];
            }

            var unitPrice = product.GiaBan + (variant?.GiaChenhLech ?? 0);
            if (unitPrice <= 0)
                return Failure($"\"{product.Ten}\" đang có giá không hợp lệ nên tạm ngừng bán.");
            if (requestItem.UnitPrice != unitPrice)
                return Failure($"Giá sản phẩm \"{product.Ten}\" đã thay đổi. Vui lòng tải lại giỏ hàng để xem giá mới.");
            resolvedColors[i] = variant?.TenBienThe ?? colorName;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var now = DateTime.Now;
        var subtotal = request.Items.Sum(item => item.UnitPrice * Math.Max(item.Quantity, 1));
        // Không tin phí ship do bên gọi gửi (cùng nguyên tắc với giá và mã giảm giá ở trên): bên gọi chỉ
        // chọn giao thường hay giao nhanh, số tiền do Shared/ShippingRules quyết định theo tạm tính đã kiểm tra.
        var shippingFee = YukiGamingStore.Shared.ShippingRules.Resolve(request.ShippingFee, subtotal);

        // Không tin thẳng request.Discount từ bên gọi (WebMvc chỉ là một trong các nơi có thể gọi API
        // này) — service tự kiểm tra lại mã giảm giá với dữ liệu của chính mình trước khi áp dụng.
        MaGiamGia? coupon = null;
        var discount = 0m;
        if (!string.IsNullOrWhiteSpace(request.CouponCode))
        {
            var code = request.CouponCode.Trim();
            coupon = await db.MaGiamGias.FirstOrDefaultAsync(
                item => item.MaCode == code && item.TrangThai && item.DeletedAt == null,
                cancellationToken);
            var today = DateTime.Today;
            var couponValid = coupon is not null
                && (!coupon.NgayBatDau.HasValue || coupon.NgayBatDau.Value.Date <= today)
                && (!coupon.NgayHetHan.HasValue || coupon.NgayHetHan.Value.Date >= today)
                && subtotal >= coupon.GiaTriDonToiThieu
                && (!coupon.SoLanSuDungToiDa.HasValue || coupon.SoLanDaDung < coupon.SoLanSuDungToiDa.Value);
            if (couponValid)
            {
                discount = coupon!.Loai == "phan_tram" ? subtotal * coupon.GiaTri / 100m : coupon.GiaTri;
                // Trần giảm giá = tạm tính (không giảm vào phí ship), giống CartService và WebMvc CouponHelper.
                discount = Math.Min(discount, subtotal);
            }
            else
            {
                // Mã hết hạn/hết lượt/đơn chưa đủ tối thiểu ngay lúc đặt (ví dụ người khác vừa dùng lượt cuối):
                // từ chối để khách xem lại, thay vì âm thầm bỏ giảm giá và tạo đơn với tổng tiền cao hơn số khách đã thấy.
                return Failure($"Mã giảm giá {code} không còn áp dụng được. Vui lòng tải lại trang thanh toán để xem tổng tiền mới.");
            }
        }
        var total = subtotal + shippingFee - discount;

        var order = new DonHang
        {
            MaDonHang = request.OrderCode,
            TaiKhoanId = request.UserId,
            MaGiamGiaId = coupon?.Id,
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
            var placed = await db.DonHangs.AsNoTracking()
                .Include(item => item.ChiTiets)
                .FirstOrDefaultAsync(item => item.MaDonHang == request.OrderCode, cancellationToken);
            if (placed is null)
                throw;
            return await ExistingOrderResultAsync(placed, request.UserId, cancellationToken);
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
                TenSanPham = products[requestItem.ProductId].Ten,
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

        try
        {
            // Trừ kho nguyên tử ngay tại DB: điều kiện SoLuongTon >= quantity nằm trong
            // WHERE của UPDATE nên SQL Server tự khóa dòng, 2 đơn cùng tranh 1 sản phẩm
            // sẽ tuần tự hoá thay vì cùng đọc-rồi-ghi đè lên nhau.
            // Gộp theo sản phẩm (cùng sản phẩm khác màu là 1 dòng kho) và luôn khóa theo thứ tự Id tăng dần:
            // nếu đơn A khóa sp1 rồi chờ sp2 trong khi đơn B khóa sp2 rồi chờ sp1 thì SQL Server báo deadlock.
            foreach (var line in request.Items.GroupBy(item => item.ProductId).OrderBy(group => group.Key))
            {
                var productId = line.Key;
                var quantity = line.Sum(item => item.Quantity);
                var updatedRows = await db.SanPhams
                    .Where(item => item.Id == productId && item.SoLuongTon >= quantity)
                    .ExecuteUpdateAsync(setters => setters
                            .SetProperty(item => item.SoLuongTon, item => item.SoLuongTon - quantity)
                            .SetProperty(item => item.LuotBan, item => item.LuotBan + quantity),
                        cancellationToken);
                if (updatedRows == 0)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return Failure($"Sản phẩm \"{products[productId].Ten}\" không đủ hàng trong kho.");
                }

                // Sản phẩm có từ 2 màu: trừ thêm tồn của từng màu (Shared/ColorStockRules.cs), cùng kiểu UPDATE có điều kiện.
                var variants = variantsByProduct.GetValueOrDefault(productId) ?? new List<BienTheSanPham>();
                if (!YukiGamingStore.Shared.ColorStockRules.IsTracked(variants.Count))
                    continue;
                var colorLines = request.Items
                    .Select((item, index) => (item, color: resolvedColors[index]))
                    .Where(line => line.item.ProductId == productId && line.color is not null)
                    .GroupBy(line => variants.First(candidate => YukiGamingStore.Shared.ColorStockRules.SameColor(candidate.TenBienThe, line.color)).Id)
                    .OrderBy(group => group.Key);
                foreach (var colorLine in colorLines)
                {
                    var variantId = colorLine.Key;
                    var colorQuantity = colorLine.Sum(line => line.item.Quantity);
                    var colorRows = await db.BienTheSanPhams
                        .Where(item => item.Id == variantId && item.SoLuongTon >= colorQuantity)
                        .ExecuteUpdateAsync(setters => setters
                            .SetProperty(item => item.SoLuongTon, item => item.SoLuongTon - colorQuantity), cancellationToken);
                    if (colorRows == 0)
                    {
                        await transaction.RollbackAsync(cancellationToken);
                        return Failure($"Sản phẩm \"{products[productId].Ten}\" màu {colorLine.First().color} không đủ hàng trong kho.");
                    }
                }
            }
        }
        catch (Exception exception) when (IsDeadlock(exception))
        {
            // SQL Server đã chọn đơn này làm "nạn nhân" và tự rollback: không có gì được ghi, khách đặt lại là được.
            logger.LogWarning(exception, "Deadlock while reserving stock for order {OrderCode}.", request.OrderCode);
            db.ChangeTracker.Clear();
            return Failure("Hệ thống đang xử lý nhiều đơn cùng lúc nên chưa giữ được hàng cho bạn. Vui lòng bấm Đặt hàng lại.");
        }

        db.ThongBaos.Add(new ThongBao
        {
            DoiTuong = "admin",
            Loai = "don_hang",
            TieuDe = "Đơn hàng mới " + order.MaDonHang,
            NoiDung = $"Khách {order.TenNguoiNhan} vừa đặt đơn {order.MaDonHang} trị giá {total.ToString("#,##0", System.Globalization.CultureInfo.GetCultureInfo("vi-VN"))}đ.",
            Link = "/admin/don-hang",
            DaDoc = false,
            CreatedAt = now
        });

        if (coupon is not null)
        {
            // Tăng lượt bằng 1 câu UPDATE có điều kiện (như trừ kho): 2 đơn cùng dùng lượt cuối thì
            // chỉ 1 đơn được cộng, đơn kia rollback thay vì cả hai cùng đọc "còn lượt" rồi vượt giới hạn.
            var couponId = coupon.Id;
            var claimed = await db.MaGiamGias
                .Where(item => item.Id == couponId
                    && (item.SoLanSuDungToiDa == null || item.SoLanDaDung < item.SoLanSuDungToiDa))
                .ExecuteUpdateAsync(setters => setters
                        .SetProperty(item => item.SoLanDaDung, item => item.SoLanDaDung + 1)
                        .SetProperty(item => item.UpdatedAt, now),
                    cancellationToken);
            if (claimed == 0)
            {
                await transaction.RollbackAsync(cancellationToken);
                return Failure($"Mã giảm giá {coupon.MaCode} vừa hết lượt sử dụng. Vui lòng tải lại trang thanh toán.");
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        await EnsurePaymentAsync(order, cancellationToken);
        return Success(MapOrder(order), "Tạo đơn hàng thành công.");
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
        await EnsurePaymentAsync(existing, cancellationToken);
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
                    .SetProperty(item => item.UpdatedAt, now),
                cancellationToken);
        if (cancelled == 0)
            return Failure("Đơn hàng không thể hủy ở trạng thái hiện tại.");

        var refunded = await ReleaseCancelledOrderAsync(order, now, cancellationToken);

        // Báo admin biết khách tự hủy (trước đây chỉ có thông báo khi đặt đơn và khi admin đổi trạng thái).
        db.ThongBaos.Add(new ThongBao
        {
            DoiTuong = "admin",
            Loai = "trang_thai_don",
            TieuDe = "Khách hủy đơn " + order.MaDonHang,
            NoiDung = $"Khách {order.TenNguoiNhan} đã tự hủy đơn {order.MaDonHang}. Tồn kho và lượt mã giảm giá đã được hoàn lại."
                + (refunded > 0 ? " Khoản đã thanh toán online (mô phỏng) đã được hoàn." : ""),
            Link = $"/admin/don-hang/{order.Id}",
            DaDoc = false,
            CreatedAt = now
        });
        await db.SaveChangesAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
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
                        .SetProperty(item => item.UpdatedAt, now),
                    cancellationToken);
            if (cancelled == 0)
            {
                await transaction.RollbackAsync(cancellationToken);
                continue;
            }

            await ReleaseCancelledOrderAsync(order, now, cancellationToken);

            var minutes = (int)maxAge.TotalMinutes;
            db.ThongBaos.Add(new ThongBao
            {
                TaiKhoanId = order.TaiKhoanId,
                DoiTuong = "customer",
                Loai = "trang_thai_don",
                TieuDe = "Đơn " + order.MaDonHang + " đã tự hủy",
                NoiDung = $"Đơn {order.MaDonHang} chưa được thanh toán sau {minutes} phút nên đã tự hủy và hàng được trả về kho. Bạn có thể đặt lại nếu vẫn muốn mua.",
                Link = $"/don-hang/{order.MaDonHang}",
                DaDoc = false,
                CreatedAt = now
            });
            db.ThongBaos.Add(new ThongBao
            {
                DoiTuong = "admin",
                Loai = "trang_thai_don",
                TieuDe = "Tự hủy đơn " + order.MaDonHang,
                NoiDung = $"Đơn {order.MaDonHang} ({order.PhuongThucThanhToan}) chưa thanh toán sau {minutes} phút nên đã tự hủy. Tồn kho và lượt mã giảm giá đã được hoàn lại.",
                Link = $"/admin/don-hang/{order.Id}",
                DaDoc = false,
                CreatedAt = now
            });
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            expired++;
            logger.LogInformation("Order {OrderCode} expired: online payment not completed within {Minutes} minutes.",
                order.MaDonHang, minutes);
        }
        return expired;
    }

    // Cộng lại tồn của màu đã bán (sản phẩm có từ 2 màu đang bán, Shared/ColorStockRules.cs). Màu đã bị xóa thì bỏ qua,
    // tồn sản phẩm vẫn được cộng ở nơi gọi.
    private async Task ReleaseColorStockAsync(ChiTietDonHang detail, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(detail.MauSac) || detail.SoLuong <= 0)
            return;
        var variants = await db.BienTheSanPhams.AsNoTracking()
            .Where(item => item.SanPhamId == detail.SanPhamId)
            .OrderByDescending(item => item.IsActive).ThenBy(item => item.Id)
            .ToListAsync(cancellationToken);
        if (!YukiGamingStore.Shared.ColorStockRules.IsTracked(variants.Count(item => item.IsActive)))
            return;
        var variant = variants.FirstOrDefault(item => YukiGamingStore.Shared.ColorStockRules.SameColor(item.TenBienThe, detail.MauSac));
        if (variant is null)
            return;
        await db.BienTheSanPhams.Where(item => item.Id == variant.Id)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(item => item.SoLuongTon, item => item.SoLuongTon + detail.SoLuong), cancellationToken);
    }

    // Phần việc chung khi một đơn chuyển sang "da_huy" (khách tự hủy hoặc tự hủy vì quá hạn thanh toán).
    // Phải gọi trong cùng transaction với câu UPDATE đổi trạng thái. Trả về số thanh toán đã hoàn tiền.
    private async Task<int> ReleaseCancelledOrderAsync(DonHang order, DateTime now, CancellationToken cancellationToken)
    {
        // Đơn đã trừ kho lúc tạo (xem CreateAsync) — hủy đơn phải hoàn lại đúng số lượng đó,
        // nếu không tồn kho sẽ bị mất dần theo mỗi đơn bị hủy.
        // Cùng thứ tự khóa theo Id sản phẩm với lúc tạo đơn để hủy đơn và đặt đơn chạy song song không deadlock.
        foreach (var detail in order.ChiTiets.OrderBy(item => item.SanPhamId))
        {
            await db.SanPhams.Where(item => item.Id == detail.SanPhamId)
                .ExecuteUpdateAsync(setters => setters
                        .SetProperty(item => item.SoLuongTon, item => item.SoLuongTon + detail.SoLuong)
                        .SetProperty(item => item.LuotBan, item => item.LuotBan > detail.SoLuong ? item.LuotBan - detail.SoLuong : 0),
                    cancellationToken);
            await ReleaseColorStockAsync(detail, cancellationToken);
        }

        // Trả lại lượt dùng mã giảm giá đã tính lúc tạo đơn, nếu không mã giới hạn lượt sẽ "mất" một lượt mỗi đơn hủy.
        if (order.MaGiamGiaId.HasValue)
        {
            await db.MaGiamGias
                .Where(item => item.Id == order.MaGiamGiaId.Value && item.SoLanDaDung > 0)
                .ExecuteUpdateAsync(setters => setters
                        .SetProperty(item => item.SoLanDaDung, item => item.SoLanDaDung - 1)
                        .SetProperty(item => item.UpdatedAt, now),
                    cancellationToken);
        }

        // Thanh toán chưa hoàn tất của đơn đã hủy không còn hiệu lực.
        await db.ThanhToans
            .Where(item => item.DonHangId == order.Id && item.TrangThai == "pending")
            .ExecuteUpdateAsync(setters => setters
                    .SetProperty(item => item.TrangThai, "failed")
                    .SetProperty(item => item.UpdatedAt, now),
                cancellationToken);

        // Đơn đã thanh toán online (QR/MoMo mô phỏng, xem WebMvc ThanhToanQrController) bị hủy: hoàn tiền mô phỏng
        // ngay, tránh trạng thái "đơn đã hủy nhưng vẫn đã thanh toán". Đồ án không nối cổng thanh toán thật
        // nên không có khoản tiền thật nào cần hoàn; nếu sau này nối thật thì phải gọi API hoàn tiền của cổng ở đây.
        var refunded = await db.ThanhToans
            .Where(item => item.DonHangId == order.Id && item.TrangThai == "success")
            .ExecuteUpdateAsync(setters => setters
                    .SetProperty(item => item.TrangThai, "refunded")
                    .SetProperty(item => item.UpdatedAt, now),
                cancellationToken);
        if (refunded > 0)
        {
            await db.DonHangs.Where(item => item.Id == order.Id)
                .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.TrangThaiThanhToan, "da_hoan_tien"), cancellationToken);
            order.TrangThaiThanhToan = "da_hoan_tien";
        }
        return refunded;
    }

    private async Task EnsurePaymentAsync(DonHang order, CancellationToken cancellationToken)
    {
        var useLocalFallback = false;
        try
        {
            var result = await paymentClient.CreateAsync(
                order.Id,
                order.PhuongThucThanhToan,
                order.TongTien,
                cancellationToken);
            useLocalFallback = !result.Success;
            if (useLocalFallback)
                logger.LogWarning("PaymentService rejected payment creation for order {OrderCode}: {Message}",
                    order.MaDonHang, result.Message);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            useLocalFallback = true;
            logger.LogWarning(exception,
                "PaymentService is unavailable. Order {OrderCode} is using the local payment fallback.",
                order.MaDonHang);
        }

        if (!useLocalFallback)
            return;

        try
        {
            if (await db.ThanhToans.AnyAsync(
                payment => payment.DonHangId == order.Id,
                cancellationToken))
                return;

            var now = DateTime.Now;
            db.ThanhToans.Add(new ThanhToan
            {
                DonHangId = order.Id,
                CongThanhToan = order.PhuongThucThanhToan,
                SoTien = order.TongTien,
                TrangThai = "pending",
                CreatedAt = now,
                UpdatedAt = now
            });
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(exception,
                "Could not create the local payment fallback for order {OrderCode}.",
                order.MaDonHang);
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

    // Lỗi 1205 của SQL Server: transaction bị chọn làm nạn nhân deadlock và đã bị rollback.
    // Có thể nằm trực tiếp hoặc bị EF Core bọc trong DbUpdateException.
    private static bool IsDeadlock(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is Microsoft.Data.SqlClient.SqlException { Number: 1205 })
                return true;
        }
        return false;
    }

    private static OrderOperationResult Success(OrderDto order, string message) =>
        new(true, message, order);

    private static OrderOperationResult Failure(string message) =>
        new(false, message, null);
}
