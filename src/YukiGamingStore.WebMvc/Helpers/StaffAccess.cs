using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace YukiGamingStore.Helpers;

// Vai trò nhân viên ("staff"): vào được khu quản trị nhưng chỉ ở các trang vận hành hằng ngày
// (đơn hàng, hoàn trả, nhập hàng, liên hệ, thông báo). Không xem doanh thu, không sửa sản phẩm, giá,
// mã giảm giá, banner, danh mục, tài khoản, nhà phân phối. Kiểm tra ở máy chủ cho mọi request, không chỉ ẩn menu.
public static class StaffAccess
{
    public const string Role = "staff";
    public const string AdminRoles = "admin," + Role;
    public const string Home = "/admin/don-hang";

    private static readonly string[] AllowedPrefixes =
        ["/admin/don-hang", "/admin/hoan-tra", "/admin/nhap-hang", "/admin/lien-he", "/admin/thong-bao"];

    public static bool IsStaffOnly(System.Security.Claims.ClaimsPrincipal user) =>
        user.IsInRole(Role) && !user.IsInRole("admin");

    public static bool CanOpen(string? path)
    {
        var p = (path ?? "").TrimEnd('/').ToLowerInvariant();
        return AllowedPrefixes.Any(a => p == a || p.StartsWith(a + "/"));
    }
}

public sealed class StaffAccessFilterAttribute : ActionFilterAttribute
{
    public override void OnActionExecuting(ActionExecutingContext context)
    {
        var http = context.HttpContext;
        if (!StaffAccess.IsStaffOnly(http.User) || StaffAccess.CanOpen(http.Request.Path)) return;

        if (HttpMethods.IsGet(http.Request.Method))
        {
            var tempData = http.RequestServices.GetRequiredService<ITempDataDictionaryFactory>().GetTempData(http);
            if (http.Request.Path.Value?.TrimEnd('/') != "/admin")
                tempData["AdminError"] = "Tài khoản nhân viên không có quyền mở trang này.";
            context.Result = new RedirectResult(StaffAccess.Home);
        }
        else
        {
            context.Result = new StatusCodeResult(StatusCodes.Status403Forbidden);
        }
    }
}
