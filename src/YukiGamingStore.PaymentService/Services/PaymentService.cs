using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.PaymentService.Data;
using YukiGamingStore.PaymentService.DTOs;
using YukiGamingStore.PaymentService.Models;
using YukiGamingStore.Shared;

namespace YukiGamingStore.PaymentService.Services;

// Chủ sở hữu duy nhất của dữ liệu thanh toán (Database per Service): bảng thanh_toans nằm trong database riêng
// YukiGamingStore_Payment. Service này KHÔNG đọc/ghi bảng đơn hàng nữa:
// - "Đơn đã trả tiền chưa" (don_hangs.trang_thai_thanh_toan) do phía đơn hàng quyết định và tự ghi, vì chỉ phía đơn
//   mới chặn được việc ghi nhận tiền cho đơn vừa bị hủy (khóa dòng đơn trong database của nó).
// - Ở đây chỉ lưu bản ghi giao dịch: chờ / thành công / thất bại / đã hoàn tiền, mã giao dịch, thời điểm trả.
public sealed class PaymentService(PaymentDbContext db) : IPaymentService
{
    private static readonly HashSet<string> AllowedStatuses =
        new(StringComparer.OrdinalIgnoreCase) { "pending", "success", "failed", "refunded" };

    // Bên gọi (OrderService, hoặc WebMvc khi chạy dự phòng) vừa tạo đơn nên đơn chắc chắn tồn tại;
    // service không đọc database đơn hàng để kiểm tra lại. Mỗi đơn chỉ 1 bản ghi (chỉ mục duy nhất don_hang_id).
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
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Hai bên cùng tạo cho một đơn (OrderService và lần tự tạo lại của WebMvc): bên sau vướng chỉ mục duy nhất.
            db.ChangeTracker.Clear();
            var winner = await db.ThanhToans.AsNoTracking()
                .FirstOrDefaultAsync(item => item.DonHangId == request.OrderId, cancellationToken);
            if (winner is null)
                throw;
            return Success(Map(winner), "Thanh toán đã được khởi tạo trước đó.");
        }
        return Success(Map(payment), "Khởi tạo thanh toán thành công.");
    }

    public async Task<PaymentDto?> GetByOrderIdAsync(long orderId, CancellationToken cancellationToken)
    {
        var payment = await db.ThanhToans.AsNoTracking()
            .FirstOrDefaultAsync(item => item.DonHangId == orderId, cancellationToken);
        return payment is null ? null : Map(payment);
    }

    public async Task<PaymentDto?> GetByTransactionAsync(string transactionCode, CancellationToken cancellationToken)
    {
        var code = (transactionCode ?? "").Trim();
        if (code.Length == 0)
            return null;
        var payment = await db.ThanhToans.AsNoTracking()
            .FirstOrDefaultAsync(item => item.MaGiaoDich == code, cancellationToken);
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

        var payment = await db.ThanhToans.AsNoTracking().FirstOrDefaultAsync(
            item => item.Id == paymentId,
            cancellationToken);
        if (payment is null)
            return Failure("Không tìm thấy giao dịch thanh toán.");

        // Gọi lại cùng trạng thái (bấm 2 lần, gửi lại callback) thì không ghi gì thêm.
        if (string.Equals(payment.TrangThai, status, StringComparison.OrdinalIgnoreCase))
            return Success(Map(payment), "Trạng thái thanh toán không thay đổi.");
        if (!CanChange(payment.TrangThai, status))
            return Failure($"Không thể chuyển thanh toán từ \"{payment.TrangThai}\" sang \"{status}\".");

        // Một mã giao dịch ngân hàng chỉ được ghi nhận cho một đơn.
        var transactionCode = string.IsNullOrWhiteSpace(request.TransactionCode) ? null : request.TransactionCode.Trim();
        if (transactionCode?.Length > 255)
            return Failure("Mã giao dịch không hợp lệ.");
        if (await UsedElsewhereAsync())
            return Failure("Mã giao dịch đã được dùng cho đơn khác.");

        async Task<bool> UsedElsewhereAsync() => transactionCode is not null && await db.ThanhToans.AsNoTracking()
            .AnyAsync(item => item.MaGiaoDich == transactionCode && item.Id != paymentId, cancellationToken);

        var fromStatus = payment.TrangThai;
        var now = DateTime.Now;
        // UPDATE có điều kiện trạng thái cũ: 2 yêu cầu đổi cùng lúc thì chỉ 1 yêu cầu được ghi.
        var paymentQuery = db.ThanhToans.Where(item => item.Id == paymentId && item.TrangThai == fromStatus);
        int rows;
        try
        {
            rows = status == "success"
                ? await paymentQuery.ExecuteUpdateAsync(setters => setters
                        .SetProperty(item => item.TrangThai, status)
                        .SetProperty(item => item.MaGiaoDich, item => transactionCode ?? item.MaGiaoDich)
                        .SetProperty(item => item.DuLieuCallback, item => request.CallbackData ?? item.DuLieuCallback)
                        .SetProperty(item => item.ThoiGianThanhToan, item => item.ThoiGianThanhToan ?? now)
                        .SetProperty(item => item.UpdatedAt, now),
                    cancellationToken)
                : await paymentQuery.ExecuteUpdateAsync(setters => setters
                        .SetProperty(item => item.TrangThai, status)
                        .SetProperty(item => item.MaGiaoDich, item => transactionCode ?? item.MaGiaoDich)
                        .SetProperty(item => item.DuLieuCallback, item => request.CallbackData ?? item.DuLieuCallback)
                        .SetProperty(item => item.UpdatedAt, now),
                    cancellationToken);
        }
        catch (DbException)
        {
            // Cùng một mã giao dịch được ghi cho 2 đơn song song: đơn sau vướng chỉ mục duy nhất (db/31).
            if (await UsedElsewhereAsync())
                return Failure("Mã giao dịch đã được dùng cho đơn khác.");
            throw;
        }
        var updated = await db.ThanhToans.AsNoTracking().FirstAsync(item => item.Id == paymentId, cancellationToken);
        if (rows == 0)
        {
            // Bên kia vừa ghi đúng trạng thái này (vd. ngân hàng gửi trùng webhook cùng lúc): coi như đã xong.
            return string.Equals(updated.TrangThai, status, StringComparison.OrdinalIgnoreCase)
                ? Success(Map(updated), "Trạng thái thanh toán không thay đổi.")
                : Failure("Trạng thái thanh toán vừa thay đổi ở nơi khác, vui lòng tải lại trang.");
        }
        return Success(Map(updated), "Cập nhật trạng thái thanh toán thành công.");
    }

    // Ghi mã giao dịch vào bản ghi CHƯA thành công, chưa đổi trạng thái. Hai đơn cùng gửi một mã song song thì chỉ mục
    // duy nhất (db/31) chỉ nhận 1 đơn, nên đơn kia bị từ chối TRƯỚC khi được ghi "đã thanh toán".
    public async Task<PaymentOperationResult> ReserveTransactionAsync(long paymentId, string? transactionCode, CancellationToken cancellationToken)
    {
        var code = (transactionCode ?? "").Trim();
        if (code.Length is 0 or > 255)
            return Failure("Mã giao dịch không hợp lệ.");
        Task<bool> UsedElsewhereAsync() => db.ThanhToans.AsNoTracking()
            .AnyAsync(item => item.MaGiaoDich == code && item.Id != paymentId, cancellationToken);
        if (await UsedElsewhereAsync())
            return Failure("Mã giao dịch đã được dùng cho đơn khác.");
        try
        {
            await db.ThanhToans.Where(item => item.Id == paymentId && (item.TrangThai == "pending" || item.TrangThai == "failed"))
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(item => item.MaGiaoDich, code)
                    .SetProperty(item => item.UpdatedAt, DateTime.Now), cancellationToken);
        }
        catch (DbException)
        {
            if (await UsedElsewhereAsync())
                return Failure("Mã giao dịch đã được dùng cho đơn khác.");
            throw;
        }
        var payment = await db.ThanhToans.AsNoTracking().FirstOrDefaultAsync(item => item.Id == paymentId, cancellationToken);
        return payment is null ? Failure("Không tìm thấy giao dịch thanh toán.") : Success(Map(payment), "Đã giữ mã giao dịch.");
    }

    // Đơn bị hủy: thanh toán đang chờ -> thất bại; đã thu (online, mô phỏng) -> đã hoàn tiền.
    // Gọi lại nhiều lần không đổi gì thêm. Đồ án không nối cổng thật nên "hoàn tiền" chỉ là ghi nhận.
    public async Task<OrderPaymentResult> CancelForOrderAsync(long orderId, CancellationToken cancellationToken)
    {
        var now = DateTime.Now;
        var failed = await db.ThanhToans
            .Where(item => item.DonHangId == orderId && item.TrangThai == "pending")
            .ExecuteUpdateAsync(setters => setters
                    .SetProperty(item => item.TrangThai, "failed")
                    .SetProperty(item => item.UpdatedAt, now),
                cancellationToken);
        var refunded = await db.ThanhToans
            .Where(item => item.DonHangId == orderId && item.TrangThai == "success")
            .ExecuteUpdateAsync(setters => setters
                    .SetProperty(item => item.TrangThai, "refunded")
                    .SetProperty(item => item.UpdatedAt, now),
                cancellationToken);
        return await OrderResultAsync(orderId, failed + refunded > 0, cancellationToken);
    }

    // Đơn COD đã giao: tiền đã thu khi giao hàng.
    public async Task<OrderPaymentResult> MarkCollectedAsync(long orderId, CancellationToken cancellationToken)
    {
        var now = DateTime.Now;
        var rows = await db.ThanhToans
            .Where(item => item.DonHangId == orderId && item.TrangThai == "pending")
            .ExecuteUpdateAsync(setters => setters
                    .SetProperty(item => item.TrangThai, "success")
                    .SetProperty(item => item.ThoiGianThanhToan, now)
                    .SetProperty(item => item.UpdatedAt, now),
                cancellationToken);
        return await OrderResultAsync(orderId, rows > 0, cancellationToken);
    }

    // Đơn được duyệt hoàn tiền: khoản đã thu (hoặc đang ghi chờ) chuyển "refunded".
    public async Task<OrderPaymentResult> RefundForOrderAsync(long orderId, CancellationToken cancellationToken)
    {
        var now = DateTime.Now;
        var rows = await db.ThanhToans
            .Where(item => item.DonHangId == orderId && (item.TrangThai == "success" || item.TrangThai == "pending"))
            .ExecuteUpdateAsync(setters => setters
                    .SetProperty(item => item.TrangThai, "refunded")
                    .SetProperty(item => item.UpdatedAt, now),
                cancellationToken);
        return await OrderResultAsync(orderId, rows > 0, cancellationToken);
    }

    private async Task<OrderPaymentResult> OrderResultAsync(long orderId, bool changed, CancellationToken cancellationToken)
    {
        var payment = await GetByOrderIdAsync(orderId, cancellationToken);
        return payment is null
            ? new OrderPaymentResult(false, false, "Đơn này chưa có bản ghi thanh toán.", null)
            : new OrderPaymentResult(true, changed, changed ? "Đã cập nhật thanh toán." : "Thanh toán không thay đổi.", payment);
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
