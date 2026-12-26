using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace YukiGamingStore.OrderService.Models;

// Một lần đặt hàng đang làm dở (db/33): ghi TRƯỚC khi giữ lượt mã và giữ kho, xóa trong cùng transaction với việc tạo đơn.
// Dòng còn sót lại = đơn không thành nhưng có thể đang giữ hàng: CancelCleanupService trả lại rồi mới xóa dòng.
[Table("don_hang_dang_tao")]
public sealed class DonHangDangTao
{
    public const string DangTao = "dang_tao";
    public const string CanTra = "can_tra";

    [Key, MaxLength(50)]
    public string MaDonHang { get; set; } = "";
    public string HangDaGiu { get; set; } = "[]"; // JSON của danh sách StockLine
    [MaxLength(20)]
    public string TrangThai { get; set; } = DangTao;
    public DateTime CreatedAt { get; set; }
}
