using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace YukiGamingStore.Controllers;

// Trang báo lỗi theo mã HTTP (404, 400, 403...). Program.cs gọi UseStatusCodePagesWithReExecute("/loi/{0}")
// nên mọi phản hồi lỗi KHÔNG có nội dung (NotFound(), BadRequest()...) được chạy lại vào đây.
// Trước đây địa chỉ sai hoặc sản phẩm không tồn tại chỉ hiện một trang trắng.
[IgnoreAntiforgeryToken] // request gốc có thể là POST; token đã được kiểm (hoặc chính nó là lỗi 400 do token sai)
public class LoiController : Controller
{
    [Route("/loi/{code:int}")]
    public IActionResult StatusPage(int code)
    {
        var reExecute = HttpContext.Features.Get<IStatusCodeReExecuteFeature>();
        if (reExecute is null) return Redirect("/"); // mở thẳng /loi/404 trên thanh địa chỉ

        // Gọi bằng fetch/AJAX, hoặc file tĩnh (ảnh, css, js) bị thiếu: giữ phản hồi rỗng như cũ.
        if (Path.HasExtension(reExecute.OriginalPath)
            || Request.Headers.XRequestedWith == "XMLHttpRequest"
            || Request.Headers.Accept.ToString().Contains("application/json", StringComparison.OrdinalIgnoreCase))
            return StatusCode(code);

        Response.StatusCode = code;
        ViewData["OriginalPath"] = reExecute.OriginalPath;
        return View("StatusPage", code);
    }
}
