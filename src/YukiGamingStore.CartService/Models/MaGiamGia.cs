using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace YukiGamingStore.CartService.Models;

[Table("ma_giam_gias")]
public sealed class MaGiamGia
{
    public long Id { get; set; }
    [MaxLength(50)] public string MaCode { get; set; } = "";
    public string Loai { get; set; } = "phan_tram";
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
