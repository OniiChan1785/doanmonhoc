using YukiGamingStore.Models;

namespace YukiGamingStore.Integrations.Coupons;

// Mã giảm giá thuộc database riêng của CartService (Database per Service). WebMvc không còn đọc/ghi
// bảng ma_giam_gias; mọi thao tác với mã (kiểm tra, giữ/trả lượt, admin quản lý) đi qua ApiGateway -> CartService.
public interface ICouponApiClient
{
    Task<List<MaGiamGia>> ListAsync(CancellationToken cancellationToken = default);
    Task<MaGiamGia?> GetAsync(long id, CancellationToken cancellationToken = default);
    Task<CouponSaveApiResult> CreateAsync(CouponSaveApiRequest request, CancellationToken cancellationToken = default);
    Task<CouponSaveApiResult> UpdateAsync(long id, CouponSaveApiRequest request, CancellationToken cancellationToken = default);
    Task<CouponSaveApiResult> ToggleAsync(long id, CancellationToken cancellationToken = default);
    Task<CouponCheckApiResult> CheckAsync(string code, decimal subtotal, CancellationToken cancellationToken = default);
    Task<CouponClaimApiResult> ClaimAsync(string code, decimal subtotal, string orderCode, CancellationToken cancellationToken = default);
    Task<bool> ReleaseAsync(string orderCode, CancellationToken cancellationToken = default);
}

public sealed class CouponSaveApiRequest
{
    public string? MaCode { get; init; }
    public string? Loai { get; init; }
    public decimal GiaTri { get; init; }
    public decimal GiaTriDonToiThieu { get; init; }
    public int? SoLanSuDungToiDa { get; init; }
    public DateTime? NgayBatDau { get; init; }
    public DateTime? NgayHetHan { get; init; }
}

public sealed class CouponSaveApiResult
{
    public bool Success { get; init; }
    public string? Message { get; init; }
    public long? Id { get; init; }
}

public sealed class CouponCheckApiResult
{
    public bool Valid { get; init; }
    public string? Message { get; init; }
    public decimal Discount { get; init; }
    public long? CouponId { get; init; }
    public string? Code { get; init; }
}

public sealed class CouponClaimApiResult
{
    public bool Success { get; init; }
    public string? Message { get; init; }
    public decimal Discount { get; init; }
    public long? CouponId { get; init; }
}
