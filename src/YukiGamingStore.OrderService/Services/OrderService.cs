using Microsoft.EntityFrameworkCore;
using YukiGamingStore.OrderService.Data;
using YukiGamingStore.OrderService.DTOs;
using YukiGamingStore.OrderService.Integrations;
using YukiGamingStore.OrderService.Models;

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

        var existing = await db.DonHangs.AsNoTracking()
            .Include(order => order.ChiTiets)
            .FirstOrDefaultAsync(order => order.MaDonHang == request.OrderCode, cancellationToken);
        if (existing is not null)
        {
            await EnsurePaymentAsync(existing, cancellationToken);
            return Success(MapOrder(existing), "Đơn hàng đã được tạo trước đó.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var now = DateTime.Now;
        var subtotal = request.Items.Sum(item => item.UnitPrice * Math.Max(item.Quantity, 1));
        var shippingFee = Math.Max(request.ShippingFee, 0);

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
                discount = Math.Min(discount, subtotal + shippingFee);
            }
            else
            {
                coupon = null; // mã không còn hợp lệ nữa (hết hạn/hết lượt/đơn chưa đủ tối thiểu) -> bỏ qua, không tính giảm giá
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
            PhuongThucThanhToan = string.IsNullOrWhiteSpace(request.PaymentMethod) ? "cod" : request.PaymentMethod,
            TrangThaiThanhToan = "chua_thanh_toan",
            TrangThaiDonHang = "cho_xac_nhan",
            GhiChu = request.Note,
            CreatedAt = now,
            UpdatedAt = now
        };
        db.DonHangs.Add(order);
        await db.SaveChangesAsync(cancellationToken);

        foreach (var requestItem in request.Items)
        {
            var quantity = Math.Max(requestItem.Quantity, 1);
            var lineTotal = requestItem.UnitPrice * quantity;
            var detail = new ChiTietDonHang
            {
                DonHangId = order.Id,
                SanPhamId = requestItem.ProductId,
                TenSanPham = requestItem.ProductName,
                AnhSanPham = requestItem.ProductImage,
                MauSac = requestItem.Color,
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

            // Trừ kho nguyên tử ngay tại DB: điều kiện SoLuongTon >= quantity nằm trong
            // WHERE của UPDATE nên SQL Server tự khóa dòng, 2 đơn cùng tranh 1 sản phẩm
            // sẽ tuần tự hoá thay vì cùng đọc-rồi-ghi đè lên nhau.
            var updatedRows = await db.SanPhams
                .Where(item => item.Id == requestItem.ProductId && item.SoLuongTon >= quantity)
                .ExecuteUpdateAsync(setters => setters
                        .SetProperty(item => item.SoLuongTon, item => item.SoLuongTon - quantity)
                        .SetProperty(item => item.LuotBan, item => item.LuotBan + quantity),
                    cancellationToken);
            if (updatedRows == 0)
            {
                await transaction.RollbackAsync(cancellationToken);
                return Failure($"Sản phẩm \"{requestItem.ProductName}\" không đủ hàng trong kho.");
            }
        }

        db.ThongBaos.Add(new ThongBao
        {
            DoiTuong = "admin",
            Loai = "don_hang",
            TieuDe = "Đơn hàng mới " + order.MaDonHang,
            NoiDung = $"Khách {order.TenNguoiNhan} vừa đặt đơn {order.MaDonHang} trị giá {total:#,##0}đ.",
            Link = "/admin/don-hang",
            DaDoc = false,
            CreatedAt = now
        });

        if (coupon is not null)
        {
            coupon.SoLanDaDung += 1;
            coupon.UpdatedAt = now;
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

        // Đơn đã trừ kho lúc tạo (xem CreateAsync) — hủy đơn phải hoàn lại đúng số lượng đó,
        // nếu không tồn kho sẽ bị mất dần theo mỗi đơn bị hủy.
        foreach (var detail in order.ChiTiets)
        {
            await db.SanPhams.Where(item => item.Id == detail.SanPhamId)
                .ExecuteUpdateAsync(setters => setters
                        .SetProperty(item => item.SoLuongTon, item => item.SoLuongTon + detail.SoLuong)
                        .SetProperty(item => item.LuotBan, item => item.LuotBan > detail.SoLuong ? item.LuotBan - detail.SoLuong : 0),
                    cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        order.TrangThaiDonHang = "da_huy";
        order.UpdatedAt = now;
        return Success(MapOrder(order), "Đã hủy đơn hàng.");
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
