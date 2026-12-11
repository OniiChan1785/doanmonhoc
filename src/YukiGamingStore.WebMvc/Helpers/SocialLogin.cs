using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Authentication.OAuth;
using YukiGamingStore.Integrations.Users;

namespace YukiGamingStore.Helpers;

// Đăng nhập/đăng ký bằng Google/Facebook: tìm tài khoản theo email (chưa có thì tạo mới),
// rồi phát hành cookie với đúng bộ claim nội bộ như đăng nhập bằng mật khẩu.
public static class SocialLogin
{
    // Claim tạm do Program.cs map từ dữ liệu Google/Facebook trả về (không nằm trong cookie cuối cùng).
    public const string PictureClaim = "urn:yuki:picture";
    public const string EmailVerifiedClaim = "urn:yuki:email_verified";

    private sealed class SocialLoginException(string code) : Exception(code)
    {
        public string Code { get; } = code;
    }

    public static async Task LinkAccountAsync(OAuthCreatingTicketContext context)
    {
        var principal = context.Principal ?? throw new SocialLoginException("failed");
        var email = principal.FindFirstValue(ClaimTypes.Email)?.Trim();
        if (string.IsNullOrWhiteSpace(email))
            throw new SocialLoginException("no_email");

        // Gắn tài khoản theo email nên email phải chắc chắn thuộc về người đang đăng nhập.
        // Google trả cờ email_verified: chưa xác minh thì từ chối. Facebook không có cờ riêng; Graph API
        // chỉ trả trường email khi tài khoản có email hợp lệ, nên chấp nhận email Facebook trả về.
        if (context.Scheme.Name == GoogleDefaults.AuthenticationScheme
            && !string.Equals(principal.FindFirstValue(EmailVerifiedClaim), "true", StringComparison.OrdinalIgnoreCase))
            throw new SocialLoginException("unverified_email");

        var picture = SafePictureUrl(principal.FindFirstValue(PictureClaim));
        var cancellationToken = context.HttpContext.RequestAborted;
        // Database per Service: tìm/tạo tài khoản theo email ở UserService (database riêng), không đọc bảng tài khoản.
        // Tài khoản quản trị/nhân viên chỉ đăng nhập bằng mật khẩu (có khóa khi sai nhiều lần): UserService trả "admin_password".
        var users = context.HttpContext.RequestServices.GetRequiredService<IUserApiClient>();
        UserApiResult result;
        try
        {
            result = await users.SocialLoginAsync(email, principal.FindFirstValue(ClaimTypes.Name), picture, cancellationToken);
        }
        catch (Exception exception) when (UserApi.IsUnavailable(exception, cancellationToken))
        {
            throw new SocialLoginException("unavailable");
        }
        if (!result.Success || result.User is null)
            throw new SocialLoginException(result.Field is "locked" or "admin_password" or "no_email" ? result.Field : "failed");

        var session = await users.GetSessionAsync(result.User.Id, cancellationToken)
            ?? throw new SocialLoginException("failed");
        // Thay hẳn principal của Google/Facebook chứ không thêm claim vào: NameIdentifier của họ là
        // id bên ngoài (Google dài 21 chữ số), sẽ bị đọc nhầm thành id tài khoản ở giỏ hàng/đơn hàng.
        context.Principal = AccountClaims.CreatePrincipal(session);
        context.Properties.IsPersistent = true;
        AccountSession.Forget(context.HttpContext.RequestServices, session.Id);
    }

    // Chỉ lưu URL ảnh https tuyệt đối (CSP của trang cho phép img-src https:), bỏ qua giá trị lạ.
    private static string? SafePictureUrl(string? url) =>
        !string.IsNullOrWhiteSpace(url) && url.Length <= 2000
        && Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
            ? uri.ToString()
            : null;

    // Khách bấm "Hủy" ở màn hình Google/Facebook, thiếu email, tài khoản bị khóa...: quay về trang
    // đăng nhập kèm mã lỗi thay vì văng trang lỗi. Chỉ truyền mã cố định, không truyền câu chữ
    // qua URL để kẻ xấu không gửi link hiển thị thông báo giả trên trang đăng nhập.
    // Giữ lại trang khách định tới (ReturnUrl) để đăng nhập lại vẫn quay về đúng chỗ.
    public static Task RedirectOnFailure(RemoteFailureContext context, string provider)
    {
        var code = context.Failure is SocialLoginException ex ? ex.Code : "failed";
        context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>()
            .CreateLogger(typeof(SocialLogin))
            .LogWarning(context.Failure, "{Provider} login failed ({Code}).", provider, code);
        var url = $"/dang-nhap?social_error={code}&provider={provider}";
        var returnUrl = context.Properties?.RedirectUri;
        if (IsLocalPath(returnUrl) && returnUrl != "/")
            url += "&ReturnUrl=" + Uri.EscapeDataString(returnUrl!);
        context.Response.Redirect(url);
        context.HandleResponse();
        return Task.CompletedTask;
    }

    // Đường dẫn nội bộ ("/..."), không phải "//host" hay "/\host" mà trình duyệt hiểu là trang ngoài.
    public static bool IsLocalPath(string? url) =>
        !string.IsNullOrEmpty(url) && url[0] == '/'
        && (url.Length == 1 || (url[1] != '/' && url[1] != '\\'));

    public static string? ErrorMessage(string? code, string? provider)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        var name = provider == "facebook" ? "Facebook" : "Google";
        return code switch
        {
            "not_configured" => $"Đăng nhập bằng {name} chưa được cấu hình.",
            "no_email" => $"Tài khoản {name} không cung cấp email. Vui lòng cho phép chia sẻ email hoặc đăng ký bằng email.",
            "unverified_email" => $"Email của tài khoản {name} chưa được xác minh. Vui lòng xác minh email hoặc đăng ký bằng email.",
            "admin_password" => "Tài khoản quản trị chỉ đăng nhập được bằng email và mật khẩu.",
            "locked" => "Tài khoản đã bị khóa. Vui lòng liên hệ hỗ trợ.",
            "unavailable" => UserApi.UnavailableMessage,
            _ => $"Đăng nhập bằng {name} không thành công hoặc đã bị hủy. Vui lòng thử lại.",
        };
    }
}
