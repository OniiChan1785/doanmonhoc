using System.Net;
using System.Net.Http.Json;
using YukiGamingStore.Models;

namespace YukiGamingStore.Integrations.Coupons;

public sealed class CouponApiClient(HttpClient httpClient) : ICouponApiClient
{
    private const string Base = "api/cart/coupons";

    public async Task<List<MaGiamGia>> ListAsync(CancellationToken cancellationToken = default) =>
        await httpClient.GetFromJsonAsync<List<MaGiamGia>>(Base, cancellationToken) ?? new List<MaGiamGia>();

    public async Task<MaGiamGia?> GetAsync(long id, CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync($"{Base}/{id}", cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<MaGiamGia>(cancellationToken);
    }

    public Task<CouponSaveApiResult> CreateAsync(CouponSaveApiRequest request, CancellationToken cancellationToken = default) =>
        SendAsync<CouponSaveApiResult>(HttpMethod.Post, Base, request, cancellationToken);

    public Task<CouponSaveApiResult> UpdateAsync(long id, CouponSaveApiRequest request, CancellationToken cancellationToken = default) =>
        SendAsync<CouponSaveApiResult>(HttpMethod.Put, $"{Base}/{id}", request, cancellationToken);

    public Task<CouponSaveApiResult> ToggleAsync(long id, CancellationToken cancellationToken = default) =>
        SendAsync<CouponSaveApiResult>(HttpMethod.Post, $"{Base}/{id}/toggle", new { }, cancellationToken);

    public Task<CouponCheckApiResult> CheckAsync(string code, decimal subtotal, CancellationToken cancellationToken = default) =>
        SendAsync<CouponCheckApiResult>(HttpMethod.Post, $"{Base}/check", new { code, subtotal }, cancellationToken);

    public Task<CouponClaimApiResult> ClaimAsync(string code, decimal subtotal, string orderCode, CancellationToken cancellationToken = default) =>
        SendAsync<CouponClaimApiResult>(HttpMethod.Post, $"{Base}/claim", new { code, subtotal, orderCode }, cancellationToken);

    public async Task<bool> ReleaseAsync(string orderCode, CancellationToken cancellationToken = default) =>
        (await SendAsync<ReleaseResult>(HttpMethod.Post, $"{Base}/release", new { orderCode }, cancellationToken)).Released;

    private async Task<T> SendAsync<T>(HttpMethod method, string uri, object body, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(method, uri) { Content = JsonContent.Create(body) };
        using var response = await httpClient.SendAsync(message, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>(cancellationToken)
            ?? throw new HttpRequestException($"CartService returned an empty response for '{uri}'.");
    }

    private sealed class ReleaseResult
    {
        public bool Released { get; init; }
    }
}

public static class CouponApiClientExtensions
{
    // Trả lượt mã (bước bù trừ của saga) mà không làm hỏng thao tác đang làm: CartService không phản hồi
    // thì ghi log để xử lý tay. Muốn tự thử lại cần hàng đợi/outbox — ngoài phạm vi bản thử.
    public static async Task ReleaseQuietlyAsync(this ICouponApiClient coupons, string orderCode, ILogger logger)
    {
        try
        {
            await coupons.ReleaseAsync(orderCode, CancellationToken.None);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            logger.LogError(exception, "Could not release coupon usage of order {OrderCode} at CartService; release it manually.", orderCode);
        }
    }

    public static bool IsUnavailable(Exception exception) => exception is HttpRequestException or TaskCanceledException;
}
