using System.ComponentModel.DataAnnotations.Schema;

namespace YukiGamingStore.UserService.Models;

[Table("password_reset_tokens")]
public sealed class PasswordResetToken
{
    public long Id { get; set; }
    public long TaiKhoanId { get; set; }
    public string Token { get; set; } = "";
    public DateTime ExpiresAt { get; set; }
    public DateTime? UsedAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public int Attempts { get; set; }
}
