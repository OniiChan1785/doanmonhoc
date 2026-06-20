using System.Text.Json.Serialization;

namespace YukiGamingStore.Models;

// Một dòng trong giỏ hàng (lưu ở Session)
public class CartItem
{
    public int Id { get; set; }            // id dòng (tự tăng trong giỏ)
    public long SanPhamId { get; set; }
    public string Ten { get; set; } = "";
    public string Slug { get; set; } = "";
    public string? Anh { get; set; }
    public string? ThuongHieu { get; set; }
    public decimal Gia { get; set; }
    public int SoLuong { get; set; }
    public string? MauSac { get; set; }

    public decimal ThanhTien => Gia * SoLuong;
}

// DTO nhận JSON body từ JS
public class AddCartRequest
{
    [JsonPropertyName("san_pham_id")] public long SanPhamId { get; set; }
    [JsonPropertyName("so_luong")] public int SoLuong { get; set; } = 1;
    [JsonPropertyName("mau_sac")] public string? MauSac { get; set; }
}

public class UpdateCartRequest
{
    [JsonPropertyName("so_luong")] public int SoLuong { get; set; }
}

public class CouponRequest
{
    [JsonPropertyName("ma_code")] public string? MaCode { get; set; }
}
