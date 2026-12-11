using System.Net.Http.Json;

namespace YukiGamingStore.OrderService.Integrations;

public sealed class CouponClient(HttpClient httpClient) : ICouponClient
{
    public async Task<CouponClaimResult> ClaimAsync(string code, decimal subtotal, string orderCode, CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync("api/cart/coupons/claim", new
        {
            code,
            subtotal,
            orderCode
        }, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<CouponClaimResult>(cancellationToken)
            ?? throw new HttpRequestException("CartService returned an empty response for coupon claim.");
    }

    public async Task<bool> ReleaseAsync(string orderCode, CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync("api/cart/coupons/release", new { orderCode }, cancellationToken);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<ReleaseResult>(cancellationToken);
        return result?.Released ?? false;
    }

    private sealed class ReleaseResult
    {
        public bool Released { get; init; }
    }
}
