using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace YukiGamingStore.Models;

[Table("lich_su_diem")]
public class LichSuDiem
{
    public long Id { get; set; }
    public long TaiKhoanId { get; set; }
    public long? DonHangId { get; set; }
    public int Diem { get; set; }                 // dương = cộng, âm = trừ
    public string Loai { get; set; } = "cong";    // cong | tru
    public string? MoTa { get; set; }
    public DateTime CreatedAt { get; set; }
}
