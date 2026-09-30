using System.Net;
using System.Net.Http.Json;

namespace YukiGamingStore.Integrations.Users;

public sealed class UserApiClient(HttpClient httpClient) : IUserApiClient
{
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
        CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, "api/users/register", new { fullName, email, password, phone }, cancellationToken);

    public async Task<UserApiModel?> GetByIdAsync(long userId, CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync($"api/users/{userId}", cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<UserApiModel>(cancellationToken);
    }

    public Task<UserApiResult> UpdateProfileAsync(
        long userId,
        string? fullName,
        string? email,
        string? phone,
        DateTime? dateOfBirth,
        string? gender,
        CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Put, $"api/users/{userId}/profile", new
        {
            fullName,
            email,
            phone,
            dateOfBirth,
            gender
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
        SendAsync(HttpMethod.Post, "api/users/forgot-password", new { email }, cancellationToken);

    public Task<UserApiResult> ResetPasswordAsync(
        string? email,
        string? otp,
        string? newPassword,
        CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, "api/users/reset-password", new { email, otp, newPassword }, cancellationToken);

    private async Task<UserApiResult> SendAsync<TRequest>(
        HttpMethod method,
        string uri,
        TRequest request,
        CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(method, uri)
        {
            Content = JsonContent.Create(request)
        };
        using var response = await httpClient.SendAsync(message, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<UserApiResult>(cancellationToken)
            ?? throw new HttpRequestException($"UserService returned an empty response for '{uri}'.");
    }
}
