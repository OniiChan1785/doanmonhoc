using YukiGamingStore.Models;

namespace YukiGamingStore.Integrations.Orders;

public static class OrderApiMapper
{
    public static DonHang ToModel(this OrderApiModel order) => new()
    {
        Id = order.Id,
        MaDonHang = order.OrderCode,
        TaiKhoanId = order.UserId,
        TenNguoiNhan = order.RecipientName,
        SdtNguoiNhan = order.RecipientPhone,
        EmailNguoiNhan = order.RecipientEmail,
        DiaChiGiaoHang = order.DeliveryAddress,
        TinhThanh = order.Province,
        QuanHuyen = order.District,
        PhuongXa = order.Ward,
        TamTinh = order.Subtotal,
        PhiShip = order.ShippingFee,
        GiamGia = order.Discount,
        TongTien = order.Total,
        PhuongThucThanhToan = order.PaymentMethod,
        TrangThaiThanhToan = order.PaymentStatus,
        TrangThaiDonHang = order.OrderStatus,
        DonViVanChuyen = order.Carrier,
        MaVanDon = order.TrackingCode,
        GhiChu = order.Note,
        CreatedAt = order.CreatedAt,
        UpdatedAt = order.UpdatedAt,
        ChiTiets = order.Items.Select(item => new ChiTietDonHang
        {
            Id = item.Id,
            DonHangId = order.Id,
            SanPhamId = item.ProductId,
            TenSanPham = item.ProductName,
            AnhSanPham = item.ProductImage,
            MauSac = item.Color,
            SoLuong = item.Quantity,
            DonGia = item.UnitPrice,
            ThanhTien = item.LineTotal
        }).ToList()
    };
}
