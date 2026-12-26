using Microsoft.EntityFrameworkCore;
using YukiGamingStore.Integrations.Payments;
using YukiGamingStore.Integrations.Storefront;
using YukiGamingStore.Models;
using YukiGamingStore.Shared;

namespace YukiGamingStore.Helpers;

public enum QrPaymentOutcome { Paid, AlreadyPaid, OrderNotFound, AmountMismatch, DuplicateTransaction, Rejected, Unavailable }

public sealed record QrPaymentResult(QrPaymentOutcome Outcome, string Message)
{
    public bool Success => Outcome is QrPaymentOutcome.Paid or QrPaymentOutcome.AlreadyPaid;
}

// Kênh báo tiền vào: VietQR (webhook ngân hàng / nút giả lập) hoặc cổng VNPAY (ReturnUrl / IPN).
public enum PaymentChannel { VietQr, VnPay }

// Nơi DUY NHẤT ghi nhận đơn thanh toán online đã trả tiền: VietQR (webhook thật, nút giả lập - ThanhToanQrController)
// và cổng VNPAY (ReturnUrl, IPN - ThanhToanVnpayController) đi chung một đường nên luật ghi nhận giống hệt nhau.
// Database per Service: bản ghi giao dịch nằm ở database riêng của PaymentService, đơn hàng ở database của OrderService
// (đọc/ghi qua API api/orders/storefront/...), thông báo ở database của WebMvc.
// Không còn transaction chung, nên làm theo thứ tự:
//   1. Kiểm tra với PaymentService: có bản ghi (thiếu thì tạo), mã giao dịch chưa dùng cho đơn khác; kiểm tra số tiền;
//      giữ mã giao dịch cho đơn này.
//   2. OrderService QUYẾT ĐỊNH bằng 1 câu UPDATE có điều kiện "đơn chưa hủy": ghi "đã thanh toán" và chuyển
//      "Chờ xác nhận" -> "Đang chuẩn bị". Hủy đơn cũng khóa đúng dòng này nên hai việc không thể cùng thành công.
//   3. Báo khách và admin, rồi ghi bản ghi giao dịch "success" ở PaymentService.
// PaymentService/OrderService không phản hồi: trả Unavailable (HTTP 503) để ngân hàng gửi lại webhook; lần gửi lại
// đi vào nhánh "đã thanh toán" và làm nốt bước 3. Gửi lại cùng một webhook không ghi hay báo lần hai.
public sealed class QrPaymentProcessor(
    YukiDbContext db, IPaymentApiClient paymentApi, IStorefrontApiClient orders, ILogger<QrPaymentProcessor> logger,
    OrderMailer? mailer = null)
{
    private const string UnavailableMessage = "Hệ thống thanh toán đang bận, vui lòng thử lại sau ít phút.";

    public async Task<QrPaymentResult> ConfirmAsync(
        string compactOrderCode, decimal amount, string transactionCode, string callback, bool simulated, CancellationToken cancellationToken,
        PaymentChannel channel = PaymentChannel.VietQr)
    {
        var channelName = ChannelName(channel);
        DonHang? order;
        try
        {
            order = await orders.FindOrderForPaymentAsync(compactOrderCode, cancellationToken);
        }
        catch (Exception exception) when (PaymentApiClientExtensions.IsUnavailable(exception, cancellationToken))
        {
            logger.LogWarning(exception, "OrderService is unavailable while confirming {Channel} payment {Transaction} for {OrderCode}.",
                channelName, transactionCode, compactOrderCode);
            return new(QrPaymentOutcome.Unavailable, UnavailableMessage);
        }
        if (order == null || !Accepts(channel, order.PhuongThucThanhToan))
        {
            logger.LogWarning("Payment {Transaction}: no {Channel} order matches {OrderCode}.", transactionCode, channelName, compactOrderCode);
            return new(QrPaymentOutcome.OrderNotFound, $"Không tìm thấy đơn {channelName} khớp với giao dịch.");
        }

        try
        {
            if (order.TrangThaiThanhToan == "da_thanh_toan")
                return await AlreadyPaidAsync(order, amount, transactionCode, callback, simulated, cancellationToken);

            // Bước 1: bản ghi giao dịch ở PaymentService. Thiếu (PaymentService tắt lúc tạo đơn) thì tạo lại.
            var payment = await paymentApi.GetByOrderAsync(order.Id, cancellationToken)
                ?? (await paymentApi.CreateAsync(order.Id, order.PhuongThucThanhToan, order.TongTien, cancellationToken)).Payment;
            if (payment == null)
            {
                logger.LogWarning("Payment {Transaction}: order {OrderCode} has no payment record.", transactionCode, order.MaDonHang);
                return new(QrPaymentOutcome.Rejected, "Không tìm thấy giao dịch thanh toán của đơn này. Vui lòng liên hệ cửa hàng.");
            }

            var used = await paymentApi.GetByTransactionAsync(transactionCode, cancellationToken);
            if (used != null && used.OrderId != order.Id)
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

            if (payment.Status is not ("pending" or "failed" or "success"))
                return await RejectAsync(order, amount, transactionCode,
                    $"Không thể chuyển thanh toán từ \"{payment.Status}\" sang \"success\".", simulated, cancellationToken);

            // Giữ mã giao dịch trước khi ghi đơn "đã thanh toán": 2 đơn cùng gửi một mã đúng một lúc đều qua được bước đọc
            // ở trên, chỉ mục duy nhất của PaymentService chỉ cho 1 đơn giữ được.
            if (payment.Status != "success")
            {
                var reserved = await paymentApi.ReserveTransactionAsync(payment.Id, transactionCode, cancellationToken);
                if (!reserved.Success)
                {
                    logger.LogWarning("Payment {Transaction} could not be reserved for order {OrderCode}: {Message}", transactionCode, order.MaDonHang, reserved.Message);
                    return new(QrPaymentOutcome.DuplicateTransaction, reserved.Message ?? "Mã giao dịch đã được dùng cho đơn khác.");
                }
            }

            // Bước 2: OrderService quyết định (không ghi nhận tiền cho đơn đã hủy / đã hoàn tiền).
            var now = DateTime.Now;
            var marked = await orders.MarkPaidAsync(order.Id, cancellationToken);
            if (!marked.Accepted)
            {
                // Ngân hàng gửi trùng cùng một webhook cùng lúc: bên kia vừa ghi xong thì đây không phải lỗi.
                var current = marked.Order ?? order;
                if (current.TrangThaiThanhToan == "da_thanh_toan")
                    return await AlreadyPaidAsync(current, amount, transactionCode, callback, simulated, cancellationToken);
                return await RejectAsync(order, amount, transactionCode, "Đơn hàng đã hủy nên không thể ghi nhận thanh toán.", simulated, cancellationToken);
            }

            // Bước 3: báo khách và admin, rồi ghi bản ghi giao dịch.
            logger.LogInformation("Order {OrderCode} paid {Amount} by {Channel}, transaction {Transaction}, simulated {Simulated}.",
                order.MaDonHang, amount, channelName, transactionCode, simulated);
            var note = simulated ? " (mô phỏng)" : "";
            db.ThongBaos.Add(new ThongBao
            {
                TaiKhoanId = order.TaiKhoanId, DoiTuong = "customer", Loai = "thanh_toan",
                TieuDe = "Thanh toán thành công " + order.MaDonHang,
                NoiDung = $"Đơn {order.MaDonHang} đã được thanh toán {ViewHelpers.Vnd(order.TongTien)} qua {channelName}{note} và đang được chuẩn bị.",
                Link = "/don-hang/" + order.MaDonHang, DaDoc = false, CreatedAt = now,
            });
            db.ThongBaos.Add(new ThongBao
            {
                DoiTuong = "admin", Loai = "thanh_toan",
                TieuDe = "Đơn " + order.MaDonHang + " đã thanh toán",
                NoiDung = $"Khách {order.TenNguoiNhan} đã thanh toán {ViewHelpers.Vnd(order.TongTien)} qua {channelName}{note} cho đơn {order.MaDonHang}, mã giao dịch {transactionCode}.",
                Link = $"/admin/don-hang/{order.Id}", DaDoc = false, CreatedAt = now,
            });
            await db.SaveChangesAsync(cancellationToken);
            mailer?.Queue(order.MaDonHang, OrderMailKind.Paid);

            var recorded = await paymentApi.UpdateStatusAsync(payment.Id, "success", transactionCode, callback, cancellationToken);
            if (!recorded.Success)
                logger.LogError("Order {OrderCode} is paid but PaymentService did not record transaction {Transaction}: {Message}",
                    order.MaDonHang, transactionCode, recorded.Message);
            return new(QrPaymentOutcome.Paid, "Đã ghi nhận thanh toán.");
        }
        catch (Exception exception) when (PaymentApiClientExtensions.IsUnavailable(exception, cancellationToken))
        {
            logger.LogWarning(exception, "PaymentService or OrderService is unavailable while confirming {Channel} payment {Transaction} of order {OrderCode}.",
                channelName, transactionCode, order.MaDonHang);
            return new(QrPaymentOutcome.Unavailable, UnavailableMessage);
        }
    }

    public static string ChannelName(PaymentChannel channel) => channel == PaymentChannel.VnPay ? "VNPAY" : "VietQR";

    // Mỗi kênh chỉ ghi nhận cho đơn chọn đúng phương thức đó (đơn COD hay đơn VietQR không nhận tiền qua VNPAY và ngược lại).
    private static bool Accepts(PaymentChannel channel, string? method) =>
        channel == PaymentChannel.VnPay ? method == PaymentMethods.Vnpay : ViewHelpers.UsesQrPayment(method);

    // Đơn đã được ghi nhận thanh toán. Lần trước có thể dừng giữa chừng: làm nốt việc đổi trạng thái đơn
    // và ghi bản ghi giao dịch ở PaymentService (nếu chưa ghi). Không báo khách lần hai.
    private async Task<QrPaymentResult> AlreadyPaidAsync(
        DonHang order, decimal amount, string transactionCode, string callback, bool simulated, CancellationToken cancellationToken)
    {
        await orders.StartPreparingAsync(order.Id, cancellationToken);
        var payment = await paymentApi.GetByOrderAsync(order.Id, cancellationToken)
            ?? (await paymentApi.CreateAsync(order.Id, order.PhuongThucThanhToan, order.TongTien, cancellationToken)).Payment;
        if (payment is { Status: "pending" or "failed" })
            payment = (await paymentApi.UpdateStatusAsync(payment.Id, "success", transactionCode, callback, cancellationToken)).Payment ?? payment;
        if (payment?.TransactionCode != null && payment.TransactionCode != transactionCode && !simulated)
            await WarnAdminAsync(order, transactionCode, $"Đơn {order.MaDonHang} đã thanh toán trước đó nhưng nhận thêm giao dịch {transactionCode} ({ViewHelpers.Vnd(amount)}). Cần kiểm tra để hoàn tiền.", cancellationToken);
        return new(QrPaymentOutcome.AlreadyPaid, "Đơn đã được thanh toán trước đó.");
    }

    // Tiền đã vào nhưng đơn không nhận được nữa (vd. đã tự hủy vì quá hạn): admin phải hoàn tiền tay.
    private async Task<QrPaymentResult> RejectAsync(
        DonHang order, decimal amount, string transactionCode, string error, bool simulated, CancellationToken cancellationToken)
    {
        logger.LogWarning("Payment {Transaction} for order {OrderCode} was rejected: {Error}", transactionCode, order.MaDonHang, error);
        if (!simulated)
            await WarnAdminAsync(order, transactionCode, $"Nhận {ViewHelpers.Vnd(amount)} (giao dịch {transactionCode}) nhưng không ghi nhận được cho đơn {order.MaDonHang}: {error} Cần kiểm tra để hoàn tiền.", cancellationToken);
        return new(QrPaymentOutcome.Rejected, error);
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
}
