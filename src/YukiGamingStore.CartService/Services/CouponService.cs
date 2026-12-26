using System.Globalization;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.CartService.Data;
using YukiGamingStore.CartService.DTOs;
using YukiGamingStore.CartService.Models;

namespace YukiGamingStore.CartService.Services;

public interface ICouponService
{
    Task<IReadOnlyList<CouponDto>> ListAsync(CancellationToken cancellationToken);
    Task<CouponDto?> GetAsync(long id, CancellationToken cancellationToken);
    Task<CouponSaveResult> CreateAsync(SaveCouponRequest request, CancellationToken cancellationToken);
    Task<CouponSaveResult> UpdateAsync(long id, SaveCouponRequest request, CancellationToken cancellationToken);
    Task<CouponSaveResult> ToggleAsync(long id, CancellationToken cancellationToken);
    Task<CouponCheckResult> CheckAsync(string? code, decimal subtotal, CancellationToken cancellationToken);
    Task<CouponClaimResult> ClaimAsync(ClaimCouponRequest request, CancellationToken cancellationToken);
    Task<CouponReleaseResult> ReleaseAsync(string? orderCode, CancellationToken cancellationToken);
}

// Chủ sở hữu duy nhất của dữ liệu mã giảm giá (Database per Service).
// Đặt hàng dùng mã theo kiểu saga 2 bước:
//   1. OrderService gọi Claim (giữ 1 lượt, ghi luot_dung_ma_giam_gias theo mã đơn) rồi mới tạo đơn trong database của nó.
//   2. Tạo đơn thất bại sau khi đã giữ lượt, hoặc đơn bị hủy  ->  gọi Release (bước bù trừ) để trả lượt.
// Claim/Release khóa theo mã đơn nên gọi lại nhiều lần vẫn chỉ tính 1 lần.
public sealed class CouponService(CartDbContext db) : ICouponService
{
    private const decimal MaxOrderValue = 9_999_999_999m;
    private const decimal MaxDiscountValue = 99_999_999m;
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    public async Task<IReadOnlyList<CouponDto>> ListAsync(CancellationToken cancellationToken) =>
        await db.MaGiamGias.AsNoTracking()
            .Where(item => item.DeletedAt == null)
            .OrderByDescending(item => item.CreatedAt)
            .Select(item => ToDto(item))
            .ToListAsync(cancellationToken);

    public async Task<CouponDto?> GetAsync(long id, CancellationToken cancellationToken)
    {
        var item = await db.MaGiamGias.AsNoTracking()
            .FirstOrDefaultAsync(coupon => coupon.Id == id && coupon.DeletedAt == null, cancellationToken);
        return item is null ? null : ToDto(item);
    }

    public async Task<CouponSaveResult> CreateAsync(SaveCouponRequest request, CancellationToken cancellationToken)
    {
        var error = await ValidateAsync(null, request, cancellationToken);
        if (error is not null)
            return new CouponSaveResult(false, error);

        var now = DateTime.Now;
        var coupon = new MaGiamGia
        {
            MaCode = NormalizeCode(request.MaCode),
            Loai = request.Loai!,
            GiaTri = request.GiaTri,
            GiaTriDonToiThieu = request.GiaTriDonToiThieu,
            SoLanSuDungToiDa = request.SoLanSuDungToiDa,
            NgayBatDau = request.NgayBatDau,
            NgayHetHan = request.NgayHetHan,
            TrangThai = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        db.MaGiamGias.Add(coupon);
        if (!await TrySaveCodeAsync(coupon.MaCode, 0, cancellationToken))
            return new CouponSaveResult(false, $"Mã {coupon.MaCode} đã tồn tại.");
        return new CouponSaveResult(true, $"Đã thêm mã {coupon.MaCode}.", coupon.Id);
    }

    public async Task<CouponSaveResult> UpdateAsync(long id, SaveCouponRequest request, CancellationToken cancellationToken)
    {
        var coupon = await db.MaGiamGias.FirstOrDefaultAsync(item => item.Id == id && item.DeletedAt == null, cancellationToken);
        if (coupon is null)
            return new CouponSaveResult(false, "Không tìm thấy mã giảm giá.");

        var error = await ValidateAsync(id, request, cancellationToken);
        if (error is not null)
            return new CouponSaveResult(false, error, id);

        coupon.MaCode = NormalizeCode(request.MaCode);
        coupon.Loai = request.Loai!;
        coupon.GiaTri = request.GiaTri;
        coupon.GiaTriDonToiThieu = request.GiaTriDonToiThieu;
        coupon.SoLanSuDungToiDa = request.SoLanSuDungToiDa;
        coupon.NgayBatDau = request.NgayBatDau;
        coupon.NgayHetHan = request.NgayHetHan;
        coupon.UpdatedAt = DateTime.Now;
        if (!await TrySaveCodeAsync(coupon.MaCode, id, cancellationToken))
            return new CouponSaveResult(false, $"Mã {coupon.MaCode} đã tồn tại.", id);
        return new CouponSaveResult(true, "Đã cập nhật mã giảm giá.", id);
    }

    // 2 lần lưu cùng một mã chạy song song đều qua được ValidateAsync; chỉ mục duy nhất (db/31) chỉ nhận 1.
    private async Task<bool> TrySaveCodeAsync(string code, long ownId, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            if (await db.MaGiamGias.AnyAsync(item => item.Id != ownId && item.MaCode == code && item.DeletedAt == null, cancellationToken))
                return false;
            throw;
        }
    }

