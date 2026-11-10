using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace YukiGamingStore.Models;

[Table("thong_baos")]
public class ThongBao
{
    public long Id { get; set; }
    public long? TaiKhoanId { get; set; }              // null = gửi toàn bộ khách hàng (vd: sản phẩm mới)
    public string DoiTuong { get; set; } = "customer";  // customer | admin
    public string Loai { get; set; } = "he_thong";      // san_pham_moi | don_hang | trang_thai_don | he_thong
    public string TieuDe { get; set; } = "";
    public string NoiDung { get; set; } = "";
    public string? Link { get; set; }
    public string? HinhAnh { get; set; }
    public bool DaDoc { get; set; }
    public DateTime CreatedAt { get; set; }
}
