using System.Net;
using System.Net.Http.Json;

namespace YukiGamingStore.Integrations.Users;

public sealed class UserApiClient(HttpClient httpClient) : IUserApiClient
{
    // Thời gian chờ từng lời gọi (HttpClient.Timeout trong Program.cs chỉ là mức trần chung).
    // Quên mật khẩu phải chờ UserService gửi email SMTP (mỗi bước tối đa 15 giây), nếu cắt ở 8 giây thì
    // UserService bị hủy giữa chừng còn WebMvc chuyển sang fallback và báo sai "mã vừa được gửi".
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan EmailTimeout = TimeSpan.FromSeconds(40);

    public Task<UserApiResult> LoginAsync(
        string? email,
        string? password,
        CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, "api/users/login", new { email, password }, cancellationToken);

    public Task<UserApiResult> RegisterAsync(
        string? fullName,
        string? email,
        string? password,
        string? phone,
        bool emailVerified,
        CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, "api/users/register", new { fullName, email, password, phone, emailVerified }, cancellationToken);

    public async Task<UserApiModel?> GetByIdAsync(long userId, CancellationToken cancellationToken)
    {
        using var timeout = WithTimeout(DefaultTimeout, cancellationToken);
        using var response = await httpClient.GetAsync($"api/users/{userId}", timeout.Token);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<UserApiModel>(timeout.Token);
    }

    public Task<UserApiResult> UpdateProfileAsync(
        long userId,
        string? fullName,
        string? email,
        string? phone,
        DateTime? dateOfBirth,
        string? gender,
        string? avatar,
        CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Put, $"api/users/{userId}/profile", new
        {
            fullName,
            email,
            phone,
            dateOfBirth,
            gender,
            avatar
        }, cancellationToken);

    public Task<UserApiResult> ChangePasswordAsync(
        long userId,
        string? currentPassword,
        string? newPassword,
        CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Put, $"api/users/{userId}/password", new
        {
            currentPassword,
            newPassword
        }, cancellationToken);

    public Task<UserApiResult> ForgotPasswordAsync(
        string? email,
        CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, "api/users/forgot-password", new { email }, cancellationToken, EmailTimeout);

    public Task<UserApiResult> ResetPasswordAsync(
        string? email,
        string? otp,
        string? newPassword,
        CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, "api/users/reset-password", new { email, otp, newPassword }, cancellationToken);

    public async Task<UserSessionModel?> GetSessionAsync(long userId, CancellationToken cancellationToken)
    {
        using var timeout = WithTimeout(DefaultTimeout, cancellationToken);
        using var response = await httpClient.GetAsync($"api/users/{userId}/session", timeout.Token);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<UserSessionModel>(timeout.Token);
    }

    public Task<bool> EmailExistsAsync(string email, CancellationToken cancellationToken) =>
        GetJsonAsync<bool>($"api/users/email-exists?email={Uri.EscapeDataString(email)}", cancellationToken);

    public Task<UserApiResult> SocialLoginAsync(string email, string? fullName, string? picture, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, "api/users/social-login", new { email, fullName, picture }, cancellationToken);

    public async Task<IReadOnlyList<UserApiModel>> ListAsync(string? query, int take, CancellationToken cancellationToken) =>
        await GetJsonAsync<List<UserApiModel>>($"api/users?take={take}&q={Uri.EscapeDataString(query ?? "")}", cancellationToken);

    public async Task<IReadOnlyList<UserApiModel>> GetManyAsync(IEnumerable<long> ids, CancellationToken cancellationToken)
    {
        var list = ids.Distinct().ToList();
        if (list.Count == 0)
            return Array.Empty<UserApiModel>();
        using var timeout = WithTimeout(DefaultTimeout, cancellationToken);
        using var response = await httpClient.PostAsJsonAsync("api/users/batch", new { ids = list }, timeout.Token);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<List<UserApiModel>>(timeout.Token) ?? new List<UserApiModel>();
    }

    public Task<int> CountCustomersAsync(DateTime? from, DateTime? to, CancellationToken cancellationToken) =>
        GetJsonAsync<int>($"api/users/customers/count?from={Uri.EscapeDataString(from?.ToString("s") ?? "")}&to={Uri.EscapeDataString(to?.ToString("s") ?? "")}", cancellationToken);

    public Task<UserApiResult> AdminCreateAsync(string? fullName, string? email, string? password, string? phone, string? role, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, "api/users/admin", new { fullName, email, password, phone, role }, cancellationToken);

    public Task<UserApiResult> AdminUpdateAsync(long userId, string? fullName, string? email, string? phone, string? role, string? newPassword, string? avatar, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Put, $"api/users/{userId}/admin", new { fullName, email, phone, role, newPassword, avatar }, cancellationToken);

    public Task<UserApiResult> ToggleActiveAsync(long userId, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, $"api/users/{userId}/toggle", new { }, cancellationToken);

    public Task<UserApiResult> DeleteAsync(long userId, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, $"api/users/{userId}/delete", new { }, cancellationToken);

    private async Task<T> GetJsonAsync<T>(string uri, CancellationToken cancellationToken)
    {
        using var timeout = WithTimeout(DefaultTimeout, cancellationToken);
        using var response = await httpClient.GetAsync(uri, timeout.Token);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>(timeout.Token))!;
    }

    private async Task<UserApiResult> SendAsync<TRequest>(
        HttpMethod method,
        string uri,
        TRequest request,
        CancellationToken cancellationToken,
        TimeSpan? timeout = null)
    {
        using var message = new HttpRequestMessage(method, uri)
        {
            Content = JsonContent.Create(request)
        };
        using var timeoutSource = WithTimeout(timeout ?? DefaultTimeout, cancellationToken);
        using var response = await httpClient.SendAsync(message, timeoutSource.Token);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<UserApiResult>(timeoutSource.Token)
            ?? throw new HttpRequestException($"UserService returned an empty response for '{uri}'.");
    }

    // Hết giờ thì ném TaskCanceledException nhưng token của request gốc không bị hủy,
    // nên controller vẫn nhận ra "service không phản hồi" như khi HttpClient.Timeout hết hạn.
    private static CancellationTokenSource WithTimeout(TimeSpan timeout, CancellationToken cancellationToken)
    {
        var source = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        source.CancelAfter(timeout);
        return source;
    }
}
