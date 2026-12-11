using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace YukiGamingStore.Models;

// Mã giảm giá thuộc database riêng của CartService (Database per Service): lớp này KHÔNG còn nằm trong
// YukiDbContext, chỉ dùng để hiển thị dữ liệu nhận từ API api/cart/coupons ở trang admin.
public class MaGiamGia
{
    public long Id { get; set; }
    public string MaCode { get; set; } = "";
    public string Loai { get; set; } = "phan_tram"; // phan_tram|so_tien
    [Precision(10, 2)] public decimal GiaTri { get; set; }
    public decimal GiaTriDonToiThieu { get; set; }
    public int? SoLanSuDungToiDa { get; set; }
    public int SoLanDaDung { get; set; }
    public DateTime? NgayBatDau { get; set; }
    public DateTime? NgayHetHan { get; set; }
    public bool TrangThai { get; set; } = true;
    public DateTime? DeletedAt { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}
