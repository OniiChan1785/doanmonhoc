using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace YukiGamingStore.Models;

[Table("dia_chis")]
public class DiaChi
{
    public int Id { get; set; }
    public long TaiKhoanId { get; set; }
    public string TenNguoiNhan { get; set; } = "";
    public string SoDienThoai { get; set; } = "";
    public string TinhThanh { get; set; } = "";
    public string QuanHuyen { get; set; } = "";
    public string? PhuongXa { get; set; }
    public string DiaChiCuThe { get; set; } = "";
    public string LoaiDiaChi { get; set; } = "nha"; // nha|cong_ty|khac
    public bool IsMacDinh { get; set; }
    public DateTime? NgayTao { get; set; }
    public DateTime? NgayCapNhat { get; set; }
    public DateTime? DeletedAt { get; set; }
}
