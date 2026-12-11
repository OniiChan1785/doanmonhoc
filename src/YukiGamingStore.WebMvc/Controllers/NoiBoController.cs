using Microsoft.AspNetCore.Mvc;
using YukiGamingStore.Models;
using YukiGamingStore.Shared;

namespace YukiGamingStore.Controllers;

// API nội bộ của WebMvc cho các microservice (bắt buộc khóa X-Internal-Api-Key).
// Thông báo (chuông admin/khách) nằm trong database của WebMvc: OrderService có database riêng nên không ghi thẳng
// bảng thong_baos nữa mà gửi qua đây sau khi tạo/hủy đơn.
[ApiController]
[Route("api/noi-bo")]
[IgnoreAntiforgeryToken] // service gọi bằng khóa nội bộ, không có cookie/token biểu mẫu
public sealed class NoiBoController(YukiDbContext db) : ControllerBase
{
    public sealed record NotificationItem(string DoiTuong, string Loai, string TieuDe, string NoiDung, string? Link, long? TaiKhoanId);
    public sealed record NotificationBatch(List<NotificationItem>? Items);

    [HttpPost("thong-bao")]
    public async Task<IActionResult> ThongBao([FromBody] NotificationBatch body, CancellationToken cancellationToken)
    {
        if (!InternalApiKey.IsValid(HttpContext))
            return Unauthorized(new { message = "Thiếu hoặc sai khóa nội bộ." });
        var items = body.Items ?? new List<NotificationItem>();
        // Thông báo cho khách phải có tài khoản cụ thể (TaiKhoanId null = gửi mọi khách, không cho service làm việc đó).
        if (items.Count is 0 or > 20 || items.Any(item =>
                item.DoiTuong is not ("admin" or "customer")
                || (item.DoiTuong == "customer" && item.TaiKhoanId is null or <= 0)
                || string.IsNullOrWhiteSpace(item.TieuDe) || item.TieuDe.Length > 255
                || string.IsNullOrWhiteSpace(item.NoiDung) || item.NoiDung.Length > 2000
                || (item.Link is not null && (!item.Link.StartsWith('/') || item.Link.StartsWith("//")))))
            return BadRequest(new { message = "Thông báo không hợp lệ." });

        var now = DateTime.Now;
        foreach (var item in items)
        {
            db.ThongBaos.Add(new ThongBao
            {
                DoiTuong = item.DoiTuong,
                TaiKhoanId = item.DoiTuong == "customer" ? item.TaiKhoanId : null,
                Loai = string.IsNullOrWhiteSpace(item.Loai) ? "don_hang" : item.Loai.Trim(),
                TieuDe = item.TieuDe.Trim(),
                NoiDung = item.NoiDung.Trim(),
                Link = item.Link,
                DaDoc = false,
                CreatedAt = now
            });
        }
        await db.SaveChangesAsync(cancellationToken);
        return Ok(new { saved = items.Count });
    }
}