    public async Task<CouponSaveResult> ToggleAsync(long id, CancellationToken cancellationToken)
    {
        var coupon = await db.MaGiamGias.FirstOrDefaultAsync(item => item.Id == id && item.DeletedAt == null, cancellationToken);
        if (coupon is null)
            return new CouponSaveResult(false, "Không tìm thấy mã giảm giá.");
        coupon.TrangThai = !coupon.TrangThai;
        coupon.UpdatedAt = DateTime.Now;
        await db.SaveChangesAsync(cancellationToken);
        return new CouponSaveResult(true, coupon.TrangThai ? "Đã bật mã." : "Đã tắt mã.", id);
    }

    public async Task<CouponCheckResult> CheckAsync(string? rawCode, decimal subtotal, CancellationToken cancellationToken)
    {
        var code = (rawCode ?? "").Trim();
        if (code.Length == 0)
            return new CouponCheckResult(false, "Vui lòng nhập mã.", 0, null, null);

        var coupon = await db.MaGiamGias.AsNoTracking().FirstOrDefaultAsync(
            item => item.MaCode == code && item.TrangThai && item.DeletedAt == null,
            cancellationToken);
        var (ok, discount, message) = Evaluate(coupon, subtotal);
        return ok
            ? new CouponCheckResult(true, $"Áp dụng mã thành công! Giảm {Vnd(discount)}.", discount, coupon!.Id, coupon.MaCode)
            : new CouponCheckResult(false, message, 0, coupon?.Id, coupon?.MaCode);
    }

