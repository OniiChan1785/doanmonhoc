using Microsoft.AspNetCore.Mvc;
using YukiGamingStore.Helpers;

namespace YukiGamingStore.Controllers;

// Chỉ tồn tại khi chạy ở chế độ Development: xem các email mà website "gửi" khi chưa có SMTP thật.
public class DevController(DevMailbox mailbox, IWebHostEnvironment environment) : Controller
{
    [HttpGet("/dev/mailbox")]
    public IActionResult Mailbox()
    {
        if (!environment.IsDevelopment()) return NotFound();
        return View(mailbox.All());
    }
}
