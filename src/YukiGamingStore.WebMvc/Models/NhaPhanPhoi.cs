using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace YukiGamingStore.Models;

[Table("nha_phan_phois")]
public class NhaPhanPhoi
{
    public long Id { get; set; }
    public string Ten { get; set; } = "";
    public string? MoTa { get; set; }
    public string? Email { get; set; }
    public string? Sdt { get; set; }
    public string? QuocGia { get; set; }
    public string Icon { get; set; } = "";
    public int SoSku { get; set; }
    public DateTime? HopDongDen { get; set; }
    public string TrangThai { get; set; } = "active"; // active|paused|ended
    public string? GhiChu { get; set; }
    public string? Logo { get; set; }
    public string? Website { get; set; }
    public bool HienTrangChu { get; set; }
    public int ThuTu { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public DateTime? DeletedAt { get; set; }
}
