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
            return Failure("Sản phẩm không tồn tại hoặc đã ngừng bán.");

        var variant = ResolveVariant(product, request.Color);
        if (!variant.Ok)
            return Failure(variant.Error!);

        var items = CopyItems(request.Items);
        var quantity = Math.Max(request.Quantity, 1);

        // Tồn kho tính theo sản phẩm (đơn hàng trừ kho theo sản phẩm), nên cộng dồn mọi dòng cùng sản phẩm, kể cả khác màu.
        var alreadyInCart = items.Where(item => item.ProductId == product.Id).Sum(item => item.Quantity);
        if (product.Stock <= 0)
            return Failure($"\"{product.Name}\" đã hết hàng.");
        if (alreadyInCart + quantity > product.Stock)
            return Failure(alreadyInCart > 0
                ? $"Chỉ còn {product.Stock} sản phẩm \"{product.Name}\", giỏ hàng đã có {alreadyInCart}."
                : $"Chỉ còn {product.Stock} sản phẩm \"{product.Name}\" trong kho.");

        var index = items.FindIndex(item => item.ProductId == product.Id && item.Color == variant.Color);
        if (index >= 0)
        {
            // Thêm tiếp sản phẩm đã có: cập nhật luôn giá/tên/ảnh hiện tại thay vì giữ giá lúc thêm lần đầu.
            items[index] = WithProduct(items[index], product, variant, items[index].Quantity + quantity);
        }
        else
        {
            items.Add(WithProduct(new CartItemDto
            {
                Id = items.Count == 0 ? 1 : items.Max(item => item.Id) + 1,
                ProductId = product.Id
            }, product, variant, quantity));
        }

        return Success(CreateState(items, request.CouponCode, request.CouponDiscount));
    }

    public async Task<CartOperationResult> UpdateItemAsync(
        int itemId,
        UpdateCartItemRequest request,
        CancellationToken cancellationToken)
    {
        var items = CopyItems(request.Items);
        var index = items.FindIndex(candidate => candidate.Id == itemId);
        if (index < 0)
            return Failure("Không tìm thấy sản phẩm trong giỏ.");

        var product = await catalogClient.GetCartProductAsync(items[index].ProductId, cancellationToken);
        if (product is null)
            return Failure($"\"{items[index].Name}\" đã ngừng bán, vui lòng xóa khỏi giỏ hàng.");

        var variant = ResolveVariant(product, items[index].Color);
        if (!variant.Ok)
            return Failure(variant.Error + " Vui lòng xóa khỏi giỏ hàng.");

        var quantity = Math.Max(request.Quantity, 1);
        var otherLines = items.Where(item => item.ProductId == product.Id && item.Id != itemId).Sum(item => item.Quantity);
        if (otherLines + quantity > product.Stock)
            return Failure(product.Stock <= otherLines
                ? $"\"{product.Name}\" đã hết hàng."
                : $"Chỉ còn {product.Stock} sản phẩm \"{product.Name}\" trong kho.");

        items[index] = WithProduct(items[index], product, variant, quantity);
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
        var code = (request.Code ?? "").Trim();
        var (ok, discount, message) = await EvaluateCouponAsync(code, items.Sum(item => item.LineTotal), cancellationToken);
        if (!ok)
            return Failure(message);

        return Success(
            CreateState(items, code, discount),
            $"Áp dụng mã thành công! Giảm {Vnd(discount)}đ.");
    }

    // Đồng bộ giỏ (lưu ở session WebMvc) với catalog hiện tại: giá/tên/ảnh mới nhất, bỏ sản phẩm đã ngừng bán
    // hoặc hết hàng, giảm số lượng vượt tồn kho, tính lại mã giảm giá theo tạm tính mới.
    // WebMvc gọi mỗi khi mở trang giỏ hàng và trang thanh toán, nên khách luôn thấy đúng số tiền sẽ bị tính.
    public async Task<CartOperationResult> RefreshAsync(
        CartSnapshotRequest request,
        CancellationToken cancellationToken)
    {
        var notices = new List<string>();
        var refreshed = new List<CartItemDto>();
        var products = new Dictionary<long, CatalogProductDto?>();
        var remainingStock = new Dictionary<long, int>();

        foreach (var item in CopyItems(request.Items))
        {
            if (!products.TryGetValue(item.ProductId, out var product))
            {
                product = await catalogClient.GetCartProductAsync(item.ProductId, cancellationToken);
                products[item.ProductId] = product;
                if (product is not null)
                    remainingStock[item.ProductId] = Math.Max(product.Stock, 0);
            }

            if (product is null)
            {
                notices.Add($"\"{item.Name}\" đã ngừng bán nên được bỏ khỏi giỏ hàng.");
                continue;
            }

            var variant = ResolveVariant(product, item.Color);
            if (!variant.Ok)
            {
                notices.Add(variant.Error + " Sản phẩm đã được bỏ khỏi giỏ hàng.");
                continue;
            }

            var available = remainingStock[item.ProductId];
            if (available <= 0)
            {
                notices.Add($"\"{product.Name}\" đã hết hàng nên được bỏ khỏi giỏ hàng.");
                continue;
            }

            var quantity = Math.Min(item.Quantity, available);
            if (quantity < item.Quantity)
                notices.Add($"\"{product.Name}\" chỉ còn {available} sản phẩm, số lượng trong giỏ đã được giảm còn {quantity}.");
            if (variant.Price != item.Price)
                notices.Add($"Giá \"{product.Name}\" đã thay đổi từ {Vnd(item.Price)}đ thành {Vnd(variant.Price)}đ.");

            remainingStock[item.ProductId] = available - quantity;
            refreshed.Add(WithProduct(item, product, variant, quantity));
        }

        var code = string.IsNullOrWhiteSpace(request.CouponCode) ? null : request.CouponCode.Trim();
        var discount = 0m;
        if (code is not null && refreshed.Count > 0)
        {
            var (ok, couponDiscount, message) = await EvaluateCouponAsync(code, refreshed.Sum(item => item.LineTotal), cancellationToken);
            if (ok)
            {
                discount = couponDiscount;
            }
            else
            {
                notices.Add($"Mã giảm giá {code} không còn áp dụng được: {message}");
                code = null;
            }
        }
        else
        {
            code = null;
        }

        return new CartOperationResult(true, null, CreateState(refreshed, code, discount), notices);
    }

    private async Task<(bool Ok, decimal Discount, string Message)> EvaluateCouponAsync(
        string code,
        decimal subtotal,
        CancellationToken cancellationToken)
    {
        var coupon = await db.MaGiamGias.AsNoTracking().FirstOrDefaultAsync(
            item => item.MaCode == code && item.TrangThai && item.DeletedAt == null,
            cancellationToken);

        if (coupon is null)
            return (false, 0, "Mã giảm giá không hợp lệ.");

        var today = DateTime.Today;
        if (coupon.NgayBatDau.HasValue && coupon.NgayBatDau.Value.Date > today)
            return (false, 0, "Mã chưa đến ngày sử dụng.");
        if (coupon.NgayHetHan.HasValue && coupon.NgayHetHan.Value.Date < today)
            return (false, 0, "Mã đã hết hạn.");
        if (subtotal < coupon.GiaTriDonToiThieu)
            return (false, 0, $"Đơn tối thiểu {Vnd(coupon.GiaTriDonToiThieu)}đ để dùng mã.");
        if (coupon.SoLanSuDungToiDa.HasValue && coupon.SoLanDaDung >= coupon.SoLanSuDungToiDa.Value)
            return (false, 0, "Mã đã hết lượt sử dụng.");

        var discount = coupon.Loai == "phan_tram"
            ? subtotal * coupon.GiaTri / 100m
            : coupon.GiaTri;
        return (true, Math.Min(discount, subtotal), "");
    }

    private static CartItemDto WithProduct(CartItemDto item, CatalogProductDto product, VariantChoice variant, int quantity) => new()
    {
        Id = item.Id,
        ProductId = product.Id,
        Name = product.Name,
        Slug = product.Slug,
        Image = product.MainImage,
        Brand = product.BrandName,
        Price = variant.Price,
        Quantity = quantity,
        Color = variant.Color
    };

    private sealed record VariantChoice(bool Ok, string? Color, decimal Price, string? Error);

    // Giá theo màu: giá bán + chênh lệch của màu. Cùng quy tắc với WebMvc (Helpers/VariantPricing.cs)
    // và OrderService, để giỏ hàng và đơn hàng luôn ra cùng một số tiền.
    // - Có gửi màu: phải là màu đang bán, không thì từ chối.
    // - Không gửi màu (nút "Chọn nhanh") mà sản phẩm có từ 2 màu: lấy màu mặc định như trang chi tiết
    //   (màu đầu tiên theo Id; tồn theo màu không dùng vì không được cập nhật khi bán/nhập kho). Sản phẩm 0-1 màu: không gắn màu, giá gốc.
    private static VariantChoice ResolveVariant(CatalogProductDto product, string? color)
    {
        var variants = product.Variants ?? new List<CatalogVariantDto>();
        var name = string.IsNullOrWhiteSpace(color) ? null : color.Trim();
        CatalogVariantDto? variant = null;
        if (name is not null)
        {
            variant = variants.FirstOrDefault(candidate =>
                string.Equals(candidate.Name.Trim(), name, StringComparison.OrdinalIgnoreCase));
            if (variant is null)
                return new VariantChoice(false, null, 0, $"Màu \"{name}\" của \"{product.Name}\" không còn bán.");
        }
        else if (variants.Count > 1)
        {
            variant = variants[0];
        }

        var price = product.Price + (variant?.PriceDiff ?? 0);
        // Chặn giá 0 hoặc âm (dữ liệu nhập sai) thay vì bán miễn phí hoặc trừ vào tổng đơn.
        if (price <= 0)
            return new VariantChoice(false, null, 0, $"\"{product.Name}\" đang có giá không hợp lệ nên tạm ngừng bán.");
        return new VariantChoice(true, variant?.Name, price, null);
    }

    private static CartStateDto CreateState(
        IReadOnlyList<CartItemDto> items,
        string? couponCode,
        decimal couponDiscount)
    {
        var subtotal = items.Sum(item => item.LineTotal);
        var shippingFee = YukiGamingStore.Shared.ShippingRules.Standard(subtotal);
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

    // Định dạng tiền kiểu Việt Nam (1.550.000), không phụ thuộc culture của máy chạy service.
    private static string Vnd(decimal amount) =>
        amount.ToString("#,##0", System.Globalization.CultureInfo.GetCultureInfo("vi-VN"));
}
