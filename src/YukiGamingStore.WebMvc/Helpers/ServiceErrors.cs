using System.Net;
using System.Text.Json;

namespace YukiGamingStore.Helpers;

// Phân loại lỗi khi WebMvc gọi service qua ApiGateway.
// "Không phản hồi" (lỗi kết nối, hết thời gian chờ, 5xx, dữ liệu trả về hỏng) thì được chuyển sang nhánh dự phòng.
// "Từ chối" (4xx: dữ liệu gửi lên không hợp lệ) nghĩa là service vẫn chạy và đã trả lời "không": phải báo cho người dùng,
// không được tự ghi thẳng database thay service (trước đây lỗi 400 vì form thiếu địa chỉ bị coi là service tắt,
// nhánh dự phòng ghi đơn với địa chỉ NULL và trang trả lỗi 500).
public static class ServiceErrors
{
    public static bool IsUnavailable(Exception exception, CancellationToken cancellationToken) =>
        (exception is HttpRequestException http && !IsRejected(http))
        || exception is JsonException
        || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested);

    // 408 (hết giờ chờ) và 429 (quá nhiều yêu cầu) là lỗi tạm thời của phía nhận, không phải dữ liệu sai.
    public static bool IsRejected(Exception exception) =>
        exception is HttpRequestException { StatusCode: { } status }
        && (int)status is >= 400 and < 500
        && status is not (HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests);
}
