using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.Integrations.Payments;
using YukiGamingStore.Models;

namespace YukiGamingStore.Helpers;

public enum QrPaymentOutcome { Paid, AlreadyPaid, OrderNotFound, AmountMismatch, DuplicateTransaction, Rejected }

public sealed record QrPaymentResult(QrPaymentOutcome Outcome, string Message)
{
    public bool Success => Outcome is QrPaymentOutcome.Paid or QrPaymentOutcome.AlreadyPaid;
}

// Nơi DUY NHẤT ghi nhận đơn VietQR đã thanh toán, dùng chung cho webhook thật và nút giả lập (ThanhToanQrController):
// kiểm tra đơn + số tiền -> PaymentService.UpdateStatusAsync("success") qua ApiGateway (Gateway không phản hồi thì ghi
// thẳng DB cùng luật) -> đơn "Chờ xác nhận" tự sang "Đang chuẩn bị" -> báo khách và admin.
// Gửi lại cùng một webhook không ghi hay báo lần hai.
public sealed class QrPaymentProcessor(
    YukiDbContext db, IPaymentApiClient paymentApi, ILogger<QrPaymentProcessor> logger, OrderMailer? mailer = null)
{
    public async Task<QrPaymentResult> ConfirmAsync(
        string compactOrderCode, decimal amount, string transactionCode, string callback, bool simulated, CancellationToken cancellationToken)
    {
        var order = await db.DonHangs.AsNoTracking().FirstOrDefaultAsync(
            d => d.DeletedAt == null && d.MaDonHang.Replace("-", "") == compactOrderCode, cancellationToken);
        if (order == null || !ViewHelpers.UsesQrPayment(order.PhuongThucThanhToan))
        {
            logger.LogWarning("Payment {Transaction}: no VietQR order matches {OrderCode}.", transactionCode, compactOrderCode);
            return new(QrPaymentOutcome.OrderNotFound, "Không tìm thấy đơn VietQR khớp với giao dịch.");
        }

        var payment = await db.ThanhToans.AsNoTracking().FirstOrDefaultAsync(t => t.DonHangId == order.Id, cancellationToken);
        if (payment == null)
        {
            logger.LogWarning("Payment {Transaction}: order {OrderCode} has no payment record.", transactionCode, order.MaDonHang);
            return new(QrPaymentOutcome.Rejected, "Không tìm thấy giao dịch thanh toán của đơn này. Vui lòng liên hệ cửa hàng.");
        }

        if (order.TrangThaiThanhToan == "da_thanh_toan")
        {
            // Lần trước có thể dừng giữa chừng sau khi ghi thanh toán: làm nốt bước đổi trạng thái đơn.
            await StartPreparingAsync(order.Id, cancellationToken);
            if (payment.MaGiaoDich != transactionCode && !simulated)
                await WarnAdminAsync(order, transactionCode, $"Đơn {order.MaDonHang} đã thanh toán trước đó nhưng nhận thêm giao dịch {transactionCode} ({ViewHelpers.Vnd(amount)}). Cần kiểm tra để hoàn tiền.", cancellationToken);
            return new(QrPaymentOutcome.AlreadyPaid, "Đơn đã được thanh toán trước đó.");
        }

        if (await db.ThanhToans.AsNoTracking().AnyAsync(t => t.MaGiaoDich == transactionCode && t.DonHangId != order.Id, cancellationToken))
        {
            logger.LogWarning("Payment {Transaction} was already used by another order; ignored for {OrderCode}.", transactionCode, order.MaDonHang);
            return new(QrPaymentOutcome.DuplicateTransaction, "Mã giao dịch đã được dùng cho đơn khác.");
        }

        if (amount != order.TongTien)
        {
            logger.LogWarning("Payment {Transaction}: amount {Amount} does not match order {OrderCode} total {Total}.",
                transactionCode, amount, order.MaDonHang, order.TongTien);
            await WarnAdminAsync(order, transactionCode, $"Giao dịch {transactionCode} chuyển {ViewHelpers.Vnd(amount)}, không khớp tổng tiền {ViewHelpers.Vnd(order.TongTien)} của đơn {order.MaDonHang}. Đơn chưa được ghi nhận thanh toán.", cancellationToken);
            return new(QrPaymentOutcome.AmountMismatch, "Số tiền không khớp với đơn hàng.");
        }

        string? error;
        string? recordedTransaction;
        try
        {
            var result = await paymentApi.UpdateStatusAsync(payment.Id, "success", transactionCode, callback, cancellationToken);
            error = result.Success ? null : result.Message ?? "Không cập nhật được thanh toán.";
            recordedTransaction = result.Payment?.TransactionCode;
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException
            || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            logger.LogWarning(exception, "Payment API through Gateway is unavailable. VietQR payment is using the database fallback.");
            error = await MarkPaidInDatabaseAsync(payment, transactionCode, callback, cancellationToken);
            recordedTransaction = error == null
                ? await db.ThanhToans.AsNoTracking().Where(t => t.Id == payment.Id).Select(t => t.MaGiaoDich).FirstAsync(cancellationToken)
                : null;
        }

        // Ngân hàng gửi trùng cùng một webhook cùng lúc: bên kia vừa ghi xong thì đây không phải lỗi, không báo admin hoàn tiền.
        if (error != null && await db.ThanhToans.AsNoTracking().AnyAsync(
                t => t.Id == payment.Id && t.TrangThai == "success" && t.MaGiaoDich == transactionCode, cancellationToken))
        {
            await StartPreparingAsync(order.Id, cancellationToken);
            return new(QrPaymentOutcome.AlreadyPaid, "Đơn đã được thanh toán trước đó.");
        }

        if (error != null)
        {
            // Tiền đã vào nhưng đơn không nhận được nữa (vd. đã tự hủy vì quá hạn): admin phải hoàn tiền tay.
            logger.LogWarning("Payment {Transaction} for order {OrderCode} was rejected: {Error}", transactionCode, order.MaDonHang, error);
            if (!simulated)
                await WarnAdminAsync(order, transactionCode, $"Nhận {ViewHelpers.Vnd(amount)} (giao dịch {transactionCode}) nhưng không ghi nhận được cho đơn {order.MaDonHang}: {error} Cần kiểm tra để hoàn tiền.", cancellationToken);
            return new(QrPaymentOutcome.Rejected, error);
        }

        await StartPreparingAsync(order.Id, cancellationToken);
        // Một giao dịch khác vừa ghi nhận trước trong lúc này: bên đó đã báo rồi.
        if (recordedTransaction != transactionCode)
            return new(QrPaymentOutcome.AlreadyPaid, "Đơn đã được thanh toán trước đó.");

        logger.LogInformation("Order {OrderCode} paid {Amount} by VietQR, transaction {Transaction}, simulated {Simulated}.",
            order.MaDonHang, amount, transactionCode, simulated);
        var now = DateTime.Now;
        var note = simulated ? " (mô phỏng)" : "";
        db.ThongBaos.Add(new ThongBao
        {
            TaiKhoanId = order.TaiKhoanId, DoiTuong = "customer", Loai = "thanh_toan",
            TieuDe = "Thanh toán thành công " + order.MaDonHang,
            NoiDung = $"Đơn {order.MaDonHang} đã được thanh toán {ViewHelpers.Vnd(order.TongTien)} qua VietQR{note} và đang được chuẩn bị.",
            Link = "/don-hang/" + order.MaDonHang, DaDoc = false, CreatedAt = now,
        });
        db.ThongBaos.Add(new ThongBao
        {
            DoiTuong = "admin", Loai = "thanh_toan",
            TieuDe = "Đơn " + order.MaDonHang + " đã thanh toán",
            NoiDung = $"Khách {order.TenNguoiNhan} đã thanh toán {ViewHelpers.Vnd(order.TongTien)} qua VietQR{note} cho đơn {order.MaDonHang}, mã giao dịch {transactionCode}.",
            Link = $"/admin/don-hang/{order.Id}", DaDoc = false, CreatedAt = now,
        });
        await db.SaveChangesAsync(cancellationToken);
        mailer?.Queue(order.MaDonHang, OrderMailKind.Paid);
        return new(QrPaymentOutcome.Paid, "Đã ghi nhận thanh toán.");
    }

    // Đơn đã trả tiền thì tự xác nhận: "Chờ xác nhận" -> "Đang chuẩn bị". Không đụng đơn admin đã chuyển bước khác.
    private Task<int> StartPreparingAsync(long orderId, CancellationToken cancellationToken)
    {
        var now = DateTime.Now;
        return db.DonHangs
            .Where(d => d.Id == orderId && d.TrangThaiDonHang == "cho_xac_nhan" && d.TrangThaiThanhToan == "da_thanh_toan")
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(d => d.TrangThaiDonHang, "dang_chuan_bi")
                .SetProperty(d => d.UpdatedAt, now), cancellationToken);
    }

    // Mỗi giao dịch chỉ cảnh báo một lần dù ngân hàng gửi lại webhook nhiều lần.
    private async Task WarnAdminAsync(DonHang order, string transactionCode, string message, CancellationToken cancellationToken)
    {
        var title = $"Kiểm tra giao dịch {transactionCode}";
        if (await db.ThongBaos.AsNoTracking().AnyAsync(t => t.DoiTuong == "admin" && t.TieuDe == title, cancellationToken)) return;
        db.ThongBaos.Add(new ThongBao
        {
            DoiTuong = "admin", Loai = "thanh_toan", TieuDe = title, NoiDung = message,
            Link = $"/admin/don-hang/{order.Id}", DaDoc = false, CreatedAt = DateTime.Now,
        });
        await db.SaveChangesAsync(cancellationToken);
    }

    // Dự phòng khi PaymentService/Gateway không phản hồi: cùng luật với PaymentService.UpdateStatusAsync
    // (pending/failed -> success; không ghi "đã thanh toán" cho đơn đã hủy). Trả về câu lỗi hoặc null.
    private async Task<string?> MarkPaidInDatabaseAsync(
        ThanhToan payment, string transactionCode, string callback, CancellationToken cancellationToken)
    {
        // Đọc lại: PaymentService có thể đã ghi xong nhưng phản hồi bị mất giữa đường.
        var fromStatus = await db.ThanhToans.AsNoTracking().Where(t => t.Id == payment.Id).Select(t => t.TrangThai).FirstAsync(cancellationToken);
        if (fromStatus == "success") return null;
        if (fromStatus is not ("pending" or "failed"))
            return $"Không thể chuyển thanh toán từ \"{fromStatus}\" sang \"success\".";

        var now = DateTime.Now;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var orderRows = await db.DonHangs
            .Where(d => d.Id == payment.DonHangId && d.TrangThaiDonHang != "da_huy" && d.TrangThaiDonHang != "da_hoan_tien")
            .ExecuteUpdateAsync(setters => setters.SetProperty(d => d.TrangThaiThanhToan, "da_thanh_toan"), cancellationToken);
        if (orderRows == 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            return "Đơn hàng đã hủy nên không thể ghi nhận thanh toán.";
        }
        var paymentRows = await db.ThanhToans
            .Where(t => t.Id == payment.Id && t.TrangThai == fromStatus)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(t => t.TrangThai, "success")
                .SetProperty(t => t.MaGiaoDich, transactionCode)
                .SetProperty(t => t.DuLieuCallback, callback)
                .SetProperty(t => t.ThoiGianThanhToan, now)
                .SetProperty(t => t.UpdatedAt, now), cancellationToken);
        if (paymentRows == 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            return "Trạng thái thanh toán vừa thay đổi ở nơi khác, vui lòng tải lại trang.";
        }
        await transaction.CommitAsync(cancellationToken);
        return null;
    }
}
