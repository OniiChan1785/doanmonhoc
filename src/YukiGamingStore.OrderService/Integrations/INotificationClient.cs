namespace YukiGamingStore.OrderService.Integrations;

// Thông báo (chuông admin/khách) do WebMvc giữ trong database của nó. OrderService gửi qua API nội bộ
// của WebMvc (POST api/noi-bo/thong-bao) sau khi đã commit đơn, không ghi thẳng bảng thong_baos nữa.
public interface INotificationClient
{
    Task SendAsync(IReadOnlyList<OrderNotification> notifications, CancellationToken cancellationToken);
}

// DoiTuong: "admin" hoặc "customer" (kèm TaiKhoanId).
public sealed record OrderNotification(string DoiTuong, string Loai, string TieuDe, string NoiDung, string? Link, long? TaiKhoanId = null);
