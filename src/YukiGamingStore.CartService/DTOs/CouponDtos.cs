namespace YukiGamingStore.CartService.DTOs;

// Mã giảm giá thuộc database riêng của CartService. OrderService và WebMvc chỉ làm việc với mã
// qua các DTO dưới đây (api/cart/coupons/...), không đọc thẳng bảng ma_giam_gias nữa.

public sealed record CouponDto(
    long Id,
    string MaCode,
    string Loai,
    decimal GiaTri,
    decimal GiaTriDonToiThieu,
    int? SoLanSuDungToiDa,
    int SoLanDaDung,
    DateTime? NgayBatDau,
    DateTime? NgayHetHan,
    bool TrangThai,
    DateTime? CreatedAt,
    DateTime? UpdatedAt);

public sealed class SaveCouponRequest
{
    public string? MaCode { get; init; }
    public string? Loai { get; init; }
    public decimal GiaTri { get; init; }
    public decimal GiaTriDonToiThieu { get; init; }
    public int? SoLanSuDungToiDa { get; init; }
    public DateTime? NgayBatDau { get; init; }
    public DateTime? NgayHetHan { get; init; }
}

public sealed record CouponSaveResult(bool Success, string? Message, long? Id = null);

public sealed class CheckCouponRequest
{
    public string? Code { get; init; }
    public decimal Subtotal { get; init; }
}

public sealed record CouponCheckResult(bool Valid, string? Message, decimal Discount, long? CouponId, string? Code);

public sealed class ClaimCouponRequest
{
    public string? Code { get; init; }
    public decimal Subtotal { get; init; }
    public string? OrderCode { get; init; }
}

public sealed record CouponClaimResult(bool Success, string? Message, decimal Discount, long? CouponId);

public sealed class ReleaseCouponRequest
{
    public string? OrderCode { get; init; }
}

public sealed record CouponReleaseResult(bool Released);
