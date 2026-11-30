using Microsoft.EntityFrameworkCore;
using YukiGamingStore.PaymentService.Data;
using YukiGamingStore.PaymentService.DTOs;
using YukiGamingStore.PaymentService.Models;
using YukiGamingStore.Shared;

namespace YukiGamingStore.PaymentService.Services;

public sealed class PaymentService(PaymentDbContext db) : IPaymentService
{
    private static readonly HashSet<string> AllowedStatuses =
        new(StringComparer.OrdinalIgnoreCase) { "pending", "success", "failed", "refunded" };

    public async Task<PaymentOperationResult> CreateAsync(
        CreatePaymentRequest request,
        CancellationToken cancellationToken)
    {
        if (request.OrderId <= 0)
            return Failure("Đơn hàng không hợp lệ.");
        if (request.Amount < 0)
            return Failure("Số tiền thanh toán không hợp lệ.");
        if (!PaymentMethods.TryNormalize(request.Gateway, out var gateway))
            return Failure(PaymentMethods.InvalidMessage);

        var orderExists = await db.DonHangs.AsNoTracking()
            .AnyAsync(order => order.Id == request.OrderId, cancellationToken);
        if (!orderExists)
            return Failure("Không tìm thấy đơn hàng.");

        var existing = await db.ThanhToans.AsNoTracking()
            .FirstOrDefaultAsync(payment => payment.DonHangId == request.OrderId, cancellationToken);
        if (existing is not null)
            return Success(Map(existing), "Thanh toán đã được khởi tạo trước đó.");

        var now = DateTime.Now;
        var payment = new ThanhToan
        {
            DonHangId = request.OrderId,
            CongThanhToan = gateway,
            SoTien = request.Amount,
            TrangThai = "pending",
            CreatedAt = now,
            UpdatedAt = now
        };
        db.ThanhToans.Add(payment);
        await db.SaveChangesAsync(cancellationToken);
        return Success(Map(payment), "Khởi tạo thanh toán thành công.");
    }

    public async Task<PaymentDto?> GetByOrderIdAsync(long orderId, CancellationToken cancellationToken)
    {
        var payment = await db.ThanhToans.AsNoTracking()
            .FirstOrDefaultAsync(item => item.DonHangId == orderId, cancellationToken);
        return payment is null ? null : Map(payment);
    }

    public async Task<PaymentOperationResult> UpdateStatusAsync(
        long paymentId,
        UpdatePaymentStatusRequest request,
        CancellationToken cancellationToken)
    {
        var status = (request.Status ?? "").Trim().ToLowerInvariant();
        if (!AllowedStatuses.Contains(status))
            return Failure("Trạng thái thanh toán không hợp lệ.");

        var payment = await db.ThanhToans.FirstOrDefaultAsync(
            item => item.Id == paymentId,
            cancellationToken);
        if (payment is null)
            return Failure("Không tìm thấy giao dịch thanh toán.");

        // Gọi lại cùng trạng thái (bấm 2 lần, gửi lại callback) thì không ghi gì thêm.
        if (string.Equals(payment.TrangThai, status, StringComparison.OrdinalIgnoreCase))
            return Success(Map(payment), "Trạng thái thanh toán không thay đổi.");
        if (!CanChange(payment.TrangThai, status))
            return Failure($"Không thể chuyển thanh toán từ \"{payment.TrangThai}\" sang \"{status}\".");

        var fromStatus = payment.TrangThai;
        var orderId = payment.DonHangId;
        var now = DateTime.Now;
        var orderPaymentStatus = status switch
        {
            "success" => "da_thanh_toan",
            "failed" => "thanh_toan_that_bai",
            "refunded" => "da_hoan_tien",
            _ => "chua_thanh_toan"
        };

        // Ghi bằng UPDATE có điều kiện trong 1 transaction, khóa dòng đơn trước (cùng thứ tự với OrderService.CancelAsync):
        // khách hủy đơn đúng lúc đang xác nhận thanh toán thì một trong hai bên phải chờ bên kia xong,
        // không thể ghi "đã thanh toán" cho đơn vừa bị hủy.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var orderRows = await db.DonHangs
            .Where(item => item.Id == orderId
                && (status != "success" || (item.TrangThaiDonHang != "da_huy" && item.TrangThaiDonHang != "da_hoan_tien")))
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.TrangThaiThanhToan, orderPaymentStatus), cancellationToken);
        if (orderRows == 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Failure(status == "success"
                ? "Đơn hàng đã hủy nên không thể ghi nhận thanh toán."
                : "Không tìm thấy đơn hàng của giao dịch.");
        }

        var paymentQuery = db.ThanhToans.Where(item => item.Id == paymentId && item.TrangThai == fromStatus);
        var paymentRows = status == "success"
            ? await paymentQuery.ExecuteUpdateAsync(setters => setters
                    .SetProperty(item => item.TrangThai, status)
                    .SetProperty(item => item.MaGiaoDich, item => request.TransactionCode ?? item.MaGiaoDich)
                    .SetProperty(item => item.DuLieuCallback, item => request.CallbackData ?? item.DuLieuCallback)
                    .SetProperty(item => item.ThoiGianThanhToan, item => item.ThoiGianThanhToan ?? now)
                    .SetProperty(item => item.UpdatedAt, now),
                cancellationToken)
            : await paymentQuery.ExecuteUpdateAsync(setters => setters
                    .SetProperty(item => item.TrangThai, status)
                    .SetProperty(item => item.MaGiaoDich, item => request.TransactionCode ?? item.MaGiaoDich)
                    .SetProperty(item => item.DuLieuCallback, item => request.CallbackData ?? item.DuLieuCallback)
                    .SetProperty(item => item.UpdatedAt, now),
                cancellationToken);
        if (paymentRows == 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Failure("Trạng thái thanh toán vừa thay đổi ở nơi khác, vui lòng tải lại trang.");
        }

        await transaction.CommitAsync(cancellationToken);
        var updated = await db.ThanhToans.AsNoTracking().FirstAsync(item => item.Id == paymentId, cancellationToken);
        return Success(Map(updated), "Cập nhật trạng thái thanh toán thành công.");
    }

    // pending -> success | failed; failed -> success (thử lại) | pending; success -> refunded.
    // Không cho đi ngược từ "success"/"refunded" về chờ, tránh mất dấu khoản tiền đã thu/đã hoàn.
    private static bool CanChange(string? from, string to) => (from?.ToLowerInvariant(), to) switch
    {
        ("pending", "success" or "failed") => true,
        ("failed", "success" or "pending") => true,
        ("success", "refunded") => true,
        _ => false
    };

    private static PaymentDto Map(ThanhToan payment) => new(
        payment.Id,
        payment.DonHangId,
        payment.MaGiaoDich,
        payment.CongThanhToan,
        payment.SoTien,
        payment.TrangThai,
        payment.ThoiGianThanhToan,
        payment.CreatedAt,
        payment.UpdatedAt);

    private static PaymentOperationResult Success(PaymentDto payment, string message) =>
        new(true, message, payment);

    private static PaymentOperationResult Failure(string message) =>
        new(false, message, null);
}
