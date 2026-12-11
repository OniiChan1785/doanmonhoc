using YukiGamingStore.Models;

namespace YukiGamingStore.Helpers;

// Đơn hàng trừ kho lúc tạo; mọi thao tác đưa đơn ra/vào trạng thái "không còn giữ hàng"
// phải hoàn/trừ lại đúng số lượng, nếu không tồn kho sẽ lệch dần theo thời gian.
public static class OrderStock
{
    public static readonly string[] Statuses =
        { "cho_xac_nhan", "dang_chuan_bi", "dang_giao", "da_giao", "da_huy", "da_hoan_tien" };

    // Hãng vận chuyển chọn được khi nhập mã vận đơn (mã do hãng cấp, admin/nhân viên nhập tay).
    public static readonly string[] Carriers =
        { "Giao Hàng Nhanh (GHN)", "Giao Hàng Tiết Kiệm (GHTK)", "Viettel Post", "J&T Express", "VNPost", "Ninja Van", "Shop tự giao" };

    public static bool HoldsStock(string? status) => status is not ("da_huy" or "da_hoan_tien");

    // Trạng thái admin được chuyển tới từ trạng thái hiện tại: luồng giao hàng chỉ đi tới (được bỏ qua bước),
    // hủy được khi chưa giao, đã giao chỉ còn hoàn tiền; "da_huy"/"da_hoan_tien" là trạng thái cuối.
    // Chặn lùi để không phải đảo ngược thanh toán đã thu, lượt mã giảm giá và kho đã hoàn.
    public static IReadOnlyList<string> NextStatuses(string? current) => current switch
    {
        "cho_xac_nhan" => new[] { "dang_chuan_bi", "dang_giao", "da_giao", "da_huy" },
        "dang_chuan_bi" => new[] { "dang_giao", "da_giao", "da_huy" },
        "dang_giao" => new[] { "da_giao", "da_huy" },
        "da_giao" => new[] { "da_hoan_tien" },
        _ => Array.Empty<string>(),
    };

    public static bool CanChange(string? from, string to) => NextStatuses(from).Contains(to);

    // Đơn thanh toán online (QR/MoMo mô phỏng) mà khách chưa trả tiền thì chưa được giao: trước đây admin chuyển
    // "Đã giao" là thanh toán bị ghi "đã thu" như COD dù khách chưa trả gì (MarkPaymentPaidAsync).
    public static bool AwaitingOnlinePayment(DonHang order) =>
        order.PhuongThucThanhToan != "cod" && order.TrangThaiThanhToan != "da_thanh_toan";

    public static bool IsShippingStatus(string status) => status is "dang_giao" or "da_giao";

    // Các bước admin chọn được cho đơn này (luồng trạng thái + điều kiện thanh toán online).
    public static IReadOnlyList<string> NextStatuses(DonHang order) =>
        NextStatuses(order.TrangThaiDonHang)
            .Where(s => !(AwaitingOnlinePayment(order) && IsShippingStatus(s)))
            .ToList();

    // Hoàn kho khi đơn rời trạng thái giữ hàng: gọi API CatalogService sau khi commit (StockApiClientExtensions.ReleaseQuietlyAsync).
}
