using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace YukiGamingStore.Models;

[Table("chi_tiet_don_hangs")]
public class ChiTietDonHang
{
    public long Id { get; set; }
    public long DonHangId { get; set; }
    public long SanPhamId { get; set; }
    public string TenSanPham { get; set; } = "";
    public string? AnhSanPham { get; set; }
    public string? MauSac { get; set; }
    public int SoLuong { get; set; }
    public decimal DonGia { get; set; }
    public decimal ThanhTien { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public DonHang? DonHang { get; set; }
}
