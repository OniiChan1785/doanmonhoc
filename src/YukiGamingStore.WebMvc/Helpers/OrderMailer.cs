using System.Net;
using YukiGamingStore.Integrations.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using YukiGamingStore.Models;

namespace YukiGamingStore.Helpers;

public enum OrderMailKind { Placed, Paid, StatusChanged, Tracking }

// Gửi email cho khách khi đặt hàng, khi đơn VietQR được ghi nhận thanh toán và khi admin đổi trạng thái đơn.
// Gửi ở nền (SMTP có thể mất vài chục giây) nên không làm chậm trang đặt hàng; lỗi gửi chỉ ghi log.
// Cùng một sự kiện của cùng một đơn chỉ gửi một lần (khách bấm đặt 2 lần, ngân hàng gửi lại webhook...).
public sealed class OrderMailer(
    IServiceScopeFactory scopes,
    IEmailSender emailSender,
    IMemoryCache cache,
    IHttpContextAccessor httpContextAccessor,
    ILogger<OrderMailer> logger)
{
    // Tên miền dành riêng cho thử nghiệm/tài liệu (RFC 2606): không có hộp thư thật, gửi chỉ sinh thư báo lỗi.
    private static readonly string[] ReservedDomains = [".test", ".example", ".invalid", ".localhost", "@example.com", "@example.org", "@example.net"];

    public void Queue(string orderCode, OrderMailKind kind, string? statusCode = null)
    {
        var key = $"order-mail:{kind}:{orderCode}:{statusCode}";
        if (cache.TryGetValue(key, out _)) return;
        cache.Set(key, true, TimeSpan.FromDays(1));

        var request = httpContextAccessor.HttpContext?.Request;
        var baseUrl = request == null ? "" : $"{request.Scheme}://{request.Host}";
        _ = Task.Run(async () =>
        {
            try
            {
                await SendAsync(orderCode, kind, statusCode, baseUrl);
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Could not send {Kind} email for order {OrderCode}.", kind, orderCode);
            }
        });
    }

    private async Task SendAsync(string orderCode, OrderMailKind kind, string? statusCode, string baseUrl)
    {
        await using var scope = scopes.CreateAsyncScope();
        // Đơn nằm ở database của OrderService: lấy qua API quản trị (kèm các dòng hàng).
        var order = await scope.ServiceProvider.GetRequiredService<YukiGamingStore.Integrations.Admin.AdminOrderApiClient>()
            .GetByCodeAsync(orderCode, CancellationToken.None);
        if (order == null) return;

        // Không có email người nhận trên đơn thì gửi tới email tài khoản, lấy từ UserService (database riêng).
        var to = order.EmailNguoiNhan?.Trim();
        if (string.IsNullOrWhiteSpace(to) && order.TaiKhoanId is { } accountId)
            to = (await scope.ServiceProvider.GetRequiredService<IUserApiClient>().GetByIdAsync(accountId, CancellationToken.None))?.Email;
        if (string.IsNullOrWhiteSpace(to) || ReservedDomains.Any(d => to.EndsWith(d, StringComparison.OrdinalIgnoreCase)))
            return;

        var link = string.IsNullOrEmpty(baseUrl) ? null : $"{baseUrl}/don-hang/{Uri.EscapeDataString(order.MaDonHang)}";
        var (subject, body) = kind switch
        {
            OrderMailKind.Placed => ($"Đã nhận đơn hàng {order.MaDonHang} - YUKI Gaming Store", EmailTemplates.OrderPlaced(order, link)),
            OrderMailKind.Paid => ($"Đã nhận thanh toán đơn {order.MaDonHang} - YUKI Gaming Store",
                EmailTemplates.OrderUpdate(order, "Chúng tôi đã nhận được thanh toán. Đơn hàng đang được chuẩn bị.", link)),
            OrderMailKind.Tracking => ($"Mã vận đơn của đơn {order.MaDonHang} - YUKI Gaming Store",
                EmailTemplates.OrderUpdate(order, $"Đơn hàng được giao qua {order.DonViVanChuyen}, mã vận đơn {order.MaVanDon}.", link)),
            _ => ($"Đơn {order.MaDonHang}: {ViewHelpers.StatusText(statusCode)} - YUKI Gaming Store",
                EmailTemplates.OrderUpdate(order, $"Đơn hàng của bạn đã chuyển sang trạng thái \"{ViewHelpers.StatusText(statusCode)}\".", link)),
        };
        await emailSender.SendAsync(to, subject, body, CancellationToken.None);
        logger.LogInformation("Sent {Kind} email for order {OrderCode}.", kind, order.MaDonHang);
    }
}
