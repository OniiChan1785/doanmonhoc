using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using YukiGamingStore.Models;

namespace YukiGamingStore.Integrations.Admin;

// Trang admin đọc/ghi đơn hàng qua API quản trị của OrderService (api/orders/admin/...), không chạm database của nó.
public sealed class AdminOrderApiClient(HttpClient httpClient)
{
    private const string Base = "api/orders/admin";

    public Task<List<DonHang>> ListAsync(string? status = null, string? query = null, long? userId = null, int? take = null, CancellationToken cancellationToken = default)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(status)) parts.Add("status=" + Uri.EscapeDataString(status));
        if (!string.IsNullOrWhiteSpace(query)) parts.Add("q=" + Uri.EscapeDataString(query.Trim()));
        if (userId is { } u) parts.Add("userId=" + u);
        if (take is { } t) parts.Add("take=" + t);
        return GetAsync<List<DonHang>>(Base + (parts.Count > 0 ? "?" + string.Join("&", parts) : ""), cancellationToken);
    }

    public Task<DonHang?> GetAsync(long id, CancellationToken cancellationToken = default) =>
        GetOptionalAsync<DonHang>($"{Base}/{id}", cancellationToken);

    public Task<DonHang?> GetByCodeAsync(string code, CancellationToken cancellationToken = default) =>
        GetOptionalAsync<DonHang>($"{Base}/by-code/{Uri.EscapeDataString(code)}", cancellationToken);

    public Task<List<DonHang>> ByIdsAsync(IEnumerable<long> ids, CancellationToken cancellationToken = default) =>
        SendAsync<List<DonHang>>($"{Base}/by-ids", new { ids = ids.Distinct().ToList() }, cancellationToken);

    public Task<AdminDashboardApi> DashboardAsync(DateTime from, DateTime to, DateTime previousFrom, CancellationToken cancellationToken = default) =>
        GetAsync<AdminDashboardApi>($"{Base}/dashboard?from={Format(from)}&to={Format(to)}&previousFrom={Format(previousFrom)}", cancellationToken);

    public Task<List<DonHang>> DeliveredInYearAsync(int year, CancellationToken cancellationToken = default) =>
        GetAsync<List<DonHang>>($"{Base}/revenue?year={year}", cancellationToken);

    public Task<AdminStatusApiResult> ChangeStatusAsync(long id, string expected, string status, CancellationToken cancellationToken = default) =>
        SendAsync<AdminStatusApiResult>($"{Base}/{id}/status", new { expected, status }, cancellationToken);

    public Task<AdminRefundApiResult> ApproveRefundAsync(long id, CancellationToken cancellationToken = default) =>
        SendAsync<AdminRefundApiResult>($"{Base}/{id}/refund-approved", new { }, cancellationToken);

    public Task<AdminShippingApiResult> UpdateShippingAsync(long id, string carrier, string? trackingCode, CancellationToken cancellationToken = default) =>
        SendAsync<AdminShippingApiResult>($"{Base}/{id}/shipping", new { carrier, trackingCode }, cancellationToken);

    // Nhờ OrderService báo kho, mã giảm giá, thanh toán ngay sau khi đổi trạng thái. Không phản hồi thì chỉ ghi log:
    // đơn còn cờ cho_hoan_tat_huy nên tác vụ nền của OrderService tự làm nốt.
    public async Task FinishQuietlyAsync(long id, ILogger logger)
    {
        try
        {
            using var response = await httpClient.PostAsJsonAsync($"{Base}/{id}/finish", new { });
            response.EnsureSuccessStatusCode();
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(exception, "OrderService did not finish order {OrderId} right away; its background job will.", id);
        }
    }

    private static string Format(DateTime value) => Uri.EscapeDataString(value.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture));

    private async Task<T> GetAsync<T>(string uri, CancellationToken cancellationToken) =>
        await httpClient.GetFromJsonAsync<T>(uri, cancellationToken)
        ?? throw new HttpRequestException($"OrderService returned an empty response for '{uri}'.");

    private async Task<T?> GetOptionalAsync<T>(string uri, CancellationToken cancellationToken) where T : class
    {
        using var response = await httpClient.GetAsync(uri, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>(cancellationToken);
    }

    private async Task<T> SendAsync<T>(string uri, object body, CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(uri, body, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>(cancellationToken)
            ?? throw new HttpRequestException($"OrderService returned an empty response for '{uri}'.");
    }
}

public sealed record OrderSnapshotApi(DateTime CreatedAt, string Status, decimal Total);
public sealed record TopProductApi(long Id, string? Name, string? Image, int Quantity, decimal Revenue);
public sealed record AdminDashboardApi(List<OrderSnapshotApi> Snapshots, Dictionary<string, int> StatusCounts,
    List<TopProductApi> TopProducts, List<DonHang> Recent, decimal TotalRevenue);
public sealed record AdminStatusApiResult(bool Success, string? Message, DonHang? Order, bool PaymentRefunded);
public sealed record AdminRefundApiResult(bool Success, string? Message, string? PreviousStatus, DonHang? Order, bool PaymentRefunded);
public sealed record AdminShippingApiResult(bool Success, string? Message, bool Changed, DonHang? Order);

public static class AdminApi
{
    public static bool IsUnavailable(Exception exception) =>
        exception is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException;
}
