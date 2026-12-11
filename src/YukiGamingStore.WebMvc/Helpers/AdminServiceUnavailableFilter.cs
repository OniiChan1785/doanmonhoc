using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using YukiGamingStore.Integrations.Admin;

namespace YukiGamingStore.Helpers;

// Trang admin đọc/ghi sản phẩm và đơn hàng qua API của CatalogService/OrderService. Service không phản hồi thì trả 503
// (trang lỗi chung) thay vì lỗi 500, và ghi log để biết service nào đang tắt.
public sealed class AdminServiceUnavailableFilter : Attribute, IExceptionFilter
{
    public void OnException(ExceptionContext context)
    {
        if (!AdminApi.IsUnavailable(context.Exception) || context.HttpContext.RequestAborted.IsCancellationRequested) return;
        context.HttpContext.RequestServices.GetRequiredService<ILogger<AdminServiceUnavailableFilter>>()
            .LogWarning(context.Exception, "Catalog/Order API unavailable for admin page {Path}.", context.HttpContext.Request.Path);
        context.Result = new StatusCodeResult(StatusCodes.Status503ServiceUnavailable);
        context.ExceptionHandled = true;
    }
}