    public async Task<CouponClaimResult> ClaimAsync(ClaimCouponRequest request, CancellationToken cancellationToken)
    {
        var orderCode = (request.OrderCode ?? "").Trim();
        var code = (request.Code ?? "").Trim();
        if (orderCode.Length == 0 || orderCode.Length > 50)
            return new CouponClaimResult(false, "Mã đơn không hợp lệ.", 0, null);
        if (code.Length == 0)
            return new CouponClaimResult(false, "Vui lòng nhập mã.", 0, null);

        // Tìm theo mã kể cả mã đang tắt: đơn đã giữ lượt trước khi admin tắt mã vẫn nhận lại đúng lượt của nó.
        var byCode = await db.MaGiamGias.AsNoTracking().FirstOrDefaultAsync(
            item => item.MaCode == code && item.DeletedAt == null,
            cancellationToken);
        var coupon = byCode is { TrangThai: true } ? byCode : null;

        // Đơn này đã giữ lượt rồi (gửi lại yêu cầu): trả về đúng lượt đã giữ, không cộng thêm.
        var existing = await db.LuotDungMaGiamGias.AsNoTracking()
            .FirstOrDefaultAsync(item => item.MaDonHang == orderCode, cancellationToken);
        if (existing is { ReleasedAt: null })
        {
            return byCode is not null && existing.MaGiamGiaId == byCode.Id
                ? new CouponClaimResult(true, null, existing.SoTienGiam, existing.MaGiamGiaId)
                : new CouponClaimResult(false, "Đơn này đã dùng một mã giảm giá khác.", 0, existing.MaGiamGiaId);
        }

        var (ok, discount, message) = Evaluate(coupon, request.Subtotal);
        if (!ok)
            return new CouponClaimResult(false, message, 0, coupon?.Id);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var now = DateTime.Now;
        // Cộng lượt bằng 1 câu UPDATE có điều kiện: 2 đơn tranh lượt cuối thì chỉ 1 đơn được cộng,
        // và mã vừa bị admin tắt/xóa sau bước đọc ở trên thì không dùng được nữa.
        var claimed = await db.MaGiamGias
            .Where(item => item.Id == coupon!.Id && item.TrangThai && item.DeletedAt == null
                && (item.SoLanSuDungToiDa == null || item.SoLanDaDung < item.SoLanSuDungToiDa))
            .ExecuteUpdateAsync(setters => setters
                    .SetProperty(item => item.SoLanDaDung, item => item.SoLanDaDung + 1)
                    .SetProperty(item => item.UpdatedAt, now),
                cancellationToken);
        if (claimed == 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            var stillOn = await db.MaGiamGias.AsNoTracking()
                .AnyAsync(item => item.Id == coupon!.Id && item.TrangThai && item.DeletedAt == null, cancellationToken);
            return new CouponClaimResult(false, stillOn ? "Mã đã hết lượt sử dụng." : "Mã giảm giá không hợp lệ.", 0, coupon!.Id);
        }

        if (existing is not null)
        {
            // Đơn từng giữ lượt rồi trả (đặt thất bại), nay đặt lại cùng mã đơn: dùng lại dòng cũ.
            // Điều kiện "đang ở trạng thái đã trả": 2 yêu cầu cùng mã đơn chạy song song thì chỉ 1 yêu cầu được tính lượt.
            var reused = await db.LuotDungMaGiamGias
                .Where(item => item.Id == existing.Id && item.ReleasedAt != null)
                .ExecuteUpdateAsync(setters => setters
                        .SetProperty(item => item.MaGiamGiaId, coupon!.Id)
                        .SetProperty(item => item.SoTienGiam, discount)
                        .SetProperty(item => item.CreatedAt, now)
                        .SetProperty(item => item.ReleasedAt, (DateTime?)null),
                    cancellationToken);
            if (reused == 0)
            {
                await transaction.RollbackAsync(cancellationToken); // bỏ phần cộng lượt của yêu cầu này
                var winner = await db.LuotDungMaGiamGias.AsNoTracking()
                    .FirstOrDefaultAsync(item => item.MaDonHang == orderCode, cancellationToken);
                return winner is { ReleasedAt: null } && winner.MaGiamGiaId == coupon!.Id
                    ? new CouponClaimResult(true, null, winner.SoTienGiam, winner.MaGiamGiaId)
                    : new CouponClaimResult(false, "Đơn này đang được xử lý, vui lòng thử lại.", 0, coupon!.Id);
            }
        }
        else
        {
            db.LuotDungMaGiamGias.Add(new LuotDungMaGiamGia
            {
                MaGiamGiaId = coupon!.Id,
                MaDonHang = orderCode,
                SoTienGiam = discount,
                CreatedAt = now
            });
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException)
            {
                // Hai yêu cầu cùng mã đơn chạy song song: yêu cầu sau vướng chỉ mục duy nhất theo mã đơn.
                // Hủy phần cộng lượt của yêu cầu này và trả về lượt mà yêu cầu kia đã giữ.
                await transaction.RollbackAsync(cancellationToken);
                db.ChangeTracker.Clear();
                var winner = await db.LuotDungMaGiamGias.AsNoTracking()
                    .FirstOrDefaultAsync(item => item.MaDonHang == orderCode, cancellationToken);
                if (winner is null)
                    throw;
                return winner.ReleasedAt is null && winner.MaGiamGiaId == coupon.Id
                    ? new CouponClaimResult(true, null, winner.SoTienGiam, winner.MaGiamGiaId)
                    : new CouponClaimResult(false, "Đơn này đang được xử lý, vui lòng thử lại.", 0, coupon.Id);
            }
        }

