using YukiGamingStore.Models;

namespace YukiGamingStore.Integrations.Cart;

public static class CartApiMapper
{
    public static List<CartItem> ToModels(this CartStateApiModel state) =>
        state.Items.Select(item => new CartItem
        {
            Id = item.Id,
            SanPhamId = item.ProductId,
            Ten = item.Name,
            Slug = item.Slug,
            Anh = item.Image,
            ThuongHieu = item.Brand,
            Gia = item.Price,
            SoLuong = item.Quantity,
            MauSac = item.Color
        }).ToList();
}
