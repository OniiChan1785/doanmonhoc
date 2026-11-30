namespace YukiGamingStore.Shared;

// Quy tắc phí vận chuyển, dùng chung cho WebMvc, CartService và OrderService
// (file được liên kết (Link) vào từng project giống InternalApiKey.cs).
// Trước đây mỗi nơi tự viết lại con số, và OrderService tin luôn phí ship do bên gọi gửi sang;
// nay mọi nơi tính theo cùng một hàm, OrderService tự quyết định phí ship.
public static class ShippingRules
{
    // Giao thường: 30.000đ, miễn phí khi tạm tính (trước giảm giá) từ 500.000đ.
    public const long FreeShippingThreshold = 500000;
    public const long StandardFee = 30000;

    // Giao nhanh: luôn 40.000đ, không miễn phí.
    public const long ExpressFee = 40000;

    public static long Standard(decimal subtotal) =>
        subtotal == 0 || subtotal >= FreeShippingThreshold ? 0 : StandardFee;

    // Bên gọi chỉ chọn được hình thức giao: gửi đúng phí giao nhanh thì là giao nhanh,
    // mọi giá trị khác (kể cả số âm, số tự sửa) đều tính lại theo giao thường.
    public static long Resolve(decimal requestedFee, decimal subtotal) =>
        requestedFee == ExpressFee ? ExpressFee : Standard(subtotal);
}
