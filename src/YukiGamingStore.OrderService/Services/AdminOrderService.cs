using Microsoft.EntityFrameworkCore;
using YukiGamingStore.OrderService.Data;
using YukiGamingStore.OrderService.Models;

namespace YukiGamingStore.OrderService.Services;

// Nghiệp vụ quản trị đơn hàng (trang admin của WebMvc gọi qua api/orders/admin/...).
// Trước đây WebMvc đọc/ghi thẳng bảng đơn; nay chỉ OrderService chạm database của nó.
// Luật chuyển trạng thái (OrderStock.CanChange...) WebMvc kiểm tra trước khi gọi; ở đây đổi trạng thái có điều kiện
// "đang ở trạng thái X" nên 2 admin bấm cùng lúc chỉ 1 người thành công.
public sealed class AdminOrderService(OrderDbContext db)
{
    public async Task<List<DonHang>> ListAsync(string? status, string? query, long? userId, int? take, CancellationToken cancellationToken)
    {
        var orders = db.DonHangs.AsNoTracking().Include(order => order.ChiTiets).Where(order => order.DeletedAt == null);
        if (!string.IsNullOrWhiteSpace(status)) orders = orders.Where(order => order.TrangThaiDonHang == status);
        if (!string.IsNullOrWhiteSpace(query))
        {
            var text = query.Trim();
            orders = orders.Where(order => order.MaDonHang.Contains(text));
        }
        if (userId is { } id) orders = orders.Where(order => order.TaiKhoanId == id);
        orders = orders.OrderByDescending(order => order.CreatedAt);
        if (take is > 0) orders = orders.Take(take.Value);
        return await orders.AsSplitQuery().ToListAsync(cancellationToken);
    }

    public Task<DonHang?> GetAsync(long id, CancellationToken cancellationToken) =>
        db.DonHangs.AsNoTracking().Include(order => order.ChiTiets).FirstOrDefaultAsync(order => order.Id == id, cancellationToken);

    public Task<DonHang?> GetByCodeAsync(string code, CancellationToken cancellationToken) =>
        db.DonHangs.AsNoTracking().Include(order => order.ChiTiets).FirstOrDefaultAsync(order => order.MaDonHang == code, cancellationToken);

    public Task<List<DonHang>> ByIdsAsync(IReadOnlyCollection<long> ids, CancellationToken cancellationToken)
    {
        var wanted = ids.Distinct().Take(500).ToList();
        return db.DonHangs.AsNoTracking().Include(order => order.ChiTiets)
            .Where(order => wanted.Contains(order.Id)).AsSplitQuery().ToListAsync(cancellationToken);
    }

    // Số liệu đơn cho trang Tổng quan: đơn trong kỳ đang xem + kỳ trước, đếm theo trạng thái, top sản phẩm, đơn mới nhất.
    public async Task<AdminDashboardDto> DashboardAsync(DateTime from, DateTime to, DateTime previousFrom, CancellationToken cancellationToken)
    {
        var snapshots = await db.DonHangs.AsNoTracking()
            .Where(order => order.DeletedAt == null && order.CreatedAt >= previousFrom && order.CreatedAt < to)
            .Select(order => new OrderSnapshotDto(order.CreatedAt!.Value, order.TrangThaiDonHang, order.TongTien))
            .ToListAsync(cancellationToken);
        var statusCounts = await db.DonHangs.AsNoTracking().Where(order => order.DeletedAt == null)
            .GroupBy(order => order.TrangThaiDonHang)
            .Select(group => new { Status = group.Key, Count = group.Count() })
            .ToDictionaryAsync(group => group.Status, group => group.Count, cancellationToken);
        var top = await db.ChiTietDonHangs.AsNoTracking()
            .Where(detail => db.DonHangs.Any(order => order.Id == detail.DonHangId && order.DeletedAt == null
                && order.CreatedAt >= from && order.CreatedAt < to
                && order.TrangThaiDonHang != "da_huy" && order.TrangThaiDonHang != "da_hoan_tien"))
            .GroupBy(detail => detail.SanPhamId)
            .Select(group => new
            {
                Id = group.Key,
                Name = group.Max(detail => detail.TenSanPham),
                Image = group.Max(detail => detail.AnhSanPham),
                Quantity = group.Sum(detail => detail.SoLuong),
                Revenue = group.Sum(detail => detail.ThanhTien)
            })
            .OrderByDescending(product => product.Quantity).ThenByDescending(product => product.Revenue)
            .Take(5)
            .ToListAsync(cancellationToken);
        // Sắp xếp trên kiểu ẩn danh (EF dịch được sang SQL), đổi sang DTO sau khi đã lấy về.
        var topProducts = top.Select(p => new TopProductDto(p.Id, p.Name, p.Image, p.Quantity, p.Revenue)).ToList();
        var recent = await db.DonHangs.AsNoTracking().Where(order => order.DeletedAt == null)
            .OrderByDescending(order => order.Id).Take(6).ToListAsync(cancellationToken);
        var totalRevenue = await db.DonHangs.Where(order => order.DeletedAt == null && order.TrangThaiDonHang == "da_giao")
            .SumAsync(order => order.TongTien, cancellationToken);
        return new AdminDashboardDto(snapshots, statusCounts, topProducts, recent, totalRevenue);
    }

    // Đơn đã giao trong năm (trang Doanh thu và file Excel).
    public Task<List<DonHang>> DeliveredInYearAsync(int year, CancellationToken cancellationToken) =>
        db.DonHangs.AsNoTracking()
            .Where(order => order.DeletedAt == null && order.TrangThaiDonHang == "da_giao" && order.CreatedAt != null && order.CreatedAt.Value.Year == year)
            .ToListAsync(cancellationToken);