        await transaction.CommitAsync(cancellationToken);
        return new CouponClaimResult(true, null, discount, coupon!.Id);
    }

    public async Task<CouponReleaseResult> ReleaseAsync(string? rawOrderCode, CancellationToken cancellationToken)
    {
        var orderCode = (rawOrderCode ?? "").Trim();
        if (orderCode.Length == 0)
            return new CouponReleaseResult(false);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var now = DateTime.Now;
        var usage = await db.LuotDungMaGiamGias.AsNoTracking()
            .FirstOrDefaultAsync(item => item.MaDonHang == orderCode && item.ReleasedAt == null, cancellationToken);
        if (usage is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new CouponReleaseResult(false);
        }

        // Đánh dấu "đã trả" có điều kiện ReleasedAt IS NULL: gọi trả 2 lần song song thì chỉ 1 lần trừ lượt.
        var marked = await db.LuotDungMaGiamGias
            .Where(item => item.Id == usage.Id && item.ReleasedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.ReleasedAt, now), cancellationToken);
        if (marked == 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new CouponReleaseResult(false);
        }

        await db.MaGiamGias
            .Where(item => item.Id == usage.MaGiamGiaId && item.SoLanDaDung > 0)
            .ExecuteUpdateAsync(setters => setters
                    .SetProperty(item => item.SoLanDaDung, item => item.SoLanDaDung - 1)
                    .SetProperty(item => item.UpdatedAt, now),
                cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new CouponReleaseResult(true);
    }

    // Cùng luật với giỏ hàng (CartService.EvaluateCouponAsync): còn hạn, đủ giá trị tối thiểu, còn lượt.
    // Trần giảm giá = tạm tính (không giảm vào phí ship).
    internal static (bool Ok, decimal Discount, string Message) Evaluate(MaGiamGia? coupon, decimal subtotal)
    {
        if (coupon is null)
            return (false, 0, "Mã giảm giá không hợp lệ.");

        var today = DateTime.Today;
        if (coupon.NgayBatDau.HasValue && coupon.NgayBatDau.Value.Date > today)
            return (false, 0, "Mã chưa đến ngày sử dụng.");
        if (coupon.NgayHetHan.HasValue && coupon.NgayHetHan.Value.Date < today)
            return (false, 0, "Mã đã hết hạn.");
        if (subtotal < coupon.GiaTriDonToiThieu)
            return (false, 0, $"Đơn tối thiểu {Vnd(coupon.GiaTriDonToiThieu)} để dùng mã.");
        if (coupon.SoLanSuDungToiDa.HasValue && coupon.SoLanDaDung >= coupon.SoLanSuDungToiDa.Value)
            return (false, 0, "Mã đã hết lượt sử dụng.");

        var discount = coupon.Loai == "phan_tram" ? subtotal * coupon.GiaTri / 100m : coupon.GiaTri;
        return (true, Math.Min(discount, subtotal), "");
    }

    // Cùng luật với trang admin trước khi tách: mã trùng thì khi khách nhập chỉ một trong hai được áp dụng;
    // % > 100 hoặc hạn ngược thì mã vô nghĩa.
    private async Task<string?> ValidateAsync(long? id, SaveCouponRequest request, CancellationToken cancellationToken)
    {
        var code = NormalizeCode(request.MaCode);
        if (string.IsNullOrWhiteSpace(code)) return "Vui lòng nhập mã.";
        if (code.Length > 50) return "Mã giảm giá tối đa 50 ký tự.";
        if (code.Any(char.IsWhiteSpace)) return "Mã giảm giá không được chứa khoảng trắng.";
        if (request.Loai is not ("phan_tram" or "so_tien")) return "Loại mã không hợp lệ.";
        if (request.GiaTri <= 0) return "Giá trị giảm phải lớn hơn 0.";
        if (request.Loai == "phan_tram" && request.GiaTri > 100) return "Giảm theo phần trăm tối đa 100%.";
        if (request.GiaTri > MaxDiscountValue) return $"Giá trị giảm tối đa {Vnd(MaxDiscountValue)}.";
        if (request.GiaTriDonToiThieu > MaxOrderValue) return $"Giá trị đơn tối thiểu không được quá {Vnd(MaxOrderValue)}.";
        if (request.GiaTriDonToiThieu < 0) return "Giá trị đơn tối thiểu không được âm.";
        if (request.SoLanSuDungToiDa is <= 0) return "Giới hạn lượt dùng phải lớn hơn 0 (bỏ trống nếu không giới hạn).";
        if (request.NgayBatDau.HasValue && request.NgayHetHan.HasValue && request.NgayHetHan.Value.Date < request.NgayBatDau.Value.Date)
            return "Ngày hết hạn phải bằng hoặc sau ngày bắt đầu.";
        var otherId = id ?? 0;
        if (await db.MaGiamGias.AnyAsync(item => item.MaCode == code && item.DeletedAt == null && item.Id != otherId, cancellationToken))
            return $"Mã {code} đã tồn tại.";
        return null;
    }

    private static string NormalizeCode(string? code) => (code ?? "").Trim().ToUpperInvariant();

    private static string Vnd(decimal amount) => amount.ToString("#,##0", Vi) + "đ";

    private static CouponDto ToDto(MaGiamGia item) => new(
        item.Id, item.MaCode, item.Loai, item.GiaTri, item.GiaTriDonToiThieu, item.SoLanSuDungToiDa,
        item.SoLanDaDung, item.NgayBatDau, item.NgayHetHan, item.TrangThai, item.CreatedAt, item.UpdatedAt);
}
