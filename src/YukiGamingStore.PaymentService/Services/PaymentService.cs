using Microsoft.EntityFrameworkCore;
using YukiGamingStore.PaymentService.Data;
using YukiGamingStore.PaymentService.DTOs;
using YukiGamingStore.PaymentService.Models;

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
            CongThanhToan = string.IsNullOrWhiteSpace(request.Gateway) ? "cod" : request.Gateway,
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

        payment.TrangThai = status;
        payment.MaGiaoDich = request.TransactionCode ?? payment.MaGiaoDich;
        payment.DuLieuCallback = request.CallbackData ?? payment.DuLieuCallback;
        payment.UpdatedAt = DateTime.Now;
        if (status == "success")
            payment.ThoiGianThanhToan ??= DateTime.Now;

        var order = await db.DonHangs.FirstOrDefaultAsync(
            item => item.Id == payment.DonHangId,
            cancellationToken);
        if (order is not null)
        {
            order.TrangThaiThanhToan = status switch
            {
                "success" => "da_thanh_toan",
                "failed" => "thanh_toan_that_bai",
                "refunded" => "da_hoan_tien",
                _ => "chua_thanh_toan"
            };
        }

        await db.SaveChangesAsync(cancellationToken);
        return Success(Map(payment), "Cập nhật trạng thái thanh toán thành công.");
    }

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
