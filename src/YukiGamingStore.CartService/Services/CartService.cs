using Microsoft.EntityFrameworkCore;
using YukiGamingStore.CartService.Data;
using YukiGamingStore.CartService.DTOs;
using YukiGamingStore.CartService.Integrations;

namespace YukiGamingStore.CartService.Services;

public sealed class CartService(ICatalogClient catalogClient, CartDbContext db) : ICartService
{
    public async Task<CartOperationResult> AddItemAsync(
        AddCartItemRequest request,
        CancellationToken cancellationToken)
    {
        var product = await catalogClient.GetCartProductAsync(request.ProductId, cancellationToken);
        if (product is null)
            return Failure("Sản phẩm không tồn tại.");

        var items = CopyItems(request.Items);
        var quantity = Math.Max(request.Quantity, 1);
        var existing = items.FirstOrDefault(item =>
            item.ProductId == product.Id && item.Color == request.Color);

        if (existing is not null)
        {
            existing.Quantity += quantity;
        }
        else
        {
            items.Add(new CartItemDto
            {
                Id = items.Count == 0 ? 1 : items.Max(item => item.Id) + 1,
                ProductId = product.Id,
                Name = product.Name,
                Slug = product.Slug,
                Image = product.MainImage,
                Brand = product.BrandName,
                Price = product.Price,
                Quantity = quantity,
                Color = request.Color
            });
        }

        return Success(CreateState(items, request.CouponCode, request.CouponDiscount));
    }

    public CartOperationResult UpdateItem(int itemId, UpdateCartItemRequest request)
    {
        var items = CopyItems(request.Items);
        var item = items.FirstOrDefault(candidate => candidate.Id == itemId);
        if (item is null)
            return Failure("Không tìm thấy sản phẩm trong giỏ.");

        item.Quantity = Math.Max(request.Quantity, 1);
        return Success(CreateState(items, request.CouponCode, request.CouponDiscount));
    }

    public CartOperationResult RemoveItem(int itemId, CartSnapshotRequest request)
    {
        var items = CopyItems(request.Items);
        items.RemoveAll(item => item.Id == itemId);
        return Success(CreateState(items, request.CouponCode, request.CouponDiscount));
    }

    public CartOperationResult Calculate(CartSnapshotRequest request) =>
        Success(CreateState(CopyItems(request.Items), request.CouponCode, request.CouponDiscount));

    public async Task<CartOperationResult> ApplyCouponAsync(
        ApplyCouponRequest request,
        CancellationToken cancellationToken)
    {
        var items = CopyItems(request.Items);
        var subtotal = items.Sum(item => item.LineTotal);
        var code = (request.Code ?? "").Trim();
        var coupon = await db.MaGiamGias.AsNoTracking().FirstOrDefaultAsync(
            item => item.MaCode == code && item.TrangThai && item.DeletedAt == null,
            cancellationToken);

        if (coupon is null)
            return Failure("Mã giảm giá không hợp lệ.");

        var today = DateTime.Today;
        if (coupon.NgayBatDau.HasValue && coupon.NgayBatDau.Value.Date > today)
            return Failure("Mã chưa đến ngày sử dụng.");
        if (coupon.NgayHetHan.HasValue && coupon.NgayHetHan.Value.Date < today)
            return Failure("Mã đã hết hạn.");
        if (subtotal < coupon.GiaTriDonToiThieu)
            return Failure($"Đơn tối thiểu {coupon.GiaTriDonToiThieu:#,##0}đ để dùng mã.");
        if (coupon.SoLanSuDungToiDa.HasValue && coupon.SoLanDaDung >= coupon.SoLanSuDungToiDa.Value)
            return Failure("Mã đã hết lượt sử dụng.");

        var discount = coupon.Loai == "phan_tram"
            ? subtotal * coupon.GiaTri / 100m
            : coupon.GiaTri;
        discount = Math.Min(discount, subtotal);

        return Success(
            CreateState(items, code, discount),
            $"Áp dụng mã thành công! Giảm {discount:#,##0}đ.");
    }

    private static CartStateDto CreateState(
        IReadOnlyList<CartItemDto> items,
        string? couponCode,
        decimal couponDiscount)
    {
        var subtotal = items.Sum(item => item.LineTotal);
        var shippingFee = subtotal == 0 || subtotal >= 500000 ? 0 : 30000;
        var discount = Math.Min(Math.Max(couponDiscount, 0), subtotal);
        var total = subtotal + shippingFee - discount;

        return new CartStateDto(
            items,
            new CartTotalsDto(subtotal, shippingFee, discount, total),
            items.Sum(item => item.Quantity),
            string.IsNullOrWhiteSpace(couponCode) ? null : couponCode,
            discount);
    }

    private static List<CartItemDto> CopyItems(IEnumerable<CartItemDto> items) =>
        items.Select(item => new CartItemDto
        {
            Id = item.Id,
            ProductId = item.ProductId,
            Name = item.Name,
            Slug = item.Slug,
            Image = item.Image,
            Brand = item.Brand,
            Price = item.Price,
            Quantity = item.Quantity,
            Color = item.Color
        }).ToList();

    private static CartOperationResult Success(CartStateDto data, string? message = null) =>
        new(true, message, data);

    private static CartOperationResult Failure(string message) =>
        new(false, message, null);
}