    // Đổi trạng thái có điều kiện. Kèm phần thanh toán thuộc database đơn hàng:
    //   đã giao -> đã thu tiền; hủy đơn đã thanh toán online -> đã hoàn tiền; hoàn tiền đơn đã thanh toán -> đã hoàn tiền.
    // Kho, lượt mã, bản ghi giao dịch: WebMvc gọi tiếp {id}/finish (OrderService.FinishPendingAsync). Thông báo, email: WebMvc.
    public async Task<AdminStatusResult> ChangeStatusAsync(long id, string expected, string status, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var now = DateTime.Now;
        var ended = status is "da_huy" or "da_giao" or "da_hoan_tien";
        var claimed = await db.DonHangs.Where(order => order.Id == id && order.TrangThaiDonHang == expected && order.DeletedAt == null)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(order => order.TrangThaiDonHang, status)
                // Đang có cờ (đơn mới chưa ghi được thanh toán) thì giữ nguyên cờ, không tắt nhầm.
                .SetProperty(order => order.ChoHoanTatHuy, order => order.ChoHoanTatHuy || ended)
                .SetProperty(order => order.UpdatedAt, now), cancellationToken);
        if (claimed == 0)
            return new AdminStatusResult(false, "Đơn vừa được cập nhật ở nơi khác, vui lòng tải lại trang.", null, false);

        var paymentRefunded = false;
        if (status == "da_giao")
            await db.DonHangs.Where(order => order.Id == id)
                .ExecuteUpdateAsync(setters => setters.SetProperty(order => order.TrangThaiThanhToan, "da_thanh_toan"), cancellationToken);
        else if (status is "da_huy" or "da_hoan_tien")
            paymentRefunded = await db.DonHangs.Where(order => order.Id == id && order.TrangThaiThanhToan == "da_thanh_toan")
                .ExecuteUpdateAsync(setters => setters.SetProperty(order => order.TrangThaiThanhToan, "da_hoan_tien"), cancellationToken) > 0;
        await transaction.CommitAsync(cancellationToken);
        return new AdminStatusResult(true, null, await GetAsync(id, cancellationToken), paymentRefunded);
    }

    // Duyệt yêu cầu hoàn trả: đơn chuyển "đã hoàn tiền" (từ bất kỳ trạng thái nào chưa kết thúc như code cũ).
    // PreviousStatus giúp WebMvc biết đơn còn giữ hàng không (để trả kho).
    public async Task<AdminRefundResult> ApproveRefundAsync(long id, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var order = await db.DonHangs.FromSqlInterpolated($"SELECT * FROM don_hangs WITH (UPDLOCK, HOLDLOCK) WHERE id = {id}")
            .FirstOrDefaultAsync(cancellationToken);
        if (order is null)
            return new AdminRefundResult(false, "Không tìm thấy đơn hàng.", null, null, false);
        var previous = order.TrangThaiDonHang;
        var paymentRefunded = order.TrangThaiThanhToan == "da_thanh_toan";
        if (paymentRefunded) order.TrangThaiThanhToan = "da_hoan_tien";
        order.TrangThaiDonHang = "da_hoan_tien";
        // Trả kho và ghi hoàn tiền làm sau bước này (WebMvc gọi {id}/finish). WebMvc mất kết nối giữa chừng thì còn cờ này
        // để CancelCleanupService làm nốt. Duyệt lại thì giữ nguyên cờ.
        if (previous is not ("da_huy" or "da_hoan_tien")) order.ChoHoanTatHuy = true;
        order.UpdatedAt = DateTime.Now;
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new AdminRefundResult(true, null, previous, await GetAsync(id, cancellationToken), paymentRefunded);
    }

    public async Task<AdminShippingResult> UpdateShippingAsync(long id, string carrier, string? trackingCode, CancellationToken cancellationToken)
    {
        var order = await db.DonHangs.FirstOrDefaultAsync(item => item.Id == id && item.DeletedAt == null, cancellationToken);
        if (order is null)
            return new AdminShippingResult(false, "Không tìm thấy đơn hàng.", false, null);
        if (order.TrangThaiDonHang is "da_huy" or "da_hoan_tien")
            return new AdminShippingResult(false, "Đơn đã kết thúc, không thể nhập mã vận đơn.", false, null);
        var code = string.IsNullOrEmpty(trackingCode) ? null : trackingCode;
        var changed = order.DonViVanChuyen != carrier || order.MaVanDon != code;
        order.DonViVanChuyen = carrier;
        order.MaVanDon = code;
        order.UpdatedAt = DateTime.Now;
        await db.SaveChangesAsync(cancellationToken);
        return new AdminShippingResult(true, null, changed, await GetAsync(id, cancellationToken));
    }
}

public sealed record OrderSnapshotDto(DateTime CreatedAt, string Status, decimal Total);
public sealed record TopProductDto(long Id, string? Name, string? Image, int Quantity, decimal Revenue);
public sealed record AdminDashboardDto(List<OrderSnapshotDto> Snapshots, Dictionary<string, int> StatusCounts,
    List<TopProductDto> TopProducts, List<DonHang> Recent, decimal TotalRevenue);
public sealed record AdminStatusRequest(string Expected, string Status);
public sealed record AdminShippingRequest(string Carrier, string? TrackingCode);
public sealed record AdminStatusResult(bool Success, string? Message, DonHang? Order, bool PaymentRefunded);
public sealed record AdminRefundResult(bool Success, string? Message, string? PreviousStatus, DonHang? Order, bool PaymentRefunded);
public sealed record AdminShippingResult(bool Success, string? Message, bool Changed, DonHang? Order);
public sealed record AdminIdsRequest(List<long>? Ids);
